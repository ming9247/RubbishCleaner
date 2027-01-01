using RubbishCleaner.App.ViewModels;
using RubbishCleaner.Core.Models;
using RubbishCleaner.Core.Residue;
using RubbishCleaner.Core.Uninstall;

namespace RubbishCleaner.App.Tests;

/// <summary>
/// 跨页联动（v0.9.9）的 ViewModel 测试。
///
/// 覆盖：页签切换入口、启动项→已安装软件的搜索定位、启动项→残留扫描、
/// 卸载后残留提示条（HasPendingResidueHint 的第一次接线）、以及跳转时的选择态清理。
/// </summary>
public class CrossPageNavigationTests
{
    private static SoftwareItemViewModel StartupItem(string name) => new(new SoftwareProfile
    {
        Key = name.ToLowerInvariant(),
        DisplayName = name,
    });

    private static AppItemViewModel AppItem(string name) => new(new InstalledApp
    {
        Id = "test:" + name,
        DisplayName = name,
        RegistryPath = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall\" + name,
        UninstallCommand = @"C:\Windows\System32\notepad.exe /uninstall " + name,
    });

    [Fact]
    public void GoToTabCommand_SwitchesByStringEnumAndIndex()
    {
        var vm = new MainViewModel { AutoLoadOnTabActivated = false };

        vm.GoToTabCommand.Execute("Leftovers");
        Assert.Equal((int)MainTab.CleanupCenter, vm.SelectedTabIndex);
        Assert.Equal((int)CleanupSubTab.Leftovers, vm.CleanupSubTabIndex);

        vm.GoToTabCommand.Execute("CleanupCenter");
        Assert.Equal((int)MainTab.CleanupCenter, vm.SelectedTabIndex);
        Assert.Equal((int)CleanupSubTab.DiskSpace, vm.CleanupSubTabIndex);

        vm.GoToTabCommand.Execute(MainTab.BackupHistory);
        Assert.Equal((int)MainTab.BackupHistory, vm.SelectedTabIndex);

        vm.GoToTabCommand.Execute((int)MainTab.Integrity);
        Assert.Equal((int)MainTab.Integrity, vm.SelectedTabIndex);

        // 认不出的参数不改变当前页签，也不抛异常。
        vm.GoToTabCommand.Execute("不是页签");
        Assert.Equal((int)MainTab.Integrity, vm.SelectedTabIndex);
    }

    [Fact]
    public async Task OpenInstalledAppAsync_SwitchesToApps_FiltersByName_AndSelectsMatch()
    {
        // 保持 AutoLoadOnTabActivated 默认 true：跳转内部先压住自动加载、自己 await 完再匹配。
        var vm = new MainViewModel();
        var match = AppItem("360安全卫士");
        vm.Apps.Apps.Add(match);
        vm.Apps.Apps.Add(AppItem("无匹配的软件"));

        await vm.OpenInstalledAppAsync("360安全卫士");

        Assert.Equal((int)MainTab.Apps, vm.SelectedTabIndex);
        Assert.Equal("360安全卫士", vm.Apps.FilterText);
        Assert.Same(match, vm.Apps.Selected);
        Assert.Contains(match, vm.Apps.SelectedApps);
        Assert.Contains("定位到", vm.StatusText);
    }

    [Fact]
    public async Task OpenInstalledAppAsync_NoMatch_StillSwitches_AndShowsFilterEmpty()
    {
        var vm = new MainViewModel { AutoLoadOnTabActivated = false };
        vm.Apps.Apps.Add(AppItem("别的软件"));

        await vm.OpenInstalledAppAsync("不存在的软件");

        Assert.Equal((int)MainTab.Apps, vm.SelectedTabIndex);
        Assert.Equal("不存在的软件", vm.Apps.FilterText);
        Assert.Null(vm.Apps.Selected);
        Assert.True(vm.Apps.ShowFilterEmpty);
        Assert.Contains("没有找到", vm.StatusText);
    }

    [Fact]
    public void OpenLeftoverFromStartupCommand_SwitchesToLeftovers_AndSetsFilter()
    {
        var vm = new MainViewModel { AutoLoadOnTabActivated = false };

        vm.OpenLeftoverFromStartupCommand.Execute(StartupItem("旧软件"));

        Assert.Equal((int)MainTab.CleanupCenter, vm.SelectedTabIndex);
        Assert.Equal((int)CleanupSubTab.Leftovers, vm.CleanupSubTabIndex);
        Assert.Equal("旧软件", vm.Leftovers.FilterText);
    }

    [Fact]
    public void ApplyResidueResult_SetsPendingHint_AndShowCommandGoesToLeftovers()
    {
        var vm = new MainViewModel { AutoLoadOnTabActivated = false };
        var result = new UninstallResidueResult
        {
            SoftwareName = "流氓软件",
            RemainingFiles = [@"C:\残留\a.txt"],
            Directories = [],
        };

        vm.ApplyResidueResult(result);

        Assert.True(vm.HasPendingResidueHint);
        Assert.Contains("流氓软件", vm.PendingResidueText);
        Assert.Contains("1 项", vm.PendingResidueText);
        Assert.Equal(1, vm.Leftovers.TotalCount);

        vm.ShowPendingResidueCommand.Execute(null);

        Assert.Equal((int)MainTab.CleanupCenter, vm.SelectedTabIndex);
        Assert.Equal((int)CleanupSubTab.Leftovers, vm.CleanupSubTabIndex);
        Assert.False(vm.HasPendingResidueHint);
    }

    [Fact]
    public void SwitchingToLeftovers_ClearsPendingResidueHint()
    {
        var vm = new MainViewModel { AutoLoadOnTabActivated = false };
        vm.ApplyResidueResult(new UninstallResidueResult
        {
            SoftwareName = "X",
            RemainingFiles = [],
            Directories = [],
        });
        Assert.True(vm.HasPendingResidueHint);

        vm.NavigateToDiskSpace();
        vm.SelectedTabIndex = (int)MainTab.CleanupCenter;
        Assert.True(vm.HasPendingResidueHint);

        vm.CleanupSubTabIndex = (int)CleanupSubTab.Leftovers;
        Assert.False(vm.HasPendingResidueHint);
        Assert.Equal((int)MainTab.CleanupCenter, vm.SelectedTabIndex);
    }

    [Fact]
    public async Task AppsRefresh_ClearsStaleSelection()
    {
        var vm = new AppsViewModel(() => new InstalledAppsResult(
            [new InstalledApp
            {
                Id = "a", DisplayName = "Alpha",
                RegistryPath = @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Alpha",
                UninstallCommand = @"C:\Windows\System32\notepad.exe /uninstall Alpha",
            }],
            1, 0));

        await vm.RefreshAsync();
        vm.SetSelection([vm.FilteredApps[0]]);
        Assert.True(vm.HasSelection);

        await vm.RefreshAsync();

        Assert.False(vm.HasSelection);
        Assert.Null(vm.Selected);
    }

    [Fact]
    public async Task AppsFindBestMatch_UsesNormalizedName()
    {
        var vm = new AppsViewModel(() => new InstalledAppsResult(
            [
                new InstalledApp
                {
                    Id = "a", DisplayName = "Adobe Photoshop 2023",
                    RegistryPath = @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Adobe",
                    UninstallCommand = @"C:\Windows\System32\notepad.exe /uninstall Adobe",
                },
                new InstalledApp
                {
                    Id = "b", DisplayName = "Notepad++",
                    RegistryPath = @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Notepad",
                    UninstallCommand = @"C:\Windows\System32\notepad.exe /uninstall Notepad",
                },
            ],
            2, 0));

        await vm.RefreshAsync();

        var match = vm.FindBestMatch("Adobe Photoshop");
        Assert.NotNull(match);
        Assert.Equal("Adobe Photoshop 2023", match!.DisplayName);
        Assert.Null(vm.FindBestMatch("……不存在……"));
    }

    [Fact]
    public void LeftoversShowFilterEmpty_BecomesTrueWhenFilterHidesAllRows()
    {
        var vm = new MainViewModel { AutoLoadOnTabActivated = false };
        vm.Leftovers.ShowUninstallResidue(new UninstallResidueResult
        {
            SoftwareName = "X",
            RemainingFiles = [@"C:\残留\a.txt"],
            Directories = [],
        });

        Assert.False(vm.Leftovers.ShowFilterEmpty);

        vm.Leftovers.FilterText = "肯定匹配不到的关键词";

        Assert.True(vm.Leftovers.ShowFilterEmpty);
    }
}
