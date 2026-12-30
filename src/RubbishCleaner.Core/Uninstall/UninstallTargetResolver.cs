using System.Text;
using RubbishCleaner.Core.Models;

namespace RubbishCleaner.Core.Uninstall;

/// <summary>卸载目标发现结果。</summary>
public sealed record UninstallDiscovery(
    InstalledApp? App,
    string? Reason)
{
    public bool Found => App is not null;
}

/// <summary>
/// 从启动项扫描结果（<see cref="SoftwareProfile"/>）出发，找到能真正调用的卸载程序。
///
/// 优先级：
/// <list type="number">
/// <item>路径前缀匹配已装软件的 InstallLocation / UninstallCommand 里的 exe 目录；</item>
/// <item>保守的名称匹配（规范化后一方包含另一方，且匹配片段长度 ≥ 4）；</item>
/// <item>到 exe 所在目录及其上一级找软件自带的卸载器，构造一个 synthetic InstalledApp。</item>
/// </list>
///
/// <b>安全底线</b>：磁盘发现时只调用"明确是卸载器"的文件，绝不把 setup.exe 当卸载器；
/// 也不猜任何静默参数（/S、/qn 等猜错会卡死甚至破坏安装）。
/// </summary>
public sealed class UninstallTargetResolver
{
    /// <summary>按优先级排列的内置卸载器文件名（不含 setup.exe —— 那是安装器，不是卸载器）。</summary>
    public static readonly string[] UninstallerFileNames =
    [
        "uninst.exe",
        "unins000.exe",
        "unins001.exe",
        "uninstall.exe",
        "uninstaller.exe",
    ];

    private const string NotFoundReason =
        "未在注册表和程序目录中找到可用的卸载程序，建议手动删除或到「残留扫描」页清理";

    private const string InvalidArgumentsReason =
        "参数不完整：缺少启动项信息或已安装软件列表";

    public UninstallDiscovery Resolve(SoftwareProfile profile, IReadOnlyList<InstalledApp> installedApps)
    {
        if (profile is null || installedApps is null)
        {
            return new UninstallDiscovery(null, InvalidArgumentsReason);
        }

        var executablePath = profile.ExecutablePath;
        var executableDirectory = string.IsNullOrWhiteSpace(executablePath)
            ? null
            : Path.GetDirectoryName(NormalizePath(executablePath));

        // 1. 路径前缀匹配：目录边界必须严格，C:\App 不能命中 C:\App2。
        foreach (var app in installedApps)
        {
            if (app is null)
            {
                continue;
            }

            var installDir = NormalizeDirectory(app.InstallLocation);
            if (IsUnderDirectory(executablePath, installDir) || IsUnderDirectory(executableDirectory, installDir))
            {
                return new UninstallDiscovery(app, null);
            }

            var uninstallExe = RegistryTextSanitizer.TryExtractExecutable(app.UninstallCommand);
            var uninstallDir = NormalizeDirectory(
                string.IsNullOrWhiteSpace(uninstallExe)
                    ? null
                    : Path.GetDirectoryName(NormalizePath(uninstallExe)));
            if (IsUnderDirectory(executablePath, uninstallDir) || IsUnderDirectory(executableDirectory, uninstallDir))
            {
                return new UninstallDiscovery(app, null);
            }
        }

        // 2. 保守的名称匹配：短名（QQ 等）不参与，避免大面积误命中。
        var profileName = NormalizeName(profile.DisplayName);
        if (profileName.Length >= 4)
        {
            foreach (var app in installedApps)
            {
                if (app is null)
                {
                    continue;
                }

                var appName = NormalizeName(app.DisplayName);
                if (appName.Length < 4)
                {
                    continue;
                }

                if (profileName.Contains(appName, StringComparison.Ordinal) ||
                    appName.Contains(profileName, StringComparison.Ordinal))
                {
                    return new UninstallDiscovery(app, null);
                }
            }
        }

        // 3. 磁盘发现：调用找到的卸载器本身，而不是软件主程序。
        var discovered = FindUninstaller(executablePath);
        if (discovered is not null)
        {
            var synthetic = new InstalledApp
            {
                Id = "disk:" + discovered,
                DisplayName = string.IsNullOrWhiteSpace(profile.DisplayName)
                    ? "未知软件"
                    : profile.DisplayName,
                InstallLocation = Path.GetDirectoryName(discovered) ?? string.Empty,
                RegistryPath = "（磁盘发现，无注册表卸载项）",
                Scope = AppScope.Machine,
                Is32Bit = false,
                IsMsi = false,
                // 不猜静默参数：各软件的静默开关五花八门，猜错会出事。
                UninstallCommand = $"\"{discovered}\"",
            };

            return new UninstallDiscovery(synthetic, null);
        }

        return new UninstallDiscovery(null, NotFoundReason);
    }

    /// <summary>
    /// 在 exe 所在目录及其上一级查找内置卸载器，返回完整路径；找不到返回 null。
    /// 两个目录都找时先看当前目录，同一目录内按 <see cref="UninstallerFileNames"/> 的优先级。
    /// </summary>
    public string? FindUninstaller(string? executablePath)
    {
        if (string.IsNullOrWhiteSpace(executablePath) || !Path.IsPathRooted(executablePath))
        {
            return null;
        }

        var directory = Path.GetDirectoryName(NormalizePath(executablePath));
        if (string.IsNullOrWhiteSpace(directory))
        {
            return null;
        }

        foreach (var dir in new[] { directory, Path.GetDirectoryName(directory) })
        {
            if (string.IsNullOrWhiteSpace(dir))
            {
                continue;
            }

            var files = TryIndexFiles(dir);
            foreach (var fileName in UninstallerFileNames)
            {
                if (files.TryGetValue(fileName, out var fullPath))
                {
                    return fullPath;
                }
            }
        }

        return null;
    }

    /// <summary>枚举目录下的文件并按文件名（不区分大小写）建索引；访问失败返回空表，不抛异常。</summary>
    private static Dictionary<string, string> TryIndexFiles(string directory)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (!Directory.Exists(directory))
            {
                return result;
            }

            foreach (var file in Directory.EnumerateFiles(directory))
            {
                var name = Path.GetFileName(file);
                if (!string.IsNullOrEmpty(name))
                {
                    // 用索引器而不是 Add：大小写不同的重名文件不应让整个查找抛异常。
                    result[name] = file;
                }
            }
        }
        catch
        {
            // 访问被拒 / 目录在枚举过程中消失 / 路径非法：当作没有文件。
        }

        return result;
    }

    /// <summary>target（文件或目录）是否位于 directory 之下或与之相等；带目录边界，不区分大小写。</summary>
    private static bool IsUnderDirectory(string? target, string? directory)
    {
        if (string.IsNullOrWhiteSpace(target) || string.IsNullOrWhiteSpace(directory))
        {
            return false;
        }

        var normalizedTarget = NormalizePath(target).TrimEnd(Path.DirectorySeparatorChar);
        var dir = NormalizeDirectory(directory);
        if (dir is null)
        {
            return false;
        }

        return string.Equals(normalizedTarget, dir, StringComparison.OrdinalIgnoreCase) ||
               normalizedTarget.StartsWith(dir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    private static string NormalizePath(string path) =>
        path.Trim().Trim('"').Replace('/', Path.DirectorySeparatorChar);

    private static string? NormalizeDirectory(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        var normalized = NormalizePath(path)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return normalized.Length == 0 ? null : normalized;
    }

    /// <summary>规范化软件名：只保留字母与数字并转小写（中文字符属于 letter，会保留）。</summary>
    private static string NormalizeName(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(text.Length);
        foreach (var ch in text)
        {
            if (char.IsLetterOrDigit(ch))
            {
                builder.Append(char.ToLowerInvariant(ch));
            }
        }

        return builder.ToString();
    }
}
