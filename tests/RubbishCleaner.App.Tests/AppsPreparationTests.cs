using System.IO;
using RubbishCleaner.App.ViewModels;
using RubbishCleaner.Core.Models;
using RubbishCleaner.Core.Uninstall;

namespace RubbishCleaner.App.Tests;

/// <summary>
/// 「已安装软件」页的卸载前准备联动测试（v0.9.8）。
///
/// 既有行为保持不变：预检查不通过的条目照样跳过、严格串行、失败不影响后续条目。
/// 新增约定：每个真正执行的条目，启动卸载器之前都先调用 PreparationHandler，
/// 并把「结束了哪些进程 / 禁用了哪些任务」写进最终汇总。
/// </summary>
public class AppsPreparationTests
{
    private static readonly string Notepad = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.System), "notepad.exe");

    private static InstalledApp App(string name) => new()
    {
        Id = name,
        DisplayName = name,
        RegistryPath = @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\" + name,
        UninstallCommand = $"\"{Notepad}\" /uninstall {name}",
    };

    [Fact]
    public async Task PreparationIsCalledBeforeEachExecute_AndSummarized()
    {
        if (!File.Exists(Notepad))
        {
            return;
        }

        var order = new List<string>();
        var vm = new AppsViewModel(
            () => new InstalledAppsResult([App("Alpha"), App("Bravo")], 2, 0),
            _ =>
            {
                order.Add("execute");
                return new UninstallOutcome(true, true, 0, "卸载程序已正常结束", TimeSpan.Zero);
            })
        {
            ConfirmHandler = (_, _) => true,
            PreparationHandler = _ =>
            {
                order.Add("prepare");
                return new UninstallPreparationResult(["guard.exe"], ["\\SomeTask"], []);
            },
        };
        vm.NotifyHandler = (_, _) => { };

        await vm.RefreshAsync();
        vm.SetSelection(vm.FilteredApps);
        await vm.UninstallSelectedAsync();

        Assert.Equal(["prepare", "execute", "prepare", "execute"], order);
        Assert.Contains("卸载前处理", vm.StatusText);
        Assert.Contains("已结束 1 个相关进程", vm.StatusText);
        Assert.Contains("已禁用 1 个计划任务", vm.StatusText);
        Assert.Contains("Alpha", vm.StatusText);
        Assert.Contains("Bravo", vm.StatusText);
    }

    [Fact]
    public async Task PreparationFailure_DoesNotBlockUninstall()
    {
        if (!File.Exists(Notepad))
        {
            return;
        }

        var executed = 0;
        var vm = new AppsViewModel(
            () => new InstalledAppsResult([App("Alpha")], 1, 0),
            _ =>
            {
                executed++;
                return new UninstallOutcome(true, true, 0, "卸载程序已正常结束", TimeSpan.Zero);
            })
        {
            ConfirmHandler = (_, _) => true,
            PreparationHandler = _ => throw new InvalidOperationException("准备阶段失败"),
        };
        vm.NotifyHandler = (_, _) => { };

        await vm.RefreshAsync();
        vm.SetSelection(vm.FilteredApps);
        await vm.UninstallSelectedAsync();

        Assert.Equal(1, executed);
        Assert.Contains("卸载程序已结束", vm.StatusText);
    }

    [Fact]
    public async Task NoPreparationHandler_KeepsOldBehaviour()
    {
        if (!File.Exists(Notepad))
        {
            return;
        }

        var vm = new AppsViewModel(
            () => new InstalledAppsResult([App("Alpha")], 1, 0),
            _ => new UninstallOutcome(true, true, 0, "卸载程序已正常结束", TimeSpan.Zero))
        {
            ConfirmHandler = (_, _) => true,
        };
        vm.NotifyHandler = (_, _) => { };

        await vm.RefreshAsync();
        vm.SetSelection(vm.FilteredApps);
        await vm.UninstallSelectedAsync();

        Assert.DoesNotContain("卸载前处理", vm.StatusText);
    }
}
