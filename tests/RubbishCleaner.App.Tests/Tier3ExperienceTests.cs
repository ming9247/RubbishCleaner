using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using RubbishCleaner.App.Infrastructure;
using RubbishCleaner.App.ViewModels;
using RubbishCleaner.Core.Integrity;
using RubbishCleaner.Core.Models;
using RubbishCleaner.Core.Uninstall;
using Xunit;

namespace RubbishCleaner.App.Tests;

/// <summary>
/// 第三梯队 App 侧回归：P2-2 卸载预检查/准备/解析离开 UI 线程，P2-4 备份维护与导出文案对齐，P3-2 导出解耦 Explorer。
/// 所有外部委托全部注入替身，不启动真实卸载器、不结束真实进程。
/// </summary>
public class Tier3ExperienceTests
{
    private static string Notepad => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.System), "notepad.exe");

    private static InstalledApp App(string name) => new()
    {
        Id = name,
        DisplayName = name,
        RegistryPath = @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\" + name,
        UninstallCommand = $"\"{Notepad}\" /uninstall {name}",
    };

    private static SoftwareItemViewModel ScanItem(string name) => new(new SoftwareProfile
    {
        Key = name.ToLowerInvariant(),
        DisplayName = name,
        ExecutablePath = @"C:\Fake\" + name + ".exe",
    });

    [Fact]
    public async Task AppsViewModel_PrecheckPreparationAndExecute_RunOffCallerThread_InOrder()
    {
        var callerThreadId = Environment.CurrentManagedThreadId;
        var precheckThreadIds = new List<int>();
        var handlerThreadIds = new List<int>();
        var order = new List<string>();

        var vm = new AppsViewModel(
            () => new InstalledAppsResult([App("Alpha")], 1, 0),
            _ =>
            {
                lock (handlerThreadIds) { handlerThreadIds.Add(Environment.CurrentManagedThreadId); }
                order.Add("execute");
                return new UninstallOutcome(true, true, 0, "卸载程序已正常结束", TimeSpan.Zero);
            })
        {
            ConfirmHandler = (_, _) => true,
            NotifyHandler = (_, _) => { },
            PrecheckHandler = _ =>
            {
                lock (precheckThreadIds) { precheckThreadIds.Add(Environment.CurrentManagedThreadId); }
                return UninstallPrecheck.Allow(Notepad);
            },
            PreparationHandler = _ =>
            {
                lock (handlerThreadIds) { handlerThreadIds.Add(Environment.CurrentManagedThreadId); }
                order.Add("prepare");
                return new UninstallPreparationResult(["guard.exe"], [], []);
            },
        };

        await vm.RefreshAsync();
        Assert.NotEmpty(precheckThreadIds);
        Assert.All(precheckThreadIds, id => Assert.NotEqual(callerThreadId, id));
        Assert.All(vm.Apps, item => Assert.True(item.HasPrecheck));

        // 再手动塞入一个未预算预检查的条目，验证 UninstallSelectedAsync 的后台补齐分支。
        precheckThreadIds.Clear();
        vm.Apps.Add(new AppItemViewModel(App("Bravo")));
        vm.SetSelection(vm.Apps.ToList());
        await vm.UninstallSelectedAsync();

        Assert.NotEmpty(precheckThreadIds);
        Assert.All(precheckThreadIds, id => Assert.NotEqual(callerThreadId, id));
        Assert.Equal(2, order.Count(x => x == "execute"));
        Assert.All(handlerThreadIds, id => Assert.NotEqual(callerThreadId, id));
        Assert.Equal(["prepare", "execute", "prepare", "execute"], order);
    }

    [Fact]
    public async Task MainViewModel_UninstallFromScan_ResolvesAndPreparesOffCallerThread()
    {
        var callerThreadId = Environment.CurrentManagedThreadId;
        var threadIds = new List<int>();
        var order = new List<string>();

        var vm = new MainViewModel { RescanAfterUninstall = false };
        vm.ConfirmHandler = (_, _) => true;
        vm.NotifyHandler = (_, _) => { };
        vm.InstalledAppsProvider = () =>
        {
            lock (threadIds) { threadIds.Add(Environment.CurrentManagedThreadId); }
            return [App("360安全卫士")];
        };
        vm.ResolveUninstallHandler = (_, _) =>
        {
            lock (threadIds) { threadIds.Add(Environment.CurrentManagedThreadId); }
            order.Add("resolve");
            return new UninstallDiscovery(App("360安全卫士"), null);
        };
        vm.PrepareUninstallHandler = _ =>
        {
            lock (threadIds) { threadIds.Add(Environment.CurrentManagedThreadId); }
            order.Add("prepare");
            return new UninstallPreparationResult(["360safe.exe"], [], []);
        };
        vm.ExecuteUninstallHandler = _ =>
        {
            lock (threadIds) { threadIds.Add(Environment.CurrentManagedThreadId); }
            order.Add("execute");
            return new UninstallOutcome(true, true, 0, "卸载程序已正常结束", TimeSpan.Zero);
        };

        await vm.UninstallFromScanAsync(ScanItem("360安全卫士"));

        Assert.All(threadIds, id => Assert.NotEqual(callerThreadId, id));
        Assert.Equal(["resolve", "prepare", "execute"], order);
    }

    [Fact]
    public async Task MainViewModel_UninstallFromScan_ResolveException_DoesNotExposeRawEnglishMessage()
    {
        var vm = new MainViewModel { RescanAfterUninstall = false };
        var notices = new List<string>();
        vm.ConfirmHandler = (_, _) => true;
        vm.NotifyHandler = (title, message) => notices.Add(title + "|" + message);
        vm.InstalledAppsProvider = () => [];
        vm.ResolveUninstallHandler = (_, _) => throw new InvalidOperationException("English registry parse failure");
        vm.ExecuteUninstallHandler = _ => throw new InvalidOperationException("must not execute");

        await vm.UninstallFromScanAsync(ScanItem("未知软件"));

        Assert.NotEmpty(notices);
        Assert.DoesNotContain(notices, n => n.Contains("English registry parse failure"));
        Assert.Contains(notices, n => n.Contains("解析卸载目标失败"));
    }

    [Fact]
    public void MainViewModel_ExportTo_WritesFileWithoutTouchingExplorer()
    {
        var dir = Path.Combine(Path.GetTempPath(), "rc-export-main-" + Guid.NewGuid().ToString("N"));
        try
        {
            var vm = new MainViewModel { RescanAfterUninstall = false };
            vm.Profiles.Add(new SoftwareItemViewModel(new SoftwareProfile
            {
                Key = "test-app",
                DisplayName = "测试软件",
                ExecutablePath = @"C:\Fake\test.exe",
            }));

            var csvPath = vm.ExportTo(dir, ReportFormat.Csv);
            Assert.NotNull(csvPath);
            Assert.True(File.Exists(csvPath));
            Assert.Equal(dir, Path.GetDirectoryName(csvPath));
            Assert.Null(vm.ErrorText);
            Assert.Contains(csvPath, vm.StatusText);
            Assert.DoesNotContain("打开所在目录", vm.StatusText);
            Assert.Single(Directory.GetFiles(dir));

            var htmlPath = vm.ExportTo(dir, ReportFormat.Html);
            Assert.NotNull(htmlPath);
            Assert.True(File.Exists(htmlPath));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    private sealed class StubServiceScanner : IServiceOrphanScanner
    {
        public Task<ServiceOrphanScanResult> ScanAsync(IProgress<string>? progress = null, CancellationToken cancellationToken = default)
            => Task.FromResult(new ServiceOrphanScanResult
            {
                Entries = [],
                ScannedCount = 10,
                SkippedCount = 0,
                Duration = TimeSpan.FromMilliseconds(5),
            });
    }

    private sealed class StubAppStateScanner : IAppStateScanner
    {
        public Task<AppStateScanResult> ScanAsync(IProgress<string>? progress = null, CancellationToken cancellationToken = default)
            => Task.FromResult(new AppStateScanResult
            {
                Entries = [],
                CheckedCount = 10,
                Duration = TimeSpan.FromMilliseconds(5),
            });
    }

    [Fact]
    public async Task IntegrityViewModel_ExportTo_RequiresScanThenWritesToTargetDirectory()
    {
        var dir = Path.Combine(Path.GetTempPath(), "rc-export-integrity-" + Guid.NewGuid().ToString("N"));
        try
        {
            var vm = new IntegrityViewModel(new StubServiceScanner(), new StubAppStateScanner());

            Assert.Null(vm.ExportTo(dir, ReportFormat.Csv));
            Assert.Contains("请先执行检查", vm.StatusText);

            await vm.ScanAsync();
            var csvPath = vm.ExportTo(dir, ReportFormat.Csv);
            Assert.NotNull(csvPath);
            Assert.True(File.Exists(csvPath));
            Assert.Equal(dir, Path.GetDirectoryName(csvPath));
            Assert.Null(vm.ErrorText);
            Assert.Contains(csvPath, vm.StatusText);
            Assert.Single(Directory.GetFiles(dir));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void MainWindowXaml_BackupMaintenanceAndExportCopy_MatchActualScope()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Xaml", "MainWindow.xaml");
        Assert.True(File.Exists(path), $"找不到 MainWindow.xaml：{path}");
        var raw = File.ReadAllText(path);

        Assert.Contains("按备份时间保留最新的 N 个注册表孤儿备份", raw);
        Assert.Contains("registry-backups", raw);
        Assert.Contains("orphan-*.reg", raw);
        Assert.Contains("启动项清理的备份保存在 backups 目录", raw);
        Assert.DoesNotContain("每次清理启动项之前都会先备份", raw);

        var doc = XDocument.Load(path);
        var exportButtons = doc.Descendants()
            .Where(e => e.Name.LocalName == "Button")
            .Where(e => e.Attributes().Any(a =>
                a.Name.LocalName == "ToolTip" &&
                (a.Value.Contains("导出为 CSV") || a.Value.Contains("导出为 HTML"))))
            .ToList();

        Assert.Equal(2, exportButtons.Count);
        foreach (var button in exportButtons)
        {
            var tooltip = button.Attributes().First(a => a.Name.LocalName == "ToolTip").Value;
            Assert.Contains("保存到桌面", tooltip);
            Assert.DoesNotContain("打开所在目录", tooltip);
        }
    }
}
