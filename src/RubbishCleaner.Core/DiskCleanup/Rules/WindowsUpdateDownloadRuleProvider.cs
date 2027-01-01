namespace RubbishCleaner.Core.DiskCleanup.Rules;

public sealed class WindowsUpdateDownloadRuleProvider : IDiskCleanupRuleProvider
{
    public string RuleId => "wu-download";
    public DiskCleanupGroup Group => DiskCleanupGroup.WindowsUpdateCache;

    public TimeSpan MinFileAge { get; init; } = TimeSpan.FromDays(7);

    public Task<IReadOnlyList<DiskCleanupItem>> ScanAsync(DiskCleanupScanContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        var root = Path.Combine(context.WindowsDir, "SoftwareDistribution", "Download");
        if (!Directory.Exists(root))
        {
            return Task.FromResult<IReadOnlyList<DiskCleanupItem>>([]);
        }

        var stats = FileTreeOperations.MeasureEligible(root, MinFileAge, context.NowUtc, processes: context.Processes, ct: cancellationToken);
        if (stats.TotalBytes <= 0 && stats.FileCount == 0)
        {
            return Task.FromResult<IReadOnlyList<DiskCleanupItem>>([]);
        }

        var blockReason = !context.IsElevated
            ? "清理 Windows 更新下载缓存需要管理员权限，请重启提权后清理"
            : context.SafetyPolicy.CheckPermanentRoot(root);

        var item = new DiskCleanupItem(
            DiskCleanupItem.CreateId(RuleId, root),
            Group,
            "Windows 更新下载缓存",
            "Windows 更新已下载安装包缓存",
            root,
            DiskCleanupItemKind.DirectoryContents,
            CleanupActionKind.PermanentDelete,
            stats.TotalBytes,
            stats.FileCount,
            MinFileAge,
            stats.LatestWriteTimeUtc == DateTime.MinValue ? context.NowUtc : stats.LatestWriteTimeUtc,
            DefaultSelected: blockReason is null,
            RequiresAdmin: true,
            BlockReason: blockReason,
            Evidence:
            [
                $"目标路径：{root}",
                "只清理 7 天前修改的文件，避免干扰正在进行或刚完成的更新安装",
                "不停用 wuauserv / DoSvc 系统服务、不触碰 SoftwareDistribution\\DataStore；被占用文件自动跳过",
            ])
        {
            IsSizeEstimated = stats.IsSizeEstimated,
        };

        return Task.FromResult<IReadOnlyList<DiskCleanupItem>>([item]);
    }
}
