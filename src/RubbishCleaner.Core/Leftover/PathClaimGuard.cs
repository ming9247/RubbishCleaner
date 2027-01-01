using RubbishCleaner.Core.Models;
using RubbishCleaner.Core.Uninstall;

namespace RubbishCleaner.Core.Leftover;

/// <summary>
/// 已安装软件对磁盘路径的“认领”判定，供通用残留与卸载后定向残留共用。
/// </summary>
public static class PathClaimGuard
{
    private const int MinimumClaimDepth = 2;

    private static readonly HashSet<string> NonClaimableLeafNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Program Files", "Program Files (x86)", "ProgramData", "Users", "AppData",
        "Local", "Roaming", "LocalLow", "Common Files", "Windows",
    };

    public static HashSet<string> BuildClaims(IReadOnlyList<InstalledApp> apps)
    {
        ArgumentNullException.ThrowIfNull(apps);

        var claims = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var app in apps)
        {
            AddClaim(claims, app.InstallLocation);

            var iconExe = ExtractExecutableFromDisplayIcon(app.DisplayIcon);
            if (!string.IsNullOrWhiteSpace(iconExe) && Path.IsPathRooted(iconExe))
            {
                AddClaim(claims, Path.GetDirectoryName(iconExe));
            }

            var exe = RegistryTextSanitizer.TryExtractExecutable(app.UninstallCommand);
            if (!string.IsNullOrWhiteSpace(exe) && Path.IsPathRooted(exe))
            {
                var directory = Path.GetDirectoryName(exe);
                AddClaim(claims, directory);
                AddClaim(claims, directory is null ? null : Path.GetDirectoryName(directory));
            }
        }

        return claims;
    }

    public static HashSet<string> BuildClaims(InstalledAppsResult installed, IEnumerable<string>? additional = null)
    {
        ArgumentNullException.ThrowIfNull(installed);

        var claims = BuildClaims(installed.Apps);
        foreach (var path in installed.ClaimPaths.Concat(additional ?? []))
        {
            AddClaim(claims, path);
        }

        return claims;
    }

    public static void AddClaim(HashSet<string> claims, string? path)
    {
        ArgumentNullException.ThrowIfNull(claims);

        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        var trimmed = path.Trim().Trim('"').TrimEnd(Path.DirectorySeparatorChar);
        if (trimmed.Length < 4 || !Path.IsPathRooted(trimmed))
        {
            return;
        }

        var root = Path.GetPathRoot(trimmed);
        if (!string.IsNullOrEmpty(root)
            && string.Equals(trimmed.TrimEnd(Path.DirectorySeparatorChar), root.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var segments = trimmed.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length < MinimumClaimDepth || NonClaimableLeafNames.Contains(Path.GetFileName(trimmed)))
        {
            return;
        }

        claims.Add(trimmed);
    }

    /// <summary>双向判断：目标位于认领目录内，或目标包含某个认领目录，都视为有主。</summary>
    public static bool IsClaimed(string directoryPath, ISet<string> claims)
    {
        if (claims.Count == 0 || string.IsNullOrWhiteSpace(directoryPath))
        {
            return false;
        }

        var path = directoryPath.TrimEnd(Path.DirectorySeparatorChar);
        if (claims.Contains(path))
        {
            return true;
        }

        foreach (var claim in claims)
        {
            if (path.StartsWith(claim + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                || claim.StartsWith(path + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    public static string? ExtractExecutableFromDisplayIcon(string? displayIcon)
    {
        if (string.IsNullOrWhiteSpace(displayIcon))
        {
            return null;
        }

        var text = displayIcon.Trim();
        if (text.StartsWith('"'))
        {
            var close = text.IndexOf('"', 1);
            if (close > 1)
            {
                text = text[1..close];
            }
        }

        var exeIndex = text.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        if (exeIndex > 0)
        {
            return text[..(exeIndex + 4)];
        }

        var comma = text.IndexOf(',');
        var candidate = (comma > 0 ? text[..comma] : text).Trim().Trim('"');
        return candidate.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? candidate : null;
    }
}
