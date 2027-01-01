namespace RubbishCleaner.Core.DiskCleanup.Rules;

public sealed class BrowserCacheRuleProvider : IDiskCleanupRuleProvider
{
    public string RuleId => "browser-cache";
    public DiskCleanupGroup Group => DiskCleanupGroup.BrowserCache;

    public Task<IReadOnlyList<DiskCleanupItem>> ScanAsync(DiskCleanupScanContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        var items = new List<DiskCleanupItem>();

        foreach (var profile in context.Profiles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var local = profile.LocalAppData;
            ScanBrowser(items, context, profile.UserName, local,
                Path.Combine(local, "Google", "Chrome", "User Data"), "Google Chrome", "chrome", "Chrome");
            ScanBrowser(items, context, profile.UserName, local,
                Path.Combine(local, "Microsoft", "Edge", "User Data"), "Microsoft Edge", "msedge", "Edge");
        }

        return Task.FromResult<IReadOnlyList<DiskCleanupItem>>(items);
    }

    private void ScanBrowser(
        List<DiskCleanupItem> items,
        DiskCleanupScanContext context,
        string userName,
        string localAppData,
        string userDataDir,
        string browserLabel,
        string processName,
        string shortName)
    {
        if (!Directory.Exists(userDataDir))
        {
            return;
        }

        bool isRunning = context.Processes.IsRunning(processName);
        string? blockReason = isRunning
            ? $"请先关闭 {shortName} 后再清理（本工具不会自动结束浏览器进程）"
            : null;

        string[] profileDirs;
        try
        {
            profileDirs = Directory.EnumerateDirectories(userDataDir)
                .Where(d =>
                {
                    var name = Path.GetFileName(d);
                    return name.Equals("Default", StringComparison.OrdinalIgnoreCase)
                           || name.StartsWith("Profile ", StringComparison.OrdinalIgnoreCase);
                })
                .Where(d =>
                {
                    try { return !new DirectoryInfo(d).Attributes.HasFlag(FileAttributes.ReparsePoint); }
                    catch { return false; }
                })
                .ToArray();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return;
        }

        foreach (var profileDir in profileDirs)
        {
            foreach (var subName in new[] { "Cache", "Code Cache" })
            {
                var cacheDir = Path.Combine(profileDir, subName);
                if (!Directory.Exists(cacheDir))
                {
                    continue;
                }

                var stats = FileTreeOperations.MeasureEligible(cacheDir, TimeSpan.Zero, context.NowUtc, processes: context.Processes, ct: CancellationToken.None);
                if (stats.TotalBytes <= 0 && stats.FileCount == 0)
                {
                    continue;
                }

                var policyBlock = context.SafetyPolicy.CheckPermanentRoot(cacheDir);
                var effectiveBlock = blockReason ?? policyBlock;
                var profileLabel = Path.GetFileName(profileDir);

                items.Add(new DiskCleanupItem(
                    DiskCleanupItem.CreateId(RuleId, cacheDir),
                    Group,
                    $"浏览器缓存 ({shortName})",
                    $"{userName} · {browserLabel} · {profileLabel} {subName}",
                    cacheDir,
                    DiskCleanupItemKind.DirectoryContents,
                    CleanupActionKind.PermanentDelete,
                    stats.TotalBytes,
                    stats.FileCount,
                    TimeSpan.Zero,
                    stats.LatestWriteTimeUtc == DateTime.MinValue ? context.NowUtc : stats.LatestWriteTimeUtc,
                    DefaultSelected: false,
                    RequiresAdmin: false,
                    BlockReason: effectiveBlock,
                    Evidence:
                    [
                        $"目标路径：{cacheDir}",
                        "只清理磁盘缓存（Cache / Code Cache），不影响书签、密码、Cookie 与登录状态",
                        isRunning ? $"检测到 {shortName} 正在运行，已阻塞清理；关闭浏览器后重新扫描即可解除" : $"{shortName} 当前未运行",
                    ])
                {
                    UserName = userName,
                    IsSizeEstimated = stats.IsSizeEstimated,
                });
            }
        }
    }
}
