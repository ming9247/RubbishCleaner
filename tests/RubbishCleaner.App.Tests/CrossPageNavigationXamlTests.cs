using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace RubbishCleaner.App.Tests;

/// <summary>
/// 跨页联动（v0.9.9）的 XAML 静态回归测试：解析真实的 MainWindow.xaml 做结构断言。
/// 这类「绑定写错/漏绑」的缺陷 ViewModel 单测看不到，但一上线就是点了没反应。
/// </summary>
public class CrossPageNavigationXamlTests
{
    private static readonly XNamespace Presentation =
        "http://schemas.microsoft.com/winfx/2006/xaml/presentation";

    private static readonly XNamespace XamlNs =
        "http://schemas.microsoft.com/winfx/2006/xaml";

    private static XDocument LoadMainWindow()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Xaml", "MainWindow.xaml");
        Assert.True(File.Exists(path), $"找不到 MainWindow.xaml：{path}");
        return XDocument.Load(path);
    }

    /// <summary>页签切换必须由 ViewModel 的 SelectedTabIndex 驱动（跨页跳转的唯一入口）。</summary>
    [Fact]
    public void MainTabs_SelectedIndex_IsBoundToSelectedTabIndex()
    {
        var doc = LoadMainWindow();
        var tabControl = doc.Descendants()
            .Single(e => (string?)e.Attribute(XamlNs + "Name") == "MainTabs");

        var binding = (string?)tabControl.Attribute("SelectedIndex");
        Assert.NotNull(binding);
        Assert.Contains("SelectedTabIndex", binding);
    }

    /// <summary>跨页跳转命令都必须在 XAML 里真的被某个按钮/控件引用，不然就是死代码。</summary>
    [Theory]
    [InlineData("GoToTabCommand")]
    [InlineData("OpenInstalledAppCommand")]
    [InlineData("OpenLeftoverFromStartupCommand")]
    [InlineData("ShowPendingResidueCommand")]
    public void CrossPageCommands_AreReferencedInXaml(string command)
    {
        var doc = LoadMainWindow();
        Assert.Contains(command, doc.ToString());
    }

    /// <summary>
    /// 回归：v0.9.6 起备份历史的状态列把 Visibility 转换器绑到了 Foreground 上（类型不匹配，
    /// 那一列的绿/灰颜色永远不生效），v0.9.9 修掉。这里禁止把 BoolToVisibility 用在 Foreground 上。
    /// </summary>
    [Fact]
    public void NoForegroundAttribute_UsesBoolToVisibilityConverter()
    {
        var doc = LoadMainWindow();
        var bad = doc.Descendants()
            .Attributes()
            .Where(a => a.Name.LocalName == "Foreground" && a.Value.Contains("BoolToVisibility"))
            .ToList();

        Assert.True(bad.Count == 0,
            "Foreground 不能绑 Visibility 转换器：" + string.Join(" | ", bad.Select(a => a.Value)));
    }

    /// <summary>卸载后残留提示条必须存在（HasPendingResidueHint 曾被定义却从没接线）。</summary>
    [Fact]
    public void PendingResidueHint_IsWiredInTheInstalledAppsTab()
    {
        var doc = LoadMainWindow();
        Assert.Contains("HasPendingResidueHint", doc.ToString());
        Assert.Contains("PendingResidueText", doc.ToString());
    }
}
