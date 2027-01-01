namespace RubbishCleaner.Core.DiskCleanup.Tasks;

public sealed record UpdaterTaskRule(
    string RuleId,
    string TaskPathName,
    string FriendlyName,
    string ReasonLabel,
    string SideEffectNote);

public static class UpdaterTaskRules
{
    public static UpdaterTaskRule VisualStudioBackgroundDownload { get; } = new(
        "vs-background-download",
        @"\Microsoft\VisualStudio\Updates\BackgroundDownload",
        "Visual Studio 后台更新下载",
        "Visual Studio 每 3 小时唤醒一次自动下载更新安装包，是系统盘 Temp / 下载缓存持续膨胀的常见来源",
        "禁用后 Visual Studio 不再自动后台下载更新；您仍可在 VS 内手动「检查更新」，随时可在「备份历史」页一键恢复");

    public static IReadOnlyList<UpdaterTaskRule> BuiltIn { get; } = [VisualStudioBackgroundDownload];
}
