namespace RubbishCleaner.Core.DiskCleanup.Rules;

public sealed class CrashDumpRuleProvider : IDiskCleanupRuleProvider
{
    public string RuleId => "crash-dumps";
    public DiskCleanupGroup Group => DiskCleanupGroup.CrashAndErrorReports;

    public TimeSpan MinFileAge { get; init; } = TimeSpan.FromHours(24);

    public Task<IReadOnlyList<DiskCleanupItem>> ScanAsync(DiskCleanupScanContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        var items = new List<DiskCleanupItem>();

        foreach (var profile in context.Profiles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            AddRoot(items, context, Path.Combine(profile.LocalAppData, "CrashDumps"),
                "应用崩溃转储 (CrashDumps)", $"{profile.UserName} · CrashDumps", false, profile.UserName, null, null);
        }

        AddRoot(items, context, Path.Combine(context.ProgramDataDir, "Microsoft", "Windows", "WER", "ReportQueue"),
            "错误报告队列 (WER)", "WER 错误报告队列 (ReportQueue)", true, null, null, null);
        AddRoot(items, context, Path.Combine(context.ProgramDataDir, "Microsoft", "Windows", "WER", "ReportArchive"),
            "错误报告归档 (WER)", "WER 错误报告归档 (ReportArchive)", true, null, null, null);
        AddRoot(items, context, Path.Combine(context.WindowsDir, "Minidump"),
            "系统蓝屏转储 (Minidump)", "Windows 蓝屏小转储 (*.dmp)", true, null, ".dmp",
            "只清理 *.dmp 文件，不碰目录内其它文件");

        return Task.FromResult<IReadOnlyList<DiskCleanupItem>>(items);
    }

    private void AddRoot(
        List<DiskCleanupItem> items,
        DiskCleanupScanContext context,
        string root,
        string categoryLabel,
        string displayName,
        bool requiresAdmin,
        string? userName,
        string? extensionFilter,
        string? extraEvidence)
    {
        if (!Directory.Exists(root))
        {
            return;
        }

        var blockReason = requiresAdmin && !context.IsElevated
            ? "需要管理员权限，请重启提权后清理"
            : context.SafetyPolicy.CheckPermanentRoot(root);

        if (extensionFilter is not null)
        {
            long bytes = 0;
            int count = 0;
            DateTime latest = DateTime.MinValue;
            try
            {
                foreach (var file in Directory.EnumerateFiles(root, "*" + extensionFilter, SearchOption.TopDirectoryOnly))
                {
                    var info = new FileInfo(file);
                    if (info.Attributes.HasFlag(FileAttributes.ReparsePoint) || info.LastWriteTimeUtc >= context.NowUtc - MinFileAge)
                    {
                        continue;
                    }
                    bytes += info.Length;
                    count++;
                    if (info.LastWriteTimeUtc > latest) latest = info.LastWriteTimeUtc;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }

            if (bytes == 0 && count == 0) return;
            var evidence = new List<string>
            {
                $"目标路径：{root}（仅 {extensionFilter}）",
                "仅清理超过 24 小时未改动的崩溃转储文件；不清理 MEMORY.DMP",
            };
            if (!string.IsNullOrWhiteSpace(extraEvidence)) evidence.Add(extraEvidence!);

            items.Add(BuildItem(context, root, categoryLabel, displayName, DiskCleanupItemKind.FileSet, requiresAdmin, userName, blockReason, evidence, bytes, count, latest, false));
            return;
        }

        var stats = FileTreeOperations.MeasureEligible(root, MinFileAge, context.NowUtc, processes: context.Processes, ct: CancellationToken.None);
        if (stats.TotalBytes <= 0 && stats.FileCount == 0)
        {
            return;
        }

        var rootEvidence = new List<string>
        {
            $"目标路径：{root}",
            "按文件最后修改时间过滤（>24 小时），锁定或无权限文件自动跳过",
        };
        if (!string.IsNullOrWhiteSpace(extraEvidence)) rootEvidence.Add(extraEvidence!);

        items.Add(BuildItem(context, root, categoryLabel, displayName, DiskCleanupItemKind.DirectoryContents, requiresAdmin, userName, blockReason, rootEvidence, stats.TotalBytes, stats.FileCount, stats.LatestWriteTimeUtc, stats.IsSizeEstimated));
    }

    private static DiskCleanupItem BuildItem(
        DiskCleanupScanContext context, string root, string categoryLabel, string displayName,
        DiskCleanupItemKind kind, bool requiresAdmin, string? userName, string? blockReason,
        List<string> evidence, long bytes, int count, DateTime latest, bool estimated)
        => new(
            DiskCleanupItem.CreateId("crash-dumps", root),
            DiskCleanupGroup.CrashAndErrorReports,
            categoryLabel,
            displayName,
            root,
            kind,
            CleanupActionKind.PermanentDelete,
            bytes,
            count,
            TimeSpan.FromHours(24),
            latest == DateTime.MinValue ? context.NowUtc : latest,
            DefaultSelected: blockReason is null,
            requiresAdmin,
            blockReason,
            evidence)
        {
            UserName = userName,
            IsSizeEstimated = estimated,
            FileExtensionFilter = kind == DiskCleanupItemKind.FileSet ? ".dmp" : null,
        };
}
