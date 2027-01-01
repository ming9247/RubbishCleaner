using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Xml.Linq;
using RubbishCleaner.App.Infrastructure;
using RubbishCleaner.App.ViewModels;
using RubbishCleaner.App.Views;
using RubbishCleaner.Common.Formatting;
using RubbishCleaner.Core.DiskCleanup;
using RubbishCleaner.Core.Models;
using RubbishCleaner.Core.Residue;

namespace RubbishCleaner.App.Tests;

public class CleanupCenterTests
{
    private static DiskCleanupItem MakeItem(
        string id,
        DiskCleanupGroup group,
        CleanupActionKind action = CleanupActionKind.PermanentDelete,
        long bytes = 1024,
        bool defaultSelected = true,
        string? blockReason = null) =>
        new(id, group, group.ToString(), "条目 " + id, @"C:\Sandbox\" + id,
            action == CleanupActionKind.RecycleBinMove ? DiskCleanupItemKind.UpdaterPackageFiles
                : action == CleanupActionKind.DisableScheduledTask ? DiskCleanupItemKind.ScheduledTaskDisable
                : DiskCleanupItemKind.DirectoryContents,
            action, bytes, 3, TimeSpan.FromHours(24), DateTime.UtcNow.AddDays(-2), defaultSelected, false, blockReason,
            ["证据 1"]);

    private sealed class InlineProgress<T>(Action<T> action) : IProgress<T>
    {
        public void Report(T value) => action(value);
    }

    [Fact]
    public async Task DevCache_DefaultUnchecked_BlockedItemsCannotBeSelected_AndHeaderTriStateWorks()
    {
        var devItem = MakeItem("dev", DiskCleanupGroup.DevCache, defaultSelected: false);
        var tempItem = MakeItem("temp", DiskCleanupGroup.TempFiles, defaultSelected: true);
        var blockedBrowser = MakeItem("br", DiskCleanupGroup.BrowserCache, defaultSelected: true, blockReason: "Chrome 正在运行");

        var vm = new DiskCleanupViewModel(
            scanHandler: (_, _) => Task.FromResult<IReadOnlyList<DiskCleanupItem>>([devItem, tempItem, blockedBrowser]),
            driveSpaceProvider: () => (20L * 1024 * 1024 * 1024, 200L * 1024 * 1024 * 1024));

        await vm.ScanAsync();

        Assert.True(vm.HasScanned);
        Assert.Equal(3, vm.Items.Count);

        var devGroup = vm.Groups.Single(g => g.Group == DiskCleanupGroup.DevCache);
        Assert.False(Assert.Single(devGroup.Items).IsSelected);
        Assert.False(devGroup.HeaderCheckState);
        Assert.False(devGroup.DefaultGroupSelected);

        var blockedRow = vm.Items.Single(i => i.Item.Id == "br");
        Assert.False(blockedRow.CanSelect);
        Assert.False(blockedRow.IsSelected);
        Assert.True(blockedRow.IsBlocked);
        blockedRow.IsSelected = true;
        Assert.False(blockedRow.IsSelected);

        devGroup.HeaderCheckState = true;
        Assert.True(devGroup.HeaderCheckState);
        Assert.True(devGroup.Items.Single().IsSelected);

        // 未阻塞行可手动勾选后计入双行统计
        var tempRow = vm.Items.Single(i => i.Item.Id == "temp");
        Assert.True(tempRow.IsSelected);
        Assert.Equal(2 * 1024, vm.SelectedPermanentBytes);
        Assert.Contains(ByteSize.Format(vm.SelectedPermanentBytes), vm.PermanentSummaryText);
    }

    [Fact]
    public async Task Clean_ConfirmMessageSplitsTracksAndBytes_CancelNeverCallsExecutor_AndConfirmExecutesOnce()
    {
        var perm = MakeItem("perm", DiskCleanupGroup.TempFiles, CleanupActionKind.PermanentDelete, 5L * 1024 * 1024);
        var rec = MakeItem("rec", DiskCleanupGroup.UpdaterPackageCache, CleanupActionKind.RecycleBinMove, 3L * 1024 * 1024);
        var task = MakeItem("task", DiskCleanupGroup.BackgroundTaskRule, CleanupActionKind.DisableScheduledTask, 0, defaultSelected: false);

        var vm = new DiskCleanupViewModel(
            scanHandler: (_, _) => Task.FromResult<IReadOnlyList<DiskCleanupItem>>([perm, rec, task]))
        { AutoRescanAfterClean = false };

        await vm.ScanAsync();
        Assert.True(vm.CleanCommand.CanExecute(null));

        string? capturedMessage = null;
        vm.ConfirmHandler = (_, msg) => { capturedMessage = msg; return false; };
        int executeCalls = 0;
        vm.ExecuteHandler = (_, _, _) =>
        {
            executeCalls++;
            return Task.FromResult(new DiskCleanupExecutionSummary([], false, "不应执行"));
        };

        await vm.CleanAsync();

        Assert.NotNull(capturedMessage);
        Assert.Contains("彻底清理", capturedMessage);
        Assert.Contains(ByteSize.Format(5L * 1024 * 1024), capturedMessage);
        Assert.Contains("移入回收站", capturedMessage);
        Assert.Contains(ByteSize.Format(3L * 1024 * 1024), capturedMessage);
        Assert.Contains("禁用后台自动下载", capturedMessage);
        Assert.Contains("备份历史", capturedMessage);
        Assert.Equal(0, executeCalls);
        Assert.Contains("已取消清理", vm.StatusText);

        string? notice = null;
        vm.NotifyHandler = (_, msg) => notice = msg;
        vm.ConfirmHandler = (_, _) => true;
        vm.ExecuteHandler = (plan, _, _) =>
        {
            executeCalls++;
            Assert.Equal(2, plan.Targets.Count); // task 未勾选不进计划
            return Task.FromResult(new DiskCleanupExecutionSummary(
                [new DiskCleanupItemResult("perm", true, 5L * 1024 * 1024, 3, 0, "ok", null)],
                false, "清理完成：成功 1 项，未成功 0 项"));
        };

        await vm.CleanAsync();

        Assert.Equal(1, executeCalls);
        Assert.NotNull(notice);
        Assert.Contains("回收站", notice);
    }

    [Fact]
    public async Task Clean_DefaultAutoRescanAfterClean_RunsRescanAndRefreshesTaskState()
    {
        var enabledTask = MakeItem("task", DiskCleanupGroup.BackgroundTaskRule, CleanupActionKind.DisableScheduledTask, 0, defaultSelected: true);
        var disabledTask = enabledTask with
        {
            DisplayName = enabledTask.DisplayName + "（已禁用）",
            DefaultSelected = false,
            BlockReason = "该计划任务当前已处于禁用状态，无需重复操作"
        };
        var cleanedTemp = MakeItem("temp", DiskCleanupGroup.TempFiles, CleanupActionKind.PermanentDelete, 1024, defaultSelected: false);

        int scanCalls = 0;
        var vm = new DiskCleanupViewModel(scanHandler: (_, _) =>
        {
            scanCalls++;
            return Task.FromResult<IReadOnlyList<DiskCleanupItem>>(scanCalls == 1 ? [enabledTask, cleanedTemp] : [disabledTask]);
        });
        vm.NotifyHandler = (_, _) => { };
        vm.ConfirmHandler = (_, _) => true;
        vm.ExecuteHandler = (_, _, _) => Task.FromResult(
            new DiskCleanupExecutionSummary([new DiskCleanupItemResult("task", true, 0, 0, 0, "ok", null)], false, "清理完成：成功 1 项，未成功 0 项"));

        Assert.True(vm.AutoRescanAfterClean);
        await vm.ScanAsync();
        Assert.Equal(2, vm.Items.Count);

        await vm.CleanAsync();

        Assert.Equal(2, scanCalls);
        Assert.False(vm.IsBusy);
        Assert.Single(vm.Items);
        Assert.True(vm.Items[0].IsBlocked);
        Assert.False(vm.Items[0].CanSelect);
        Assert.False(vm.Items[0].IsSelected);
        Assert.Equal(0, vm.SelectedCount);
        Assert.StartsWith("扫描完成：", vm.StatusText);
    }

    [Fact]
    public async Task CancelCommand_CancelsRunningScanToken()
    {
        using var started = new ManualResetEventSlim(false);
        var vm = new DiskCleanupViewModel(scanHandler: async (_, ct) =>
        {
            started.Set();
            await Task.Delay(TimeSpan.FromSeconds(30), ct);
            return [];
        });

        var run = Task.Run(() => vm.ScanAsync());
        Assert.True(started.Wait(TimeSpan.FromSeconds(5)));
        Assert.True(vm.IsScanning);

        vm.CancelCommand.Execute(null);

        var finished = await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(5)));
        Assert.Same(run, finished);
        Assert.Contains("扫描已取消", vm.StatusText);
        Assert.False(vm.IsBusy);
    }

    private static SoftwareItemViewModel StartupItem(string name) => new(new SoftwareProfile
    {
        Key = name.ToLowerInvariant(),
        DisplayName = name,
    });

    [Fact]
    public void Navigation_AllEntryPointsLandOnCleanupCenterLeftovers_AndKeepState()
    {
        var vm = new MainViewModel { AutoLoadOnTabActivated = false };
        vm.Leftovers.Items.Add(new LeftoverItemViewModel(new LeftoverItem
        {
            Id = "p1",
            DirectoryPath = @"D:\残留\foo",
            Kind = LeftoverKind.OrphanedUninstallerDirectory,
        }));
        vm.Leftovers.FilteredItems.Add(vm.Leftovers.Items[0]);
        vm.Leftovers.Selected = vm.Leftovers.Items[0];
        vm.Leftovers.FilterText = "foo";
        var originalSelected = vm.Leftovers.Selected;

        vm.NavigateToDiskSpace();
        Assert.Equal((int)MainTab.CleanupCenter, vm.SelectedTabIndex);
        Assert.Equal((int)CleanupSubTab.DiskSpace, vm.CleanupSubTabIndex);

        vm.NavigateToLeftovers();
        Assert.Equal((int)MainTab.CleanupCenter, vm.SelectedTabIndex);
        Assert.Equal((int)CleanupSubTab.Leftovers, vm.CleanupSubTabIndex);
        Assert.Single(vm.Leftovers.Items);
        Assert.Same(originalSelected, vm.Leftovers.Selected);
        Assert.Equal("foo", vm.Leftovers.FilterText);

        // 来回切换不丢选中与筛选
        vm.NavigateToDiskSpace();
        vm.NavigateToLeftovers();
        Assert.Same(originalSelected, vm.Leftovers.Selected);
        Assert.Equal("foo", vm.Leftovers.FilterText);

        // 字符串兼容映射
        vm.GoToTabCommand.Execute("CleanupCenter");
        Assert.Equal((int)CleanupSubTab.DiskSpace, vm.CleanupSubTabIndex);
        vm.GoToTabCommand.Execute("Leftovers");
        Assert.Equal((int)MainTab.CleanupCenter, vm.SelectedTabIndex);
        Assert.Equal((int)CleanupSubTab.Leftovers, vm.CleanupSubTabIndex);

        // 启动项页「查看残留」
        vm.NavigateToDiskSpace();
        vm.OpenLeftoverFromStartupCommand.Execute(StartupItem("旧软件"));
        Assert.Equal((int)MainTab.CleanupCenter, vm.SelectedTabIndex);
        Assert.Equal((int)CleanupSubTab.Leftovers, vm.CleanupSubTabIndex);
        Assert.Equal("旧软件", vm.Leftovers.FilterText);
        Assert.Same(originalSelected, vm.Leftovers.Selected);

        // 卸载完成后自动展示 + 查看提示条
        vm.NavigateToDiskSpace();
        vm.ApplyResidueResult(new UninstallResidueResult
        {
            SoftwareName = "新卸载软件",
            RemainingFiles = [],
            Directories = [],
        });
        Assert.True(vm.HasPendingResidueHint);
        Assert.Contains("清理中心", vm.PendingResidueText);

        vm.ShowPendingResidueCommand.Execute(null);
        Assert.Equal((int)MainTab.CleanupCenter, vm.SelectedTabIndex);
        Assert.Equal((int)CleanupSubTab.Leftovers, vm.CleanupSubTabIndex);
        Assert.False(vm.HasPendingResidueHint);
    }

    [Fact]
    public async Task DiskSpaceLazyScan_RunsOnlyOnceOnFirstActivation_AndDirectLeftoverNavigationDoesNotTriggerIt()
    {
        int scanCalls = 0;
        var vm = new MainViewModel { AutoLoadOnTabActivated = true };
        vm.DiskCleanup.ScanHandler = (_, _) =>
        {
            Interlocked.Increment(ref scanCalls);
            return Task.FromResult<IReadOnlyList<DiskCleanupItem>>([]);
        };

        // 直接进卸载残留子页：不应触发磁盘子页懒扫描
        vm.NavigateToLeftovers();
        await Task.Delay(100);
        Assert.Equal(0, scanCalls);

        // 首次切到磁盘子页：触发一次
        vm.NavigateToDiskSpace();
        var deadline = DateTime.UtcNow.AddSeconds(3);
        while (!vm.DiskCleanup.HasScanned && DateTime.UtcNow < deadline)
        {
            await Task.Delay(30);
        }
        Assert.Equal(1, scanCalls);

        // 子页来回切换不再重扫
        vm.NavigateToLeftovers();
        vm.NavigateToDiskSpace();
        await Task.Delay(100);
        Assert.Equal(1, scanCalls);
    }

    [Fact]
    public void StaticXaml_AllGridsStayInBounds_AndLeftoverStylesLiveInLeftoversView()
    {
        foreach (var file in new[] { "MainWindow.xaml", "LeftoversView.xaml", "DiskSpaceCleanupView.xaml" })
        {
            var doc = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "Xaml", file));
            foreach (var grid in doc.Descendants().Where(e => e.Name.LocalName == "Grid"))
            {
                var rows = grid.Elements().FirstOrDefault(e => e.Name.LocalName == "Grid.RowDefinitions")
                    ?.Elements().Count(e => e.Name.LocalName == "RowDefinition") ?? 0;
                var cols = grid.Elements().FirstOrDefault(e => e.Name.LocalName == "Grid.ColumnDefinitions")
                    ?.Elements().Count(e => e.Name.LocalName == "ColumnDefinition") ?? 0;

                foreach (var child in grid.Elements().Where(e => e.Name.LocalName is not ("Grid.RowDefinitions" or "Grid.ColumnDefinitions")))
                {
                    int Attr(string suffix) => int.TryParse(child.Attributes()
                        .FirstOrDefault(a => a.Name.LocalName == "Grid." + suffix)?.Value, out var v) ? v : 0;
                    var r = Attr("Row");
                    var span = Math.Max(1, Attr("RowSpan"));
                    var c = Attr("Column");
                    var cspan = Math.Max(1, Attr("ColSpan"));
                    Assert.True(rows == 0 ? r == 0 : r + span <= rows, $"{file} Grid.Row 越界: {child.Name.LocalName} row={r} rows={rows}");
                    Assert.True(cols == 0 ? c == 0 : c + cspan <= cols, $"{file} Grid.Column 越界: {child.Name.LocalName} col={c} cols={cols}");
                }
            }
        }

        var mainDoc = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "Xaml", "MainWindow.xaml"));
        var topTabs = mainDoc.Descendants()
            .Where(e => e.Name.LocalName == "TabItem" && e.Parent?.Name.LocalName == "TabControl")
            .ToList();
        // 主 TabControl 直接子 TabItem 6 个，清理中心内层子 TabItem 2 个，Header 均唯一
        Assert.DoesNotContain(mainDoc.Descendants(), e => e.Name.LocalName == "TabItem" && (string?)e.Attribute("Header") == "残留扫描");
        var headers = mainDoc.Descendants().Where(e => e.Name.LocalName == "TabItem").Select(e => (string?)e.Attribute("Header")).ToList();
        Assert.Equal(headers.Count, headers.Distinct().Count());

        var leftDoc = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "Xaml", "LeftoversView.xaml"));
        Assert.Null(leftDoc.Root!.Attribute("DataContext"));
        Assert.NotNull(leftDoc.Root.Descendants().FirstOrDefault(e => e.Name.LocalName == "Style"
            && e.Attributes().FirstOrDefault(a => a.Name.LocalName == "Key")?.Value == "LeftoverAllFilterButton"));

        // ProgressBar.Value 默认 TwoWay，绑到只读 ProgressValue 会在真实 UpdateLayout 时抛异常
        var diskDoc = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "Xaml", "DiskSpaceCleanupView.xaml"));
        foreach (var pb in diskDoc.Descendants().Where(e => e.Name.LocalName == "ProgressBar"))
        {
            Assert.Contains("Mode=OneWay", pb.Attribute("Value")?.Value);
        }
    }

    [Fact]
    public void WpfViews_LoadInSta_InheritMainViewModelDataContext_AndRenderWithoutError()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                if (Application.Current is null)
                {
                    new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                }
                var resources = Application.Current!.Resources;
                var stylesPath = Path.Combine(AppContext.BaseDirectory, "Xaml", "Styles.xaml");
                using (var stream = File.OpenRead(stylesPath))
                {
                    if (XamlReader.Load(stream) is ResourceDictionary styles)
                    {
                        foreach (var key in styles.Keys.Cast<object>().ToList())
                        {
                            resources[key] = styles[key];
                        }
                    }
                }
                resources["BoolToVisibility"] = new BoolToVisibilityConverter();
                resources["InverseBoolToVisibility"] = new InverseBoolToVisibilityConverter();

                var mainVm = new MainViewModel { AutoLoadOnTabActivated = false };
                mainVm.Leftovers.Items.Add(new LeftoverItemViewModel(new LeftoverItem
                {
                    Id = "x",
                    DirectoryPath = @"C:\tmp\left",
                    Kind = LeftoverKind.OrphanedUninstallerDirectory,
                }));
                mainVm.Leftovers.FilteredItems.Add(mainVm.Leftovers.Items[0]);

                var leftView = new LeftoversView();
                Assert.True(leftView.Resources.Contains("LeftoverAllFilterButton"));
                Assert.True(leftView.Resources.Contains("LeftoverCleanableFilterButton"));

                var host = new Grid { DataContext = mainVm };
                host.Children.Add(leftView);
                Assert.Same(mainVm, leftView.DataContext);
                host.Measure(new Size(1100, 720));
                host.Arrange(new Rect(0, 0, 1100, 720));

                var diskVm = new DiskCleanupViewModel(scanHandler: (_, _) =>
                    Task.FromResult<IReadOnlyList<DiskCleanupItem>>([MakeItem("a", DiskCleanupGroup.TempFiles)]));
                var diskView = new DiskSpaceCleanupView { DataContext = diskVm };
                var host2 = new Grid { DataContext = diskVm };
                host2.Children.Add(diskView);
                host2.Measure(new Size(1100, 720));
                host2.Arrange(new Rect(0, 0, 1100, 720));
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        Assert.Null(failure);
    }
}
