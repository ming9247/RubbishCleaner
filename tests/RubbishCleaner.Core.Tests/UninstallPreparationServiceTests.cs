using RubbishCleaner.Common.Win32;
using RubbishCleaner.Core.Models;
using RubbishCleaner.Core.Uninstall;

namespace RubbishCleaner.Core.Tests;

/// <summary>
/// 卸载前准备服务测试。
///
/// 进程枚举、结束进程、禁用任务三个动作全部注入假实现——测试绝不结束真实进程，
/// 也绝不调用真实 schtasks.exe。
/// </summary>
public class UninstallPreparationServiceTests
{
    private const string AppDir = @"C:\App";
    private const string DefaultUninstallCommand = @"""C:\App\uninst.exe"" /S";
    private const string TaskNamespace = "http://schemas.microsoft.com/windows/2004/02/mit/task";

    private static InstalledApp MakeApp(
        string? uninstallCommand = DefaultUninstallCommand,
        string? installLocation = null)
        => new()
        {
            Id = "test-app",
            DisplayName = "测试软件",
            InstallLocation = installLocation,
            UninstallCommand = uninstallCommand,
            RegistryPath = @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Test",
        };

    private static UninstallPreparationService MakeService(
        IReadOnlyList<ProcessInfo>? processes = null,
        Func<int, bool>? kill = null,
        Func<string, bool>? disable = null,
        string? tasksRoot = null)
        => new()
        {
            EnumerateProcesses = () => processes ?? [],
            KillProcessTree = kill ?? (_ => true),
            DisableTask = disable ?? (_ => true),
            // 默认指向一个不存在的目录，避免测试碰到 %SystemRoot%\System32\Tasks。
            TasksRoot = tasksRoot ?? Path.Combine(
                Path.GetTempPath(), "rc-no-tasks-" + Guid.NewGuid().ToString("N")),
        };

    private static string WriteTask(
        string root,
        string relativeName,
        string command,
        bool withNamespace = false)
    {
        var full = Path.Combine(root, relativeName);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);

        var ns = withNamespace ? $" xmlns=\"{TaskNamespace}\"" : string.Empty;
        var escaped = System.Security.SecurityElement.Escape(command);
        var xml = $"""
                   <?xml version="1.0" encoding="utf-8"?>
                   <Task{ns}>
                     <Actions Context="Author">
                       <Exec>
                         <Command>{escaped}</Command>
                         <Arguments>/watch</Arguments>
                       </Exec>
                     </Actions>
                   </Task>
                   """;
        File.WriteAllText(full, xml);
        return full;
    }

    [Fact]
    public void UnrelatedProcessAndTask_AreIgnored()
    {
        var killed = new List<int>();
        var disabled = new List<string>();
        using var temp = new TempDir();
        WriteTask(temp.Path, "Other.xml", @"D:\Other\guard.exe");

        var service = MakeService(
            processes: [new ProcessInfo(1001, "other", @"D:\Other\guard.exe")],
            kill: id => { killed.Add(id); return true; },
            disable: name => { disabled.Add(name); return true; },
            tasksRoot: temp.Path);

        var result = service.Prepare(MakeApp());

        Assert.False(result.Any);
        Assert.Empty(result.TerminatedProcesses);
        Assert.Empty(result.DisabledTasks);
        Assert.Empty(killed);
        Assert.Empty(disabled);
    }

    [Fact]
    public void ProcessMatching_RespectsDirectoryBoundary()
    {
        var killed = new List<int>();
        var processes = new[]
        {
            new ProcessInfo(2001, "guard", AppDir + @"\guard.exe"),
            new ProcessInfo(2002, "neighbour", @"C:\App2\guard.exe"),   // 不能命中
            new ProcessInfo(2003, "nested", AppDir + @"\sub\helper.exe"),
        };
        var service = MakeService(
            processes: processes,
            kill: id => { killed.Add(id); return true; });

        var result = service.Prepare(MakeApp());

        Assert.Equal(new[] { "guard", "nested" }, result.TerminatedProcesses);
        Assert.Equal(new[] { 2001, 2003 }, killed);
    }

    [Fact]
    public void CurrentProcess_IsNeverKilled()
    {
        var killed = new List<int>();
        var currentId = Environment.ProcessId;
        var processes = new[]
        {
            new ProcessInfo(currentId, "self", AppDir + @"\self.exe"),
            new ProcessInfo(3002, "guard", AppDir + @"\guard.exe"),
        };
        var service = MakeService(
            processes: processes,
            kill: id => { killed.Add(id); return true; });

        var result = service.Prepare(MakeApp());

        Assert.DoesNotContain(currentId, killed);
        Assert.Equal(new[] { "guard" }, result.TerminatedProcesses);
    }

    [Fact]
    public void KillProcessTreeThrowing_IsRecordedAndDoesNotStopOthers()
    {
        var processes = new[]
        {
            new ProcessInfo(4001, "bad", AppDir + @"\bad.exe"),
            new ProcessInfo(4002, "good", AppDir + @"\good.exe"),
        };
        var service = MakeService(
            processes: processes,
            kill: id => id == 4001
                ? throw new InvalidOperationException("access denied")
                : true);

        var result = service.Prepare(MakeApp());

        Assert.Equal(new[] { "good" }, result.TerminatedProcesses);
        Assert.Contains(result.Issues, issue => issue.Contains("bad", StringComparison.Ordinal)
                                                && issue.Contains("失败", StringComparison.Ordinal));
    }

    [Fact]
    public void ScheduledTasksUnderAppDir_AreDisabledWithoutXmlSuffix()
    {
        using var temp = new TempDir();
        WriteTask(temp.Path, "Guard.xml", AppDir + @"\guard.exe");
        WriteTask(temp.Path, "Other.xml", @"D:\Other\guard.exe");
        WriteTask(temp.Path, "Legacy.job", AppDir + @"\legacy.exe");   // 非 xml 必须跳过
        WriteTask(temp.Path, @"360\Helper.xml", AppDir + @"\helper.exe", withNamespace: true);

        var disabled = new List<string>();
        var service = MakeService(
            processes: [],
            disable: name => { disabled.Add(name); return true; },
            tasksRoot: temp.Path);

        var result = service.Prepare(MakeApp());

        Assert.Equal(
            new[] { @"\360\Helper", @"\Guard" },
            result.DisabledTasks.OrderBy(n => n, StringComparer.Ordinal).ToArray());
        Assert.All(disabled, name => Assert.False(
            name.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)));
        Assert.DoesNotContain(@"\Other", disabled);
        Assert.DoesNotContain(@"\Legacy", disabled);
    }

    [Fact]
    public void DisableTaskFailure_IsRecordedInIssues()
    {
        using var temp = new TempDir();
        WriteTask(temp.Path, "Guard.xml", AppDir + @"\guard.exe");

        var service = MakeService(processes: [], disable: _ => false, tasksRoot: temp.Path);

        var result = service.Prepare(MakeApp());

        Assert.Empty(result.DisabledTasks);
        Assert.Contains(result.Issues, issue => issue.Contains("禁用计划任务", StringComparison.Ordinal)
                                                && issue.Contains("失败", StringComparison.Ordinal));
    }

    [Fact]
    public void MissingTasksRoot_DoesNotThrow()
    {
        var missing = Path.Combine(Path.GetTempPath(), "rc-missing-" + Guid.NewGuid().ToString("N"));
        Assert.False(Directory.Exists(missing));

        var service = MakeService(processes: [], tasksRoot: missing);

        var result = service.Prepare(MakeApp());

        Assert.False(result.Any);
        Assert.Empty(result.Issues);
    }

    [Fact]
    public void NoUsableInstallDirectory_ReturnsEmptyResultWithIssue()
    {
        var enumerated = false;
        var service = new UninstallPreparationService
        {
            EnumerateProcesses = () =>
            {
                enumerated = true;
                throw new InvalidOperationException("no install dir: processes must not be enumerated");
            },
            KillProcessTree = _ => throw new InvalidOperationException("must not be called"),
            DisableTask = _ => throw new InvalidOperationException("must not be called"),
            TasksRoot = Path.Combine(Path.GetTempPath(), "rc-no-dir-" + Guid.NewGuid().ToString("N")),
        };

        var result = service.Prepare(MakeApp(uninstallCommand: null, installLocation: null));

        Assert.False(result.Any);
        Assert.False(enumerated);
        Assert.Contains(result.Issues, issue => issue.Contains("无法确定安装目录", StringComparison.Ordinal));
        Assert.Equal("无需结束进程或禁用任务", result.SummaryText);
    }

    [Fact]
    public void NonExistentInstallLocation_IsNotUsedAsCandidate()
    {
        var fakeDir = Path.Combine(Path.GetTempPath(), "rc-not-here-" + Guid.NewGuid().ToString("N"));
        Assert.False(Directory.Exists(fakeDir));

        var service = MakeService(
            processes: [new ProcessInfo(5001, "ghost", Path.Combine(fakeDir, "ghost.exe"))]);

        var result = service.Prepare(MakeApp(uninstallCommand: null, installLocation: fakeDir));

        Assert.False(result.Any);
        Assert.Contains(result.Issues, issue => issue.Contains("无法确定安装目录", StringComparison.Ordinal));
    }

    [Fact]
    public void ParentOfUninstallerDirectory_IsAlsoConsidered()
    {
        var killed = new List<int>();
        var service = MakeService(
            processes: [new ProcessInfo(6001, "main", @"C:\Program Files\360\main.exe")],
            kill: id => { killed.Add(id); return true; });

        // 卸载器在子目录里，主程序在上一层。
        var app = MakeApp(uninstallCommand: @"""C:\Program Files\360\sub\uninst.exe"" /S");

        var result = service.Prepare(app);

        Assert.Equal(new[] { "main" }, result.TerminatedProcesses);
        Assert.Equal(new[] { 6001 }, killed);
    }

    [Fact]
    public void SummaryText_ContainsCountsAndKeywords()
    {
        var result = new UninstallPreparationResult(
            new[] { "a", "b" },
            new[] { @"\Guard" },
            []);

        Assert.True(result.Any);
        Assert.Contains("已结束 2 个相关进程", result.SummaryText, StringComparison.Ordinal);
        Assert.Contains("已禁用 1 个计划任务", result.SummaryText, StringComparison.Ordinal);
        Assert.Contains("；", result.SummaryText, StringComparison.Ordinal);

        var onlyProcesses = new UninstallPreparationResult(new[] { "a" }, [], []);
        Assert.DoesNotContain("已禁用", onlyProcesses.SummaryText, StringComparison.Ordinal);
    }

    private sealed class TempDir : IDisposable
    {
        public TempDir()
        {
            Path = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(), "rc-tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public void Dispose()
        {
            try
            {
                Directory.Delete(Path, recursive: true);
            }
            catch
            {
                // 测试清理失败不影响断言。
            }
        }
    }
}
