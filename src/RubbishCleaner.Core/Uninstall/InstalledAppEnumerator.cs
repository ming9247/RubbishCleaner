using Microsoft.Win32;
using RubbishCleaner.Core.Models;

using RubbishCleaner.Core.Leftover;

namespace RubbishCleaner.Core.Uninstall;

/// <summary>软件列表枚举结果。</summary>
public sealed record InstalledAppsResult(
    IReadOnlyList<InstalledApp> Apps,
    int TotalRawEntries,
    int FilteredOut,
    string? Error = null)
{
    public bool HasError => Error is not null;

    /// <summary>
    /// <b>全部</b>注册表条目给出的路径证据（含被过滤掉的系统组件、无名称条目）。
    ///
    /// 专门给残留扫描用：判定"这个目录有没有主"时，不能只看<b>可展示</b>的软件——
    /// 一个 <c>SystemComponent=1</c> 的补丁、或者一条没有 DisplayName 的组件条目，
    /// 在磁盘上占的目录同样是<b>有主的</b>。
    ///
    /// 实测踩过：本机 Adobe CoreSync 的注册表条目没有 DisplayName（被过滤，不展示），
    /// 于是 <c>Program Files (x86)\Adobe\Adobe Sync\...\customhook</c> 里那个
    /// <c>uninstall.exe</c> 被判成"孤儿卸载程序"，成为一条真实的误报。
    /// </summary>
    public IReadOnlyList<string> ClaimPaths { get; init; } = [];
}

/// <summary>
/// 从 Uninstall 注册表键枚举已安装软件。
///
/// 数据源三处（覆盖绝大多数安装方式）：
/// <list type="bullet">
/// <item>HKLM 64 位</item>
/// <item>HKLM WOW6432Node（32 位程序）</item>
/// <item>HKCU（仅当前用户安装）</item>
/// </list>
///
/// <b>过滤规则（很重要）</b>：实测本机 492 个有名字的条目里，376 个是 <c>SystemComponent=1</c>。
/// 这些是系统补丁/组件/运行库，若全部列出来，真正的软件会被淹没在噪声里。
/// </summary>
public sealed class InstalledAppEnumerator
{
    private const string UninstallPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";

    private static readonly (RegistryHive Hive, RegistryView View, AppScope Scope, bool Is32Bit)[] Sources =
    [
        (RegistryHive.LocalMachine, RegistryView.Registry64, AppScope.Machine, false),
        (RegistryHive.LocalMachine, RegistryView.Registry32, AppScope.Machine, true),
        (RegistryHive.CurrentUser, RegistryView.Registry64, AppScope.User, false),
    ];

    /// <summary>枚举已安装软件；单个键读取失败只跳过，不影响整体。</summary>
    public InstalledAppsResult Enumerate()
    {
        var apps = new List<InstalledApp>();
        var claimPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var total = 0;
        var filtered = 0;
        string? error = null;

        foreach (var (hive, view, scope, is32) in Sources)
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(hive, view);
                using var key = baseKey.OpenSubKey(UninstallPath, writable: false);
                if (key is null)
                {
                    continue;
                }

                foreach (var subKeyName in key.GetSubKeyNames())
                {
                    total++;
                    try
                    {
                        using var sub = key.OpenSubKey(subKeyName, writable: false);
                        if (sub is null)
                        {
                            filtered++;
                            continue;
                        }

                        var app = ReadEntry(sub, subKeyName, hive, view, scope, is32);

                        // 无论这条目是否可展示，都把它的路径证据记下来给残留扫描用。
                        // 判定"目录有主"必须覆盖 SystemComponent / 无名称等被过滤的条目，
                        // 否则会把在用的目录误报成残留（实测：Adobe CoreSync 就是无名称条目）。
                        CollectClaimPaths(sub, claimPaths);

                        if (app is null)
                        {
                            filtered++;
                            continue;
                        }

                        apps.Add(app);
                    }
                    catch
                    {
                        // 单个条目损坏（实测存在）不应中断整轮枚举
                        filtered++;
                    }
                }
            }
            catch (Exception ex)
            {
                error ??= ex.Message;
            }
        }

        // 按名称排序，便于用户查找
        var ordered = apps
            .OrderBy(a => a.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        return new InstalledAppsResult(ordered, total, filtered, error)
        {
            ClaimPaths = claimPaths.OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList(),
        };
    }

    /// <summary>
    /// 收集一条注册表条目的路径证据，用于"这个目录有没有主"的判定。
    ///
    /// <b>为什么不复用 <see cref="ReadEntry"/></b>：ReadEntry 会在
    /// <c>SystemComponent=1</c> / 无 DisplayName / 无卸载命令 等情况下返回 null，
    /// 但这些条目<b>在磁盘上占的目录同样是有主的</b>。残留扫描必须看到它们，
    /// 否则会把在用的目录误报成残留。
    ///
    /// 取两处：<c>InstallLocation</c>，以及卸载命令里可执行文件所在目录的<b>上一级</b>
    /// （很多组件把卸载器放在 <c>Vendor\Common\Uninstaller.exe</c>，真正属于它的目录在上一层）。
    /// </summary>
    private static void CollectClaimPaths(RegistryKey sub, HashSet<string> claims)
    {
        void Add(string? path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return;
            }

            var trimmed = path.Trim().Trim('"').TrimEnd(Path.DirectorySeparatorChar);
            if (trimmed.Length >= 4 && Path.IsPathRooted(trimmed))
            {
                claims.Add(trimmed);
            }
        }

        try
        {
            var location = RegistryTextSanitizer.Clean(sub.GetValue("InstallLocation") as string);
            Add(location);

            var iconRaw = sub.GetValue("DisplayIcon") as string;
            var iconExe = PathClaimGuard.ExtractExecutableFromDisplayIcon(iconRaw);
            if (!string.IsNullOrWhiteSpace(iconExe) && Path.IsPathRooted(iconExe))
            {
                Add(Path.GetDirectoryName(iconExe));
            }

            var command = RegistryTextSanitizer.Clean(sub.GetValue("UninstallString") as string);
            var exe = RegistryTextSanitizer.TryExtractExecutable(command);
            if (!string.IsNullOrWhiteSpace(exe) && Path.IsPathRooted(exe))
            {
                var directory = Path.GetDirectoryName(exe);
                Add(directory);

                // 上一级：卸载器常常被放在 "<Vendor>\Common\" 之类的共享目录里，
                // 真正属于这个软件的目录在上一层（实测 Adobe HDBox、Autodesk AdODIS）。
                Add(directory is null ? null : Path.GetDirectoryName(directory));
            }
        }
        catch
        {
            // 单条条目读失败不影响整轮枚举
        }
    }

    /// <summary>
    /// 读取单个条目；不满足"可展示软件"条件时返回 null。
    ///
    /// <b>为什么有"抢救"逻辑</b>：360 这类软件会刻意用 SystemComponent / ParentKeyName /
    /// NoRemove 把自己标记成"系统组件 / 不可卸载"，以此阻止第三方工具卸载，但它自己
    /// 带着真实可用的 uninst.exe。对这类条目做一次抢救，让用户能调用软件自带卸载程序。
    /// </summary>
    private static InstalledApp? ReadEntry(
        RegistryKey sub,
        string subKeyName,
        RegistryHive hive,
        RegistryView view,
        AppScope scope,
        bool is32Bit)
    {
        var displayName = RegistryTextSanitizer.Clean(sub.GetValue("DisplayName") as string);
        if (displayName is null)
        {
            return null;   // 无名称的不是可展示软件（这条规则没有任何例外）
        }

        var uninstallRaw = sub.GetValue("UninstallString") as string;
        var uninstall = RegistryTextSanitizer.Clean(uninstallRaw);
        var quietRaw = sub.GetValue("QuietUninstallString") as string;
        var quiet = RegistryTextSanitizer.Clean(quietRaw);

        // 被厂商刻意隐藏的条目：默认仍过滤，但有机会被抢救回来。
        var hidden =
            (sub.GetValue("SystemComponent") is int sc && sc == 1) ||
            !string.IsNullOrWhiteSpace(sub.GetValue("ParentKeyName") as string) ||
            (sub.GetValue("NoRemove") is int nr && nr == 1);

        string chosenCommand;
        if (hidden)
        {
            if (!TrySalvage(displayName, uninstall, quiet, out chosenCommand))
            {
                return null;
            }

            // 抢救只允许磁盘上真实存在、且不是 Windows 系统组件的卸载器。
            // System32 里的 exe 几乎都是系统组件，不能因为"恰好能执行"就当软件列出来。
            var salvageExe = RegistryTextSanitizer.TryExtractExecutable(chosenCommand);
            if (salvageExe is null || IsInsideWindowsDirectory(salvageExe))
            {
                return null;
            }
        }
        else
        {
            if (uninstall is null)
            {
                return null;   // 普通条目没有卸载命令就对"卸载工具"无意义
            }

            chosenCommand = uninstall;
        }

        var publisherRaw = sub.GetValue("Publisher") as string;
        var locationRaw = sub.GetValue("InstallLocation") as string;
        var versionRaw = sub.GetValue("DisplayVersion") as string;

        // 判断文本是否被污染：清洗后与原始值明显不同即认为脏
        var corrupted =
            IsCorrupted(uninstallRaw, uninstall) ||
            IsCorrupted(publisherRaw, RegistryTextSanitizer.Clean(publisherRaw)) ||
            IsCorrupted(locationRaw, RegistryTextSanitizer.Clean(locationRaw));

        var size = sub.GetValue("EstimatedSize") is int kb ? kb : 0;

        return new InstalledApp
        {
            Id = $"{hive}-{view}-{subKeyName}",
            DisplayName = displayName,
            DisplayVersion = RegistryTextSanitizer.Clean(versionRaw),
            Publisher = RegistryTextSanitizer.Clean(publisherRaw),
            InstallLocation = RegistryTextSanitizer.Clean(locationRaw),
            DisplayIcon = RegistryTextSanitizer.Clean(sub.GetValue("DisplayIcon") as string),
            RegistryPath = $@"{HiveName(hive)}\{UninstallPath}\{subKeyName}",
            Scope = scope,
            Is32Bit = is32Bit,
            UninstallCommand = chosenCommand,
            QuietUninstallCommand = quiet,
            IsMsi = sub.GetValue("WindowsInstaller") is int wi && wi == 1,
            EstimatedSizeKb = size,
            HasCorruptedText = corrupted,
        };
    }

    /// <summary>
    /// "被隐藏但有真实卸载器"的抢救判定（纯逻辑，不读注册表）。
    ///
    /// 条件：清洗后仍有 DisplayName；优先 UninstallString，为空则退到 QuietUninstallString；
    /// 解析出的 exe 必须真实存在于磁盘，命中时通过 <paramref name="chosenCommand"/> 返回选中的命令。
    ///
    /// <b>注意</b>：是否位于 Windows 系统目录由调用方 <see cref="ReadEntry"/> 另行判定——
    /// 这样本方法可以在单测里用系统自带的 notepad.exe 这类真实文件验证 File.Exists 分支。
    /// </summary>
    internal static bool TrySalvage(string? displayName, string? uninstall, string? quiet, out string chosenCommand)
    {
        chosenCommand = string.Empty;

        if (RegistryTextSanitizer.Clean(displayName) is null)
        {
            return false;
        }

        var command = RegistryTextSanitizer.Clean(uninstall)
                      ?? RegistryTextSanitizer.Clean(quiet);
        if (command is null)
        {
            return false;
        }

        var exe = RegistryTextSanitizer.TryExtractExecutable(command);
        if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe))
        {
            return false;
        }

        chosenCommand = command;
        return true;
    }

    /// <summary>路径是否位于 Windows 系统目录（含子目录），带目录边界。</summary>
    private static bool IsInsideWindowsDirectory(string exePath)
    {
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (string.IsNullOrWhiteSpace(windows))
        {
            return false;
        }

        // 统一分隔符后再比较，避免注册表里偶见的 '/' 绕过边界检查。
        var normalized = exePath.Replace('/', Path.DirectorySeparatorChar);
        var root = windows.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                          .Replace('/', Path.DirectorySeparatorChar);

        return normalized.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsCorrupted(string? raw, string? cleaned)
    {
        if (string.IsNullOrEmpty(raw))
        {
            return false;
        }

        // 原始值与清洗结果长度差异明显 -> 有垃圾被截掉
        return cleaned is null || cleaned.Length < raw.Length * 0.8;
    }

    private static string HiveName(RegistryHive hive) => hive switch
    {
        RegistryHive.CurrentUser => "HKCU",
        RegistryHive.LocalMachine => "HKLM",
        _ => hive.ToString(),
    };
}