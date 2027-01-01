using System.Diagnostics;

namespace RubbishCleaner.Core.DiskCleanup;

public readonly record struct FileTreeStats(
    long TotalBytes,
    int FileCount,
    DateTime LatestWriteTimeUtc,
    bool IsSizeEstimated);

public readonly record struct FileDeleteSummary(
    long BytesDeleted,
    int DeletedCount,
    int SkippedCount,
    bool Cancelled);

/// <summary>
/// 目录树枚举、计量、按文件 mtime 删除与空目录剪枝。
/// 铁律：全程跳过 ReparsePoint；绝不按目录 mtime 删目录；永不删除传入的根目录本身。
/// </summary>
public static class FileTreeOperations
{
    public static FileTreeStats MeasureEligible(
        string root,
        TimeSpan minAge,
        DateTime nowUtc,
        int maxFiles = 200_000,
        TimeSpan? maxDuration = null,
        RunningProcessSnapshot? processes = null,
        CancellationToken ct = default)
    {
        var cutoff = nowUtc - minAge;
        var budget = maxDuration ?? TimeSpan.FromSeconds(30);
        var watch = Stopwatch.StartNew();

        long bytes = 0;
        int count = 0;
        DateTime latest = DateTime.MinValue;
        bool estimated = false;

        if (!IsUsableRoot(root))
        {
            return new FileTreeStats(0, 0, DateTime.MinValue, false);
        }

        var protectedTopDirs = GetProtectedTopLevelDirectories(root, processes);

        foreach (var file in EnumerateFilesUnder(root, ct))
        {
            if (ct.IsCancellationRequested)
            {
                estimated = true;
                break;
            }

            try
            {
                if (protectedTopDirs.Count > 0 && protectedTopDirs.Any(d => file.StartsWith(d + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                var info = new FileInfo(file);
                if (info.Attributes.HasFlag(FileAttributes.ReparsePoint))
                {
                    continue;
                }

                var writeUtc = info.LastWriteTimeUtc;
                if (writeUtc > latest)
                {
                    latest = writeUtc;
                }

                if (writeUtc < cutoff)
                {
                    bytes += info.Length;
                    count++;
                }

                if ((count & 0xFF) == 0 && (count >= maxFiles || watch.Elapsed > budget))
                {
                    estimated = true;
                    break;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                // 单文件状态读取失败跳过
            }
        }

        return new FileTreeStats(bytes, count, latest, estimated);
    }

    public static IEnumerable<string> EnumerateEligibleFiles(
        string root,
        DateTime cutoffUtc,
        string? extensionFilter = null,
        RunningProcessSnapshot? processes = null,
        CancellationToken ct = default)
    {
        if (!IsUsableRoot(root))
        {
            yield break;
        }

        var protectedTopDirs = GetProtectedTopLevelDirectories(root, processes);

        foreach (var file in EnumerateFilesUnder(root, ct))
        {
            ct.ThrowIfCancellationRequested();
            if (protectedTopDirs.Count > 0 && protectedTopDirs.Any(d => file.StartsWith(d + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            string? ext = null;
            if (extensionFilter is not null)
            {
                ext = Path.GetExtension(file);
                if (!string.Equals(ext, extensionFilter, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
            }

            DateTime writeUtc;
            try
            {
                var attrs = File.GetAttributes(file);
                if (attrs.HasFlag(FileAttributes.ReparsePoint))
                {
                    continue;
                }
                writeUtc = File.GetLastWriteTimeUtc(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                continue;
            }

            if (writeUtc < cutoffUtc)
            {
                yield return file;
            }
        }
    }

    public static FileDeleteSummary DeleteDirectoryContents(
        string root,
        DateTime cutoffUtc,
        DiskCleanupSafetyPolicy safetyPolicy,
        string? extensionFilter = null,
        RunningProcessSnapshot? processes = null,
        CancellationToken ct = default)
    {
        var rootError = safetyPolicy.CheckPermanentRoot(root);
        if (rootError is not null)
        {
            return new FileDeleteSummary(0, 0, 0, false);
        }

        long bytes = 0;
        int deleted = 0, skipped = 0;
        bool cancelled = false;
        var touchedDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var rootFull = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar);

        try
        {
            foreach (var file in EnumerateEligibleFiles(root, cutoffUtc, extensionFilter, processes, CancellationToken.None))
            {
                if (ct.IsCancellationRequested)
                {
                    cancelled = true;
                    break;
                }

                if (safetyPolicy.CheckPermanentFileInsideRoot(file, rootFull) is not null)
                {
                    skipped++;
                    continue;
                }

                try
                {
                    var info = new FileInfo(file);
                    var length = info.Length;
                    info.Delete();
                    if (!info.Exists)
                    {
                        bytes += length;
                        deleted++;
                        var parent = Path.GetDirectoryName(file);
                        if (!string.IsNullOrEmpty(parent) && !string.Equals(parent.TrimEnd('\\'), rootFull, StringComparison.OrdinalIgnoreCase))
                        {
                            touchedDirs.Add(parent);
                        }
                    }
                    else
                    {
                        skipped++;
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
                {
                    skipped++;
                }
            }
        }
        finally
        {
            PruneEmptySubdirectories(rootFull, touchedDirs);
        }

        return new FileDeleteSummary(bytes, deleted, skipped, cancelled);
    }

    /// <summary>删除指定的文件集合（仅限定在 rootBoundary 内），并剪枝空子目录。</summary>
    public static FileDeleteSummary DeleteSpecificFiles(
        IEnumerable<string> files,
        string rootBoundary,
        DiskCleanupSafetyPolicy safetyPolicy,
        DateTime? cutoffUtc = null,
        CancellationToken ct = default)
    {
        long bytes = 0;
        int deleted = 0, skipped = 0;
        bool cancelled = false;
        var rootFull = Path.GetFullPath(rootBoundary).TrimEnd(Path.DirectorySeparatorChar);
        var touchedDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var file in files.ToList())
        {
            if (ct.IsCancellationRequested)
            {
                cancelled = true;
                break;
            }

            if (safetyPolicy.CheckPermanentFileInsideRoot(file, rootFull) is not null)
            {
                skipped++;
                continue;
            }

            try
            {
                var info = new FileInfo(file);
                if (!info.Exists || info.Attributes.HasFlag(FileAttributes.ReparsePoint))
                {
                    skipped++;
                    continue;
                }

                if (cutoffUtc is { } cutoff && info.LastWriteTimeUtc >= cutoff)
                {
                    skipped++;
                    continue;
                }

                var length = info.Length;
                info.Delete();
                if (!info.Exists)
                {
                    bytes += length;
                    deleted++;
                    var parent = Path.GetDirectoryName(file);
                    if (!string.IsNullOrEmpty(parent) && !string.Equals(parent.TrimEnd('\\'), rootFull, StringComparison.OrdinalIgnoreCase))
                    {
                        touchedDirs.Add(parent);
                    }
                }
                else
                {
                    skipped++;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                skipped++;
            }
        }

        PruneEmptySubdirectories(rootFull, touchedDirs);
        return new FileDeleteSummary(bytes, deleted, skipped, cancelled);
    }

    public static void PruneEmptySubdirectories(string rootFull, IEnumerable<string> candidateDirs)
    {
        foreach (var dir in candidateDirs.OrderByDescending(d => d.Length).ThenByDescending(d => d.Count(c => c == Path.DirectorySeparatorChar)))
        {
            try
            {
                var trimmed = dir.TrimEnd(Path.DirectorySeparatorChar);
                if (string.Equals(trimmed, rootFull.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase)
                    || !trimmed.StartsWith(rootFull.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                    || !Directory.Exists(trimmed))
                {
                    continue;
                }

                var info = new DirectoryInfo(trimmed);
                if (info.Attributes.HasFlag(FileAttributes.ReparsePoint))
                {
                    continue;
                }

                if (!Directory.EnumerateFileSystemEntries(trimmed).Any())
                {
                    Directory.Delete(trimmed, recursive: false);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                // 目录里又有新文件或权限不足：保留目录即可
            }
        }
    }

    public static HashSet<string> GetProtectedTopLevelDirectories(string root, RunningProcessSnapshot? processes)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (processes is null || string.IsNullOrWhiteSpace(root))
        {
            return set;
        }

        var rootFull = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        var prefix = rootFull + Path.DirectorySeparatorChar;
        foreach (var exe in processes.ExecutablePaths)
        {
            if (!exe.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var relative = exe[prefix.Length..];
            var sep = relative.IndexOf(Path.DirectorySeparatorChar);
            if (sep > 0)
            {
                set.Add(Path.Combine(rootFull, relative[..sep]));
            }
        }
        return set;
    }

    private static bool IsUsableRoot(string root)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
            {
                return false;
            }
            return !new DirectoryInfo(root).Attributes.HasFlag(FileAttributes.ReparsePoint);
        }
        catch
        {
            return false;
        }
    }

    private static IEnumerable<string> EnumerateFilesUnder(string root, CancellationToken ct)
    {
        var rootFull = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        var stack = new Stack<string>();
        stack.Push(rootFull);

        while (stack.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var dir = stack.Pop();

            string[] files = [];
            try
            {
                files = Directory.EnumerateFiles(dir).ToArray();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                continue;
            }

            foreach (var file in files)
            {
                string? safeFile = null;
                try
                {
                    if (!File.GetAttributes(file).HasFlag(FileAttributes.ReparsePoint))
                    {
                        safeFile = file;
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
                {
                }

                if (safeFile is not null)
                {
                    yield return safeFile;
                }
            }

            string[] subDirs = [];
            try
            {
                subDirs = Directory.EnumerateDirectories(dir).ToArray();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
            }

            foreach (var sub in subDirs)
            {
                try
                {
                    var info = new DirectoryInfo(sub);
                    if (!info.Attributes.HasFlag(FileAttributes.ReparsePoint))
                    {
                        stack.Push(sub);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
                {
                }
            }
        }
    }
}
