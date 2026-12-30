using System.Diagnostics;
using System.Xml.Linq;
using RubbishCleaner.Common.Win32;
using RubbishCleaner.Core.Detection;
using RubbishCleaner.Core.Models;

namespace RubbishCleaner.Core.Uninstall;

/// <summary>卸载前准备的结果：结束的进程、禁用的任务与遇到的问题。</summary>
/// <param name="TerminatedProcesses">成功结束的进程名（去重）。</param>
/// <param name="DisabledTasks">成功禁用的计划任务名（不含 .xml 后缀）。</param>
/// <param name="Issues">失败或跳过的说明。</param>
public sealed record UninstallPreparationResult(
    IReadOnlyList<string> TerminatedProcesses,
    IReadOnlyList<string> DisabledTasks,
    IReadOnlyList<string> Issues)
{
    /// <summary>是否真的做了事情（UI 据此决定是否显示汇总文案）。</summary>
    public bool Any => TerminatedProcesses.Count > 0 || DisabledTasks.Count > 0;

    /// <summary>给 UI 用的一句话汇总。</summary>
    public string SummaryText
    {
        get
        {
            var parts = new List<string>(2);
            if (TerminatedProcesses.Count > 0)
            {
                parts.Add($"已结束 {TerminatedProcesses.Count} 个相关进程");
            }

            if (DisabledTasks.Count > 0)
            {
                parts.Add($"已禁用 {DisabledTasks.Count} 个计划任务");
            }

            return parts.Count == 0 ? "无需结束进程或禁用任务" : string.Join("；", parts);
        }
    }
}

/// <summary>
/// 卸载前准备：结束安装目录下的相关进程，禁用指向该目录的计划任务。
///
/// <para><b>为什么需要</b>：360 安全卫士/360 壁纸这类产品有守护进程、自保护与计划任务，
/// 不先处理就调用自带卸载器往往启动即失败，或者卸完留下孤儿项。</para>
///
/// <para><b>设计约束</b>：三个外部动作（枚举进程、结束进程树、禁用任务）全部可注入，
/// 便于测试里绝不碰真实进程/schtasks；任何一步失败都记入 <see cref="UninstallPreparationResult.Issues"/>
/// 并继续，<see cref="Prepare"/> 绝不向调用方抛异常——准备失败不应该阻塞卸载本身。</para>
/// </summary>
public sealed class UninstallPreparationService
{
    /// <summary>计划任务定义目录；测试可指向临时目录。</summary>
    public string TasksRoot { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "Tasks");

    /// <summary>可注入的进程枚举；默认是 <see cref="ProcessHelper.Enumerate"/>。</summary>
    public Func<IReadOnlyList<ProcessInfo>> EnumerateProcesses { get; set; } = ProcessHelper.Enumerate;

    /// <summary>可注入的结束进程树动作；默认是 <see cref="ProcessHelper.TryKillTree"/>。</summary>
    public Func<int, bool> KillProcessTree { get; set; } = ProcessHelper.TryKillTree;

    /// <summary>
    /// 可注入的禁用计划任务动作；默认调用 schtasks /Change /TN "&lt;name&gt;" /DISABLE。
    /// 参数是形如 \Foo\Bar 的完整任务名（无 .xml 后缀），返回是否成功。
    /// </summary>
    public Func<string, bool> DisableTask { get; set; } = DisableViaSchtasks;

    /// <summary>执行卸载前准备；无论发生什么都不向调用方抛异常。</summary>
    public UninstallPreparationResult Prepare(InstalledApp app, IProgress<string>? progress = null)
    {
        var terminated = new List<string>();
        var disabled = new List<string>();
        var issues = new List<string>();

        try
        {
            if (app is null)
            {
                issues.Add("未提供软件信息，跳过进程/任务处理");
                return new UninstallPreparationResult(terminated, disabled, issues);
            }

            var directories = BuildCandidateDirectories(app);
            if (directories.Count == 0)
            {
                issues.Add("无法确定安装目录，跳过进程/任务处理");
                return new UninstallPreparationResult(terminated, disabled, issues);
            }

            TerminateMatchingProcesses(directories, terminated, issues, progress);
            DisableMatchingTasks(directories, disabled, issues, progress);
        }
        catch (Exception ex)
        {
            // 最后一道防线：准备逻辑自身的意外错误也不能影响卸载主流程。
            issues.Add(UninstallErrorFormatter.FormatException(ex, "卸载前准备过程中断"));
        }

        return new UninstallPreparationResult(terminated, disabled, issues);
    }

    /// <summary>
    /// 确定候选安装目录（去重、忽略大小写）：
    /// 已存在且为绝对路径的 InstallLocation、卸载器所在目录、以及它的上一级
    /// （360 常把卸载器放子目录，主程序在上一层）。根目录会被剔除，避免误伤整块磁盘的进程。
    /// </summary>
    private static List<string> BuildCandidateDirectories(InstalledApp app)
    {
        var result = new List<string>();

        void Add(string? candidate)
        {
            if (string.IsNullOrWhiteSpace(candidate) || IsRoot(candidate))
            {
                return;
            }

            var dir = TrimSeparators(candidate);
            if (dir.Length == 0)
            {
                return;
            }

            if (result.Any(existing => string.Equals(existing, dir, StringComparison.OrdinalIgnoreCase)))
            {
                return;
            }

            result.Add(dir);
        }

        var installLocation = app.InstallLocation;
        if (!string.IsNullOrWhiteSpace(installLocation) && Path.IsPathRooted(installLocation))
        {
            try
            {
                // 只接受磁盘上真实存在的安装目录，避免被篡改的注册表值扩大匹配范围。
                if (Directory.Exists(installLocation))
                {
                    Add(installLocation);
                }
            }
            catch
            {
                // 路径非法或不可访问时忽略。
            }
        }

        try
        {
            var exe = RegistryTextSanitizer.TryExtractExecutable(app.UninstallCommand);
            if (string.IsNullOrWhiteSpace(exe) || !Path.IsPathRooted(exe))
            {
                return result;
            }

            var exeDir = Path.GetDirectoryName(exe);
            Add(exeDir);

            if (!string.IsNullOrWhiteSpace(exeDir))
            {
                var parent = Path.GetDirectoryName(TrimSeparators(exeDir));
                if (!string.IsNullOrWhiteSpace(parent))
                {
                    Add(parent);
                }
            }
        }
        catch
        {
            // 畸形命令不影响其它候选目录。
        }

        return result;
    }

    private void TerminateMatchingProcesses(
        IReadOnlyList<string> directories,
        List<string> terminated,
        List<string> issues,
        IProgress<string>? progress)
    {
        IReadOnlyList<ProcessInfo> processes;
        try
        {
            processes = EnumerateProcesses?.Invoke() ?? [];
        }
        catch (Exception ex)
        {
            issues.Add(UninstallErrorFormatter.FormatException(ex, "枚举进程失败"));
            return;
        }

        foreach (var process in processes)
        {
            if (process is null || process.Id == Environment.ProcessId)
            {
                continue;
            }

            if (string.IsNullOrWhiteSpace(process.ExecutablePath)
                || !IsUnderAnyDirectory(process.ExecutablePath, directories))
            {
                continue;
            }

            var name = string.IsNullOrWhiteSpace(process.Name) ? $"PID {process.Id}" : process.Name;
            var killed = false;
            try
            {
                killed = KillProcessTree?.Invoke(process.Id) == true;
            }
            catch
            {
                // 单个进程失败不能影响其它进程的处理。
            }

            if (killed)
            {
                if (!terminated.Any(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase)))
                {
                    terminated.Add(name);
                }

                progress?.Report($"已结束进程 {name}");
            }
            else
            {
                issues.Add($"结束进程 {name} 失败");
            }
        }
    }

    private void DisableMatchingTasks(
        IReadOnlyList<string> directories,
        List<string> disabled,
        List<string> issues,
        IProgress<string>? progress)
    {
        var tasksRoot = TasksRoot;
        if (string.IsNullOrWhiteSpace(tasksRoot))
        {
            return;
        }

        try
        {
            if (!Directory.Exists(tasksRoot))
            {
                return;
            }

            foreach (var file in Directory.EnumerateFiles(tasksRoot, "*", SearchOption.AllDirectories))
            {
                // 跳过 .job 等非 XML 定义。
                if (!string.Equals(Path.GetExtension(file), ".xml", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                try
                {
                    var taskName = TryBuildTaskName(file, tasksRoot, directories);
                    if (taskName is null)
                    {
                        continue;
                    }

                    var disabledOk = false;
                    try
                    {
                        disabledOk = DisableTask?.Invoke(taskName) == true;
                    }
                    catch
                    {
                        // 单个任务失败不能影响其它任务。
                    }

                    if (disabledOk)
                    {
                        if (!disabled.Any(n => string.Equals(n, taskName, StringComparison.OrdinalIgnoreCase)))
                        {
                            disabled.Add(taskName);
                        }

                        progress?.Report($"已禁用计划任务 {taskName}");
                    }
                    else
                    {
                        issues.Add($"禁用计划任务 {taskName} 失败");
                    }
                }
                catch
                {
                    // 单个任务文件损坏/被占用，跳过。
                }
            }
        }
        catch
        {
            // 任务目录不可读时保守跳过，不影响进程处理结果。
        }
    }

    /// <summary>解析单个任务 XML；与安装目录无关或无法解析时返回 null。</summary>
    private static string? TryBuildTaskName(
        string filePath,
        string tasksRoot,
        IReadOnlyList<string> directories)
    {
        var doc = XDocument.Load(filePath);
        var root = doc.Root;
        if (root is null)
        {
            return null;
        }

        // 兼容带/不带命名空间两种情况，与 ScheduledTaskSource 的解析方式保持一致。
        var command = root.Descendants()
            .Where(e => e.Name.LocalName == "Exec")
            .Select(e => e.Elements().FirstOrDefault(c => c.Name.LocalName == "Command")?.Value)
            .FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));

        if (string.IsNullOrWhiteSpace(command))
        {
            return null;
        }

        var exe = CommandLineResolver.Resolve(command).ExecutablePath;
        if (string.IsNullOrWhiteSpace(exe) || !IsUnderAnyDirectory(exe, directories))
        {
            return null;
        }

        var relative = Path.GetRelativePath(tasksRoot, filePath);

        // 任务计划程序里的任务名不含 .xml；schtasks /TN 也要求不带后缀。
        var withoutExtension = relative.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)
            ? relative[..^4]
            : relative;

        return @"\" + withoutExtension
            .Replace(Path.DirectorySeparatorChar, '\\')
            .Replace(Path.AltDirectorySeparatorChar, '\\');
    }

    /// <summary>默认禁用动作：只禁用不删除，随时可还原。</summary>
    private static bool DisableViaSchtasks(string taskName)
    {
        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = "schtasks.exe",
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            startInfo.ArgumentList.Add("/Change");
            startInfo.ArgumentList.Add("/TN");
            startInfo.ArgumentList.Add(taskName);
            startInfo.ArgumentList.Add("/DISABLE");

            using var process = Process.Start(startInfo);
            return process is not null
                && process.WaitForExit(10_000)
                && process.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    private static bool IsUnderAnyDirectory(string path, IReadOnlyList<string> directories)
        => directories.Any(dir => IsUnderDirectory(path, dir));

    /// <summary>带目录边界的前缀匹配：C:\App 不会命中 C:\App2。</summary>
    private static bool IsUnderDirectory(string path, string directory)
    {
        if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(directory))
        {
            return false;
        }

        var dir = TrimSeparators(directory);
        if (dir.Length == 0 || path.Length <= dir.Length)
        {
            return false;
        }

        return path.StartsWith(dir, StringComparison.OrdinalIgnoreCase)
            && path[dir.Length] is '\\' or '/';
    }

    private static string TrimSeparators(string path)
        => path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

    private static bool IsRoot(string path)
    {
        var root = Path.GetPathRoot(path);
        return !string.IsNullOrEmpty(root)
            && string.Equals(TrimSeparators(path), TrimSeparators(root), StringComparison.OrdinalIgnoreCase);
    }
}
