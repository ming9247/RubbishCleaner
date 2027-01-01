using RubbishCleaner.Core.DiskCleanup.Claims;

namespace RubbishCleaner.Core.DiskCleanup.Rules;

/// <summary>
/// 仅收「归属在装软件」的 *-updater 安装包文件（installer.exe 与 pending 下内容）。
/// 未命中安装声明的 updater 目录绝不进入本规则（统一交给「卸载残留」子页的 LeftoverScanner）。
/// </summary>
public sealed class UpdaterCacheRuleProvider : IDiskCleanupRuleProvider
{
    public string RuleId => "updater-package";
    public DiskCleanupGroup Group => DiskCleanupGroup.UpdaterPackageCache;

    public Task<IReadOnlyList<DiskCleanupItem>> ScanAsync(DiskCleanupScanContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.ClaimIndex is null)
        {
            return Task.FromResult<IReadOnlyList<DiskCleanupItem>>([]);
        }

        var items = new List<DiskCleanupItem>();
        foreach (var profile in context.Profiles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var local = profile.LocalAppData;
            if (!Directory.Exists(local))
            {
                continue;
            }

            string[] dirs;
            try { dirs = Directory.EnumerateDirectories(local).ToArray(); }
            catch { continue; }

            foreach (var dir in dirs)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var leaf = Path.GetFileName(dir.TrimEnd(Path.DirectorySeparatorChar));
                if (!InstalledAppClaimIndex.IsUpdaterDirectoryName(leaf))
                {
                    continue;
                }

                try
                {
                    if (new DirectoryInfo(dir).Attributes.HasFlag(FileAttributes.ReparsePoint))
                    {
                        continue;
                    }
                }
                catch { continue; }

                // 必须在四层声明中命中（叶名 token 或路径声明），否则归「卸载残留」子页
                bool claimed = context.ClaimIndex.MatchesInstallToken(leaf) || context.ClaimIndex.IsPathClaimed(dir);
                if (!claimed)
                {
                    continue;
                }

                var files = new List<string>();
                var installerExe = Path.Combine(dir, "installer.exe");
                if (File.Exists(installerExe) && IsNormalFile(installerExe))
                {
                    files.Add(installerExe);
                }

                var pendingDir = Path.Combine(dir, "pending");
                if (Directory.Exists(pendingDir))
                {
                    try
                    {
                        if (!new DirectoryInfo(pendingDir).Attributes.HasFlag(FileAttributes.ReparsePoint))
                        {
                            files.AddRange(Directory.EnumerateFiles(pendingDir, "*", SearchOption.AllDirectories)
                                .Where(IsNormalFile));
                        }
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                    }
                }

                if (files.Count == 0)
                {
                    continue;
                }

                long totalBytes = 0;
                DateTime latestUtc = DateTime.MinValue;
                foreach (var f in files)
                {
                    try
                    {
                        var fi = new FileInfo(f);
                        totalBytes += fi.Length;
                        if (fi.LastWriteTimeUtc > latestUtc) latestUtc = fi.LastWriteTimeUtc;
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                    }
                }

                string? blockReason = null;
                var runningExe = context.Processes.GetExecutablesUnder(dir).FirstOrDefault();
                if (runningExe is not null)
                {
                    blockReason = $"该软件更新程序正在运行（{Path.GetFileName(runningExe)}），请稍后再清理";
                }

                var invalidRecycle = files.Select(f => (Path: f, Error: context.SafetyPolicy.CheckRecycleBinTarget(f)))
                    .FirstOrDefault(x => x.Error is not null);
                if (blockReason is null && invalidRecycle.Error is not null)
                {
                    blockReason = invalidRecycle.Error;
                }

                items.Add(new DiskCleanupItem(
                    DiskCleanupItem.CreateId(RuleId, dir),
                    Group,
                    "软件更新安装包缓存",
                    $"{profile.UserName} · {leaf} 更新安装包",
                    dir,
                    DiskCleanupItemKind.UpdaterPackageFiles,
                    CleanupActionKind.RecycleBinMove,
                    totalBytes,
                    files.Count,
                    TimeSpan.Zero,
                    latestUtc == DateTime.MinValue ? context.NowUtc : latestUtc,
                    DefaultSelected: blockReason is null,
                    RequiresAdmin: false,
                    BlockReason: blockReason,
                    Evidence:
                    [
                        $"归属判定：{leaf} 命中在装软件目录 token，软件仍在安装索引中（只清安装包缓存，绝不动其用户数据）",
                        $"仅清理其中 {files.Count} 个安装包缓存文件：{string.Join("、", files.Take(3).Select(Path.GetFileName))}{(files.Count > 3 ? " 等" : string.Empty)}",
                        "移入回收站（可还原；清空回收站后才真正释放磁盘空间）。若软件已卸载，整个目录会在「卸载残留」子页出现",
                    ])
                {
                    UserName = profile.UserName,
                    SpecificFilePaths = files,
                });
            }
        }

        return Task.FromResult<IReadOnlyList<DiskCleanupItem>>(items);
    }

    private static bool IsNormalFile(string path)
    {
        try
        {
            return !File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint);
        }
        catch
        {
            return false;
        }
    }
}
