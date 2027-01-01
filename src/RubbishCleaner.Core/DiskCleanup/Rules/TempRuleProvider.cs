using RubbishCleaner.Common.Formatting;

namespace RubbishCleaner.Core.DiskCleanup.Rules;

public sealed class TempRuleProvider : IDiskCleanupRuleProvider
{
    public const string RuleKey = "temp";

    public string RuleId => RuleKey;
    public DiskCleanupGroup Group => DiskCleanupGroup.TempFiles;

    public TimeSpan MinFileAge { get; init; } = TimeSpan.FromHours(24);

    public Task<IReadOnlyList<DiskCleanupItem>> ScanAsync(DiskCleanupScanContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        var items = new List<DiskCleanupItem>();

        foreach (var profile in context.Profiles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var tempDir = Path.Combine(profile.LocalAppData, "Temp");
            AddIfNonEmpty(items, context, tempDir, "用户临时文件 (Temp)", $"{profile.UserName} · 用户临时文件 (Temp)", false, profile.UserName,
                $"仅删除最后修改时间早于 {MinFileAge.TotalHours:0} 小时的文件，按文件逐个判断，绝不按目录时间整目录删除");
        }

        var systemTemp = Path.Combine(context.WindowsDir, "Temp");
        string? blockReason = context.IsElevated ? null : "清理系统临时目录需要管理员权限，请重启提权后清理";
        AddIfNonEmpty(items, context, systemTemp, "系统临时文件 (Windows Temp)", "系统临时文件 (Windows Temp)", true, null,
            "位于 Windows\\Temp，仅删除超过 24 小时未改动的文件", blockReason);

        return Task.FromResult<IReadOnlyList<DiskCleanupItem>>(items);
    }

    private void AddIfNonEmpty(
        List<DiskCleanupItem> items,
        DiskCleanupScanContext context,
        string root,
        string categoryLabel,
        string displayName,
        bool requiresAdmin,
        string? userName,
        string ruleEvidence,
        string? blockReason = null)
    {
        if (!Directory.Exists(root))
        {
            return;
        }

        var policyBlock = context.SafetyPolicy.CheckPermanentRoot(root);
        blockReason ??= policyBlock;

        var stats = FileTreeOperations.MeasureEligible(root, MinFileAge, context.NowUtc, processes: context.Processes, ct: CancellationToken.None);
        if (stats.TotalBytes <= 0 && stats.FileCount == 0)
        {
            return;
        }

        var protectedTopDirs = FileTreeOperations.GetProtectedTopLevelDirectories(root, context.Processes);
        var evidence = new List<string>
        {
            $"目标路径：{root}",
            ruleEvidence,
            "正在运行的程序所在的顶层子目录已整体豁免；只剪枝空子目录，永不删除根目录",
        };
        if (protectedTopDirs.Count > 0)
        {
            evidence.Add($"已跳过 {protectedTopDirs.Count} 个含运行中程序文件的顶层子目录");
        }
        if (stats.IsSizeEstimated)
        {
            evidence.Add("目录文件量或统计耗时超过单次预算，体积为已统计子集（≥ 所示数值），实际清理按全量流式执行");
        }

        items.Add(new DiskCleanupItem(
            DiskCleanupItem.CreateId(RuleKey, root),
            Group,
            categoryLabel,
            displayName,
            root,
            DiskCleanupItemKind.DirectoryContents,
            CleanupActionKind.PermanentDelete,
            stats.TotalBytes,
            stats.FileCount,
            MinFileAge,
            stats.LatestWriteTimeUtc == DateTime.MinValue ? context.NowUtc : stats.LatestWriteTimeUtc,
            DefaultSelected: blockReason is null,
            RequiresAdmin: requiresAdmin,
            BlockReason: blockReason,
            Evidence: evidence)
        {
            IsSizeEstimated = stats.IsSizeEstimated,
            UserName = userName,
        });
    }
}
