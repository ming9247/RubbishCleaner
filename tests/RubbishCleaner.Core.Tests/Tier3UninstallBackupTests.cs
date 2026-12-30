using System.Diagnostics;
using Microsoft.Win32;
using RubbishCleaner.Core.BackupHistory;
using RubbishCleaner.Core.Uninstall;
using Xunit;

namespace RubbishCleaner.Core.Tests;

/// <summary>
/// 第三梯队 Core 侧回归：P2-3 导入超时杀进程与真实详情透出。
/// 测试只启动 <c>cmd.exe</c> / <c>ping.exe</c> 等无害休眠或回显子进程，绝不调用 reg.exe。
/// </summary>
public class Tier3UninstallBackupTests
{
    [Fact]
    public async Task RunProcessWithTimeoutAsync_SleeperTree_TimesOutAndKillsProcessTree()
    {
        var psi = new ProcessStartInfo("cmd.exe", "/c ping -n 60 127.0.0.1 >nul");
        var started = Stopwatch.StartNew();

        var result = await BackupHistoryStore.RunProcessWithTimeoutAsync(psi, timeoutMs: 1500);

        started.Stop();
        Assert.True(result.TimedOut, "休眠超过 1.5 秒的子进程必须被判定超时");
        Assert.NotEqual(0, result.ExitCode);
        Assert.True(started.Elapsed < TimeSpan.FromSeconds(15), $"强杀超时子进程耗时异常：{started.Elapsed}");
    }

    [Fact]
    public async Task RunProcessWithTimeoutAsync_NonZeroExit_CapturesStderrDetail()
    {
        var psi = new ProcessStartInfo("cmd.exe", "/c \"echo stderr-detail-xyz 1>&2 & exit 7\"");

        var result = await BackupHistoryStore.RunProcessWithTimeoutAsync(psi, timeoutMs: 15_000);

        Assert.False(result.TimedOut);
        Assert.Equal(7, result.ExitCode);
        Assert.NotNull(result.Detail);
        Assert.Contains("stderr-detail-xyz", result.Detail);
    }

    [Fact]
    public async Task RunProcessWithTimeoutAsync_NonZeroExitWithoutStderr_FallsBackToStdoutDetail()
    {
        var psi = new ProcessStartInfo("cmd.exe", "/c \"echo stdout-only-abc & exit 5\"");

        var result = await BackupHistoryStore.RunProcessWithTimeoutAsync(psi, timeoutMs: 15_000);

        Assert.False(result.TimedOut);
        Assert.Equal(5, result.ExitCode);
        Assert.NotNull(result.Detail);
        Assert.Contains("stdout-only-abc", result.Detail);
    }

    [Fact]
    public async Task RunProcessWithTimeoutAsync_MissingExecutable_ReturnsFailureDetailWithoutThrowing()
    {
        var psi = new ProcessStartInfo("nonexistent-rc-test-binary-9f3c7.exe");

        var result = await BackupHistoryStore.RunProcessWithTimeoutAsync(psi, timeoutMs: 5000);

        Assert.False(result.TimedOut);
        Assert.Equal(-3, result.ExitCode);
        Assert.False(string.IsNullOrWhiteSpace(result.Detail));
    }

    private static BackupHistoryStore BuildStoreWithRunner(
        Func<string, BackupHistoryStore.RegImportRunResult> runner)
        => new(
            directory: Path.GetTempPath(),
            fileExists: _ => true,
            importRunner: null,
            keyPathMapper: _ => (RegistryView.Registry64, @"Software\TestOrphan"),
            preRollbackKeyExists: (_, _, _) => false,
            postImportKeyExists: (_, _, _) => false,
            richImportRunner: runner);

    private static BackupHistoryEntry Entry() => new()
    {
        FilePath = @"C:\Fake\orphan-Test.reg",
        FileName = "orphan-Test.reg",
        KeyPath = @"HKEY_LOCAL_MACHINE\SOFTWARE\TestOrphan",
        BackedUpAt = DateTimeOffset.Now,
        FileSizeBytes = 128,
    };

    [Fact]
    public async Task Rollback_NonZeroWithDetail_ReportsExitCodeAndRealDetail()
    {
        var store = BuildStoreWithRunner(_ => new BackupHistoryStore.RegImportRunResult(5, false, "拒绝访问：键值正被占用"));

        var result = await store.RollbackAsync(Entry());

        Assert.False(result.Success);
        Assert.Contains("reg import 失败（退出码 5）", result.Message);
        Assert.Contains("拒绝访问：键值正被占用", result.Message);
    }

    [Fact]
    public async Task Rollback_Timeout_ReportsKilledProcessAndPartialImportWarning()
    {
        var store = BuildStoreWithRunner(_ => new BackupHistoryStore.RegImportRunResult(-2, true, null));

        var result = await store.RollbackAsync(Entry());

        Assert.False(result.Success);
        Assert.Contains("超时", result.Message);
        Assert.Contains("已终止导入进程", result.Message);
        Assert.Contains("部分导入状态", result.Message);
    }

    [Fact]
    public async Task Rollback_StartFailure_ReportsCannotLaunchAndDetail()
    {
        var store = BuildStoreWithRunner(_ => new BackupHistoryStore.RegImportRunResult(-3, false, "系统找不到指定的文件"));

        var result = await store.RollbackAsync(Entry());

        Assert.False(result.Success);
        Assert.Contains("无法启动 reg import", result.Message);
        Assert.Contains("系统找不到指定的文件", result.Message);
    }

    [Fact]
    public void UninstallErrorFormatter_MapsKnownWin32CodesToChinese_WithoutRawEnglishMessage()
    {
        var cases = new (int Code, string ExpectedPart)[]
        {
            (1223, "UAC"),
            (2, "找不到指定的文件"),
            (3, "找不到指定的路径"),
            (5, "拒绝访问"),
            (740, "管理员权限"),
        };

        foreach (var (code, expectedPart) in cases)
        {
            var ex = new System.ComponentModel.Win32Exception(code);
            var text = UninstallErrorFormatter.FormatException(ex, "启动卸载程序失败");
            Assert.StartsWith("启动卸载程序失败", text);
            Assert.Contains(expectedPart, text);
        }

        var unknown = new System.ComponentModel.Win32Exception(9999);
        var unknownText = UninstallErrorFormatter.FormatException(unknown, "执行卸载失败");
        Assert.Contains("系统错误码 9999", unknownText);
        Assert.DoesNotContain(unknown.Message, unknownText);

        var generic = new InvalidOperationException("English internal error detail");
        var genericText = UninstallErrorFormatter.FormatException(generic, "执行卸载失败");
        Assert.Equal("执行卸载失败", genericText);
        Assert.DoesNotContain("English internal error detail", genericText);
    }
}
