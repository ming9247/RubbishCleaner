namespace RubbishCleaner.Core.DiskCleanup;

/// <summary>
/// 磁盘空间清理专用安全护栏（区别于 LeftoverSafetyGuard）。
/// 负责：固定白名单根校验、全局禁区、重解析点拒绝、回收站 260 字符上限。
/// </summary>
public sealed class DiskCleanupSafetyPolicy
{
    private readonly HashSet<string> _allowedPermanentRoots = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _additionalRoots = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _protectedExactRoots = [];
    private readonly List<string> _selfDirectories = [];
    private readonly string _windowsDir;
    private readonly string _programDataDir;

    public DiskCleanupSafetyPolicy(
        IEnumerable<string>? additionalAllowedRoots = null,
        IEnumerable<UserProfileContext>? profiles = null,
        string? windowsDirectory = null,
        string? programDataDirectory = null,
        string? selfBaseDirectory = null)
    {
        _windowsDir = Path.GetFullPath(windowsDirectory ?? Environment.GetFolderPath(Environment.SpecialFolder.Windows))
            .TrimEnd(Path.DirectorySeparatorChar);
        _programDataDir = Path.GetFullPath(programDataDirectory ?? Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData))
            .TrimEnd(Path.DirectorySeparatorChar);

        AddProtectedExact(_windowsDir);

        foreach (var special in new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            Environment.GetFolderPath(Environment.SpecialFolder.MyMusic),
        })
        {
            AddProtectedExact(special);
        }

        var resolvedProfiles = (profiles ?? UserProfilePaths.EnumerateRealProfiles()).ToList();
        foreach (var profile in resolvedProfiles)
        {
            AddProtectedExact(profile.ProfileRootPath);
            AddProtectedExact(Path.Combine(profile.ProfileRootPath, "Desktop"));
            AddProtectedExact(Path.Combine(profile.ProfileRootPath, "Documents"));
            AddProtectedExact(Path.Combine(profile.ProfileRootPath, "Downloads"));
            AddProtectedExact(Path.Combine(profile.LocalAppData, "Packages"));

            AddPermanentRoot(Path.Combine(profile.LocalAppData, "Temp"));
            AddPermanentRoot(Path.Combine(profile.LocalAppData, "CrashDumps"));
            AddPermanentRoot(Path.Combine(profile.LocalAppData, "uv", "cache"));
            AddPermanentRoot(Path.Combine(profile.LocalAppData, "pip", "cache"));
            AddPermanentRoot(Path.Combine(profile.LocalAppData, "npm-cache"));
            AddPermanentRoot(Path.Combine(profile.RoamingAppData, "npm-cache"));
            AddPermanentRoot(Path.Combine(profile.LocalAppData, "NuGet", "v3-cache"));
            AddPermanentRoot(Path.Combine(profile.ProfileRootPath, ".nuget", "packages"));
        }

        AddPermanentRoot(Path.Combine(_windowsDir, "Temp"));
        AddPermanentRoot(Path.Combine(_windowsDir, "Minidump"));
        AddPermanentRoot(Path.Combine(_windowsDir, "SoftwareDistribution", "Download"));
        AddPermanentRoot(Path.Combine(_programDataDir, "Microsoft", "Windows", "WER", "ReportQueue"));
        AddPermanentRoot(Path.Combine(_programDataDir, "Microsoft", "Windows", "WER", "ReportArchive"));

        _selfDirectories.Add(Path.Combine(_programDataDir, "RubbishCleaner"));
        foreach (var profile in resolvedProfiles)
        {
            _selfDirectories.Add(Path.Combine(profile.LocalAppData, "RubbishCleaner"));
        }

        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrWhiteSpace(localAppData))
        {
            _selfDirectories.Add(Path.Combine(localAppData, "RubbishCleaner"));
        }

        _selfDirectories.Add(selfBaseDirectory ?? AppContext.BaseDirectory);
        _selfDirectories.Add(Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory);

        foreach (var extra in additionalAllowedRoots ?? [])
        {
            if (!string.IsNullOrWhiteSpace(extra))
            {
                _additionalRoots.Add(Normalize(extra));
            }
        }
    }

    public IReadOnlyCollection<string> AllowedPermanentRoots => _allowedPermanentRoots;

    private void AddPermanentRoot(string path)
        => _allowedPermanentRoots.Add(Normalize(path));

    private void AddProtectedExact(string? path)
    {
        if (!string.IsNullOrWhiteSpace(path))
        {
            _protectedExactRoots.Add(Normalize(path));
        }
    }

    private static string Normalize(string path)
        => Path.GetFullPath(path.Trim()).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

    private static bool IsVolumeRootPath(string full)
    {
        var root = Path.GetPathRoot(full);
        return !string.IsNullOrEmpty(root)
               && string.Equals(full.TrimEnd(Path.DirectorySeparatorChar), root.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase);
    }

    public bool IsInsideProtectedOrForbiddenPath(string path)
    {
        string full;
        try { full = Path.GetFullPath(path); }
        catch { return true; }

        var norm = full.Replace('/', '\\');
        var padded = norm.EndsWith('\\') ? norm : norm + "\\";

        string[] forbiddenFragments =
        [
            @"\Windows\Installer\",
            @"\Package Cache\",
            @"\WinSxS\",
            @"\Windows\WinSxS\",
            @"\SoftwareDistribution\DataStore\",
            @"\Windows\System32\",
            @"\Windows\Prefetch\",
        ];
        foreach (var fragment in forbiddenFragments)
        {
            if (padded.Contains(fragment, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        foreach (var selfDir in _selfDirectories)
        {
            if (string.IsNullOrWhiteSpace(selfDir))
            {
                continue;
            }
            var selfNorm = selfDir.Replace('/', '\\').TrimEnd('\\');
            if (norm.StartsWith(selfNorm + "\\", StringComparison.OrdinalIgnoreCase)
                || string.Equals(norm, selfNorm, StringComparison.OrdinalIgnoreCase)
                || selfNorm.StartsWith(norm + "\\", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        foreach (var protectedRoot in _protectedExactRoots)
        {
            var p = protectedRoot.Replace('/', '\\');
            if (string.Equals(norm, p, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            // 仅 UWP 应用包目录需要整棵子树禁止；用户目录/桌面/下载只做精确相等保护，
            // 否则其下 AppData 的回收站目标会被全部误拒。
            if (p.EndsWith(@"\Packages", StringComparison.OrdinalIgnoreCase)
                && norm.StartsWith(p + "\\", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>校验「可永久删除其内容」的目标根目录；返回 null 表示允许。</summary>
    public string? CheckPermanentRoot(string? rootPath)
    {
        if (string.IsNullOrWhiteSpace(rootPath))
        {
            return "目标路径为空";
        }

        if (!Path.IsPathFullyQualified(rootPath))
        {
            return "目标路径不是完全限定的绝对路径";
        }

        string full;
        try { full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(rootPath)); }
        catch { return "目标路径无法规范化"; }

        if (IsVolumeRootPath(full))
        {
            return "盘符根目录绝不能清理";
        }

        if (IsProtectedOrSystemRoot(full))
        {
            return "目标位于系统保护目录或本工具自身目录内，拒绝永久清理";
        }

        try
        {
            if (Directory.Exists(full) && new DirectoryInfo(full).Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                return "目标根目录是重解析点（符号链接/目录联接），拒绝清理";
            }
        }
        catch
        {
            return "无法读取目标根目录属性";
        }

        if (_allowedPermanentRoots.Contains(full))
        {
            return null;
        }

        if (IsBrowserCacheRoot(full))
        {
            return null;
        }

        foreach (var extra in _additionalRoots)
        {
            if (string.Equals(full, extra, StringComparison.OrdinalIgnoreCase)
                || full.StartsWith(extra + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
        }

        return "目标目录不在磁盘空间清理白名单根目录内，拒绝永久删除";
    }

    private bool IsProtectedOrSystemRoot(string full)
    {
        var norm = full.Replace('/', '\\');
        if (norm.Contains(@"\Windows\Installer", StringComparison.OrdinalIgnoreCase)
            || norm.Contains(@"\Package Cache", StringComparison.OrdinalIgnoreCase)
            || norm.Contains(@"WinSxS", StringComparison.OrdinalIgnoreCase)
            || norm.Contains(@"\DataStore", StringComparison.OrdinalIgnoreCase)
            || norm.Contains(@"\System32", StringComparison.OrdinalIgnoreCase)
            || norm.Contains(@"\Windows\Prefetch", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        foreach (var selfDir in _selfDirectories)
        {
            if (string.IsNullOrWhiteSpace(selfDir)) continue;
            var selfNorm = selfDir.Replace('/', '\\').TrimEnd('\\');
            if (norm.StartsWith(selfNorm, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        foreach (var protectedRoot in _protectedExactRoots)
        {
            if (string.Equals(norm, protectedRoot.Replace('/', '\\'), StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsBrowserCacheRoot(string full)
    {
        var norm = full.Replace('/', '\\');
        var markers = new[]
        {
            @"\Google\Chrome\User Data\",
            @"\Microsoft\Edge\User Data\",
        };
        foreach (var marker in markers)
        {
            var index = norm.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (index < 0) continue;
            var tail = norm[(index + marker.Length)..];
            var parts = tail.Split('\\', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 2
                && (parts[0].Equals("Default", StringComparison.OrdinalIgnoreCase)
                    || parts[0].StartsWith("Profile ", StringComparison.OrdinalIgnoreCase))
                && (parts[1].Equals("Cache", StringComparison.OrdinalIgnoreCase)
                    || parts[1].Equals("Code Cache", StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>校验目标文件是否严格位于已允许清理的根目录内部。</summary>
    public string? CheckPermanentFileInsideRoot(string filePath, string allowedRoot)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !Path.IsPathFullyQualified(filePath))
        {
            return "文件路径不是绝对路径";
        }

        string full;
        string root;
        try
        {
            full = Path.GetFullPath(filePath);
            root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(allowedRoot));
        }
        catch { return "路径无法规范化"; }

        if (full.Length <= root.Length + 1
            || !full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            return "文件不在目标根目录内部";
        }

        try
        {
            if (File.Exists(full) && new FileInfo(full).Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                return "文件是重解析点，跳过";
            }
        }
        catch { return "无法读取文件属性"; }

        if (IsProtectedOrSystemRoot(full))
        {
            return "文件位于系统保护或本工具目录下";
        }

        return null;
    }

    /// <summary>回收站移动校验：长度 &lt; 260、绝对路径、非重解析点、不在禁区。</summary>
    public string? CheckRecycleBinTarget(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return "路径为空";
        }

        string full;
        try { full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)); }
        catch { return "路径无法规范化"; }

        if (full.Length >= 260)
        {
            return "路径长度超过回收站安全上限（260 字符），请手动处理";
        }

        if (!Path.IsPathFullyQualified(path))
        {
            return "不是完全限定的绝对路径";
        }

        if (IsVolumeRootPath(full))
        {
            return "盘符根目录不能移入回收站";
        }

        if (IsInsideProtectedOrForbiddenPath(full) || IsProtectedOrSystemRoot(full))
        {
            return "目标位于系统保护目录内，拒绝移入回收站";
        }

        try
        {
            var attrs = File.GetAttributes(full);
            if (attrs.HasFlag(FileAttributes.ReparsePoint))
            {
                return "目标是符号链接或目录联接，拒绝移入回收站";
            }
        }
        catch (FileNotFoundException)
        {
            return "目标不存在";
        }
        catch (DirectoryNotFoundException)
        {
            return "目标不存在";
        }
        catch (Exception ex)
        {
            return $"无法读取目标属性：{ex.Message}";
        }

        return null;
    }
}
