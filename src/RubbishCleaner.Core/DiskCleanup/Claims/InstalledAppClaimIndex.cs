using RubbishCleaner.Common.Win32;
using RubbishCleaner.Core.Leftover;
using RubbishCleaner.Core.Models;
using RubbishCleaner.Core.Uninstall;

namespace RubbishCleaner.Core.DiskCleanup.Claims;

public sealed class InstalledAppClaimIndex
{
    private static readonly HashSet<string> GenericTokenBlacklist = new(StringComparer.OrdinalIgnoreCase)
    {
        "app", "apps", "bin", "client", "software", "program", "programs", "data", "common",
        "files", "file", "share", "shared", "lib", "libs", "src", "dist", "main", "core",
        "setup", "install", "installer", "update", "updater", "updates", "temp", "cache",
        "service", "services", "driver", "drivers", "system", "windows", "microsoft", "default",
        "uninstall", "launcher", "tool", "tools", "plugin", "plugins", "extension", "extensions",
    };

    private readonly HashSet<string> _installTokens = new(StringComparer.Ordinal);
    private readonly HashSet<string> _updaterTokenAliases = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<string> PathClaims { get; private init; } = [];
    public IReadOnlyCollection<string> InstallTokens => _installTokens;
    public IReadOnlyList<string> DegradedSources { get; private init; } = [];
    public IReadOnlyList<string> ShortcutTargetPaths { get; private init; } = [];
    public RunningProcessSnapshot Processes { get; private init; } = new([]);

    private readonly HashSet<string> _pathClaimSet = new(StringComparer.OrdinalIgnoreCase);

    private InstalledAppClaimIndex()
    {
    }

    /// <summary>
    /// 构建四层跨盘归属索引：
    /// 1) 路径声明（InstallLocation / Uninstall / DisplayIcon / AdditionalClaimPaths）
    /// 2) 安装目录叶名 token（跨盘英文/拼音目录匹配）
    /// 3) 桌面与开始菜单 .lnk 目标（IShellLinkW COM，复用 ShellLinkReader）
    /// 4) 运行中进程路径（用于执行前阻塞）
    /// </summary>
    public static InstalledAppClaimIndex Build(
        IReadOnlyList<InstalledApp> apps,
        IReadOnlyList<string>? additionalClaimPaths = null,
        IEnumerable<string>? shortcutDirectories = null,
        bool scanDefaultShortcuts = true,
        RunningProcessSnapshot? processes = null,
        Func<string, ShellLinkInfo>? linkReader = null)
    {
        ArgumentNullException.ThrowIfNull(apps);

        var claims = PathClaimGuard.BuildClaims(apps);
        foreach (var extra in additionalClaimPaths ?? [])
        {
            PathClaimGuard.AddClaim(claims, extra);
        }

        var tokens = new HashSet<string>(StringComparer.Ordinal);
        void AddTokenFromDirectory(string? dir)
        {
            if (string.IsNullOrWhiteSpace(dir)) return;
            try
            {
                var leaf = Path.GetFileName(dir.TrimEnd(Path.DirectorySeparatorChar));
                AddTokenValue(tokens, leaf);

                var parent = Path.GetDirectoryName(dir.TrimEnd(Path.DirectorySeparatorChar));
                if (!string.IsNullOrWhiteSpace(parent))
                {
                    AddTokenValue(tokens, Path.GetFileName(parent));
                }
            }
            catch
            {
                // 非法路径忽略
            }
        }

        foreach (var app in apps)
        {
            AddTokenFromDirectory(app.InstallLocation);
            var iconExe = PathClaimGuard.ExtractExecutableFromDisplayIcon(app.DisplayIcon);
            if (!string.IsNullOrWhiteSpace(iconExe) && Path.IsPathRooted(iconExe))
            {
                AddTokenFromDirectory(Path.GetDirectoryName(iconExe));
            }
            var uninstExe = RegistryTextSanitizer.TryExtractExecutable(app.UninstallCommand);
            if (!string.IsNullOrWhiteSpace(uninstExe) && Path.IsPathRooted(uninstExe))
            {
                AddTokenFromDirectory(Path.GetDirectoryName(uninstExe));
            }
        }

        foreach (var extra in additionalClaimPaths ?? [])
        {
            AddTokenFromDirectory(extra);
        }

        var degraded = new List<string>();
        var shortcutTargets = new List<string>();
        var readLink = linkReader ?? ShellLinkReader.Read;

        var shortcutRoots = new List<string>();
        if (shortcutDirectories is not null)
        {
            shortcutRoots.AddRange(shortcutDirectories.Where(d => !string.IsNullOrWhiteSpace(d)));
        }
        if (scanDefaultShortcuts)
        {
            shortcutRoots.AddRange(DefaultShortcutDirectories());
        }

        var seenLinks = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in shortcutRoots.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!Directory.Exists(root))
            {
                continue;
            }

            foreach (var linkFile in EnumerateLnkFiles(root, maxCount: 5000))
            {
                if (!seenLinks.Add(linkFile))
                {
                    continue;
                }

                try
                {
                    var info = readLink(linkFile);
                    if (info.Error is not null || string.IsNullOrWhiteSpace(info.TargetPath))
                    {
                        if (info.Error is not null && degraded.Count < 20)
                        {
                            degraded.Add($"快捷方式解析失败 {Path.GetFileName(linkFile)}：{info.Error}");
                        }
                        continue;
                    }

                    var target = info.TargetPath;
                    if (!Path.IsPathRooted(target))
                    {
                        continue;
                    }

                    shortcutTargets.Add(target);
                    var targetDir = Directory.Exists(target) ? target : Path.GetDirectoryName(target);
                    if (!string.IsNullOrWhiteSpace(targetDir))
                    {
                        PathClaimGuard.AddClaim(claims, targetDir);
                        PathClaimGuard.AddClaim(claims, Path.GetDirectoryName(targetDir.TrimEnd(Path.DirectorySeparatorChar)));
                        AddTokenFromDirectory(targetDir);
                    }

                    if (!string.IsNullOrWhiteSpace(info.WorkingDirectory) && Path.IsPathFullyQualified(info.WorkingDirectory))
                    {
                        PathClaimGuard.AddClaim(claims, info.WorkingDirectory);
                    }
                }
                catch (Exception ex)
                {
                    if (degraded.Count < 20)
                    {
                        degraded.Add($"读取快捷方式异常 {linkFile}：{ex.Message}");
                    }
                }
            }
        }

        var index = new InstalledAppClaimIndex
        {
            PathClaims = claims.ToList(),
            DegradedSources = degraded,
            ShortcutTargetPaths = shortcutTargets,
            Processes = processes ?? new RunningProcessSnapshotProvider().Capture(),
        };
        foreach (var t in tokens) index._installTokens.Add(t);
        foreach (var c in claims) index._pathClaimSet.Add(c);
        return index;
    }

    private static IEnumerable<string> DefaultShortcutDirectories()
    {
        var candidates = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu),
        };
        foreach (var c in candidates)
        {
            if (!string.IsNullOrWhiteSpace(c))
            {
                yield return c;
            }
        }

        // StartMenu 下 Programs 子目录通常才是真正放软件 .lnk 的地方
        foreach (var startMenu in candidates.Where(c => !string.IsNullOrWhiteSpace(c) && c.Contains("Start Menu", StringComparison.OrdinalIgnoreCase)))
        {
            yield return Path.Combine(startMenu!, "Programs");
        }
    }

    private static IEnumerable<string> EnumerateLnkFiles(string root, int maxCount)
    {
        var results = new List<string>();
        var stack = new Stack<string>();
        stack.Push(root);
        while (stack.Count > 0 && results.Count < maxCount)
        {
            var dir = stack.Pop();
            string[] files;
            try { files = Directory.EnumerateFiles(dir, "*.lnk", SearchOption.TopDirectoryOnly).ToArray(); }
            catch { continue; }
            results.AddRange(files);
            if (results.Count >= maxCount) break;

            string[] dirs;
            try { dirs = Directory.EnumerateDirectories(dir, "*", SearchOption.TopDirectoryOnly).ToArray(); }
            catch { continue; }
            foreach (var sub in dirs)
            {
                try
                {
                    if (!new DirectoryInfo(sub).Attributes.HasFlag(FileAttributes.ReparsePoint))
                    {
                        stack.Push(sub);
                    }
                }
                catch { }
            }
        }
        return results.Take(maxCount);
    }

    private static void AddTokenValue(HashSet<string> tokens, string? rawName)
    {
        if (string.IsNullOrWhiteSpace(rawName))
        {
            return;
        }

        var baseName = StripUpdaterSuffix(rawName.Trim());
        var normalized = SoftwareNameNormalizer.Normalize(baseName);
        if (normalized.Length < 3 || GenericTokenBlacklist.Contains(baseName) || GenericTokenBlacklist.Contains(normalized))
        {
            return;
        }
        tokens.Add(normalized);
    }

    public static string StripUpdaterSuffix(string directoryName)
    {
        if (directoryName.EndsWith("-updater", StringComparison.OrdinalIgnoreCase))
        {
            return directoryName[..^8];
        }
        if (directoryName.EndsWith("_updater", StringComparison.OrdinalIgnoreCase))
        {
            return directoryName[..^8];
        }
        return directoryName;
    }

    public static bool IsUpdaterDirectoryName(string directoryName)
        => directoryName.EndsWith("-updater", StringComparison.OrdinalIgnoreCase)
           || directoryName.EndsWith("_updater", StringComparison.OrdinalIgnoreCase);

    public bool IsPathClaimed(string path)
        => PathClaimGuard.IsClaimed(path, _pathClaimSet);

    public bool MatchesInstallToken(string directoryPathOrName)
    {
        if (string.IsNullOrWhiteSpace(directoryPathOrName))
        {
            return false;
        }

        var name = directoryPathOrName.Contains('\\') || directoryPathOrName.Contains('/')
            ? Path.GetFileName(directoryPathOrName.TrimEnd(Path.DirectorySeparatorChar))
            : directoryPathOrName;
        var normalized = SoftwareNameNormalizer.Normalize(StripUpdaterSuffix(name));
        return normalized.Length >= 3 && _installTokens.Contains(normalized);
    }

    public bool IsClaimedByLayer1To3(string directoryPath)
        => IsPathClaimed(directoryPath) || MatchesInstallToken(directoryPath);

    /// <summary>返回目录内正在运行的 exe 路径；无则返回 null。</summary>
    public string? FindRunningExecutableIn(string directoryPath)
        => Processes.GetExecutablesUnder(directoryPath).FirstOrDefault();
}
