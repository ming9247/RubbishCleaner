using System.Globalization;
using System.IO;
using System.Windows;
using RubbishCleaner.App.Infrastructure;
using RubbishCleaner.App.ViewModels;
using RubbishCleaner.Core.Models;
using RubbishCleaner.Core.Residue;

namespace RubbishCleaner.App.Tests;

/// <summary>
/// v0.9.9 UI/体验打磨回归：
/// ① BoolToVisibility 对字符串绑定也生效（原先只认 bool，导致 7 处文字状态永远不显示）；
/// ② 左侧栏筛选按钮选中态属性随命令切换；
/// ③ 卸载后顶部横幅与残留页 SummaryText 的「剩余项数」口径一致（目录内文件不重复计数）。
/// </summary>
public class UiPolishRegressionTests
{
    private readonly BoolToVisibilityConverter _converter = new();

    [Fact]
    public void BoolToVisibility_HandlesBooleansAndStrings()
    {
        Assert.Equal(Visibility.Visible, _converter.Convert(true, typeof(Visibility), null, CultureInfo.InvariantCulture));
        Assert.Equal(Visibility.Collapsed, _converter.Convert(false, typeof(Visibility), null, CultureInfo.InvariantCulture));

        Assert.Equal(Visibility.Visible, _converter.Convert("保留 3 个", typeof(Visibility), null, CultureInfo.InvariantCulture));
        Assert.Equal(Visibility.Collapsed, _converter.Convert("", typeof(Visibility), null, CultureInfo.InvariantCulture));
        Assert.Equal(Visibility.Collapsed, _converter.Convert("   ", typeof(Visibility), null, CultureInfo.InvariantCulture));
        Assert.Equal(Visibility.Collapsed, _converter.Convert(null, typeof(Visibility), null, CultureInfo.InvariantCulture));
    }

    [Fact]
    public void FilterButtons_ActiveHighlightFlags_FollowCommands()
    {
        var vm = new MainViewModel { AutoLoadOnTabActivated = false };
        Assert.True(vm.IsFilterAllActive);
        Assert.False(vm.IsFilterHighRiskActive);

        vm.ShowHighRiskCommand.Execute(null);
        Assert.False(vm.IsFilterAllActive);
        Assert.True(vm.IsFilterHighRiskActive);
        Assert.False(vm.IsFilterSuspiciousActive);

        vm.ShowSuspiciousCommand.Execute(null);
        Assert.True(vm.IsFilterSuspiciousActive);
        Assert.False(vm.IsFilterHighRiskActive);

        vm.ShowNormalCommand.Execute(null);
        Assert.True(vm.IsFilterNormalActive);
        Assert.False(vm.IsOrphanFilterActive);

        vm.ShowOrphanCommand.Execute(null);
        Assert.True(vm.IsOrphanFilterActive);
        Assert.False(vm.IsFilterNormalActive);
        Assert.False(vm.IsFilterAllActive);

        vm.ShowAllCommand.Execute(null);
        Assert.True(vm.IsFilterAllActive);
        Assert.False(vm.IsOrphanFilterActive);
    }

    [Fact]
    public void ResidueBanner_AndSummary_UseSameDeduplicatedCount()
    {
        var vm = new MainViewModel { AutoLoadOnTabActivated = false };
        var dirPath = Path.Combine(Path.GetTempPath(), "rc-ui-test-app");
        var result = new UninstallResidueResult
        {
            SoftwareName = "示例软件",
            Directories =
            [
                new LeftoverItem
                {
                    Id = "d1",
                    SoftwareName = "示例软件",
                    DirectoryPath = dirPath,
                    Kind = LeftoverKind.StartupTrailDirectory,
                    Confidence = LeftoverConfidence.Medium,
                },
            ],
            RemainingFiles = [Path.Combine(dirPath, "a.txt"), Path.Combine(dirPath, "sub", "b.txt")],
            RemovedCount = 5,
            SnapshotCount = 8,
        };

        vm.ApplyResidueResult(result);

        Assert.Equal(1, vm.Leftovers.TotalCount);
        Assert.Contains("剩余 1 项待清理", vm.PendingResidueText);
        Assert.Contains("卸载后剩余 1 项待清理", vm.Leftovers.SummaryText);
        Assert.Contains("2 个文件", vm.Leftovers.SummaryText);
        Assert.Contains("5/8 项", vm.Leftovers.SummaryText);
    }
}
