using System.Diagnostics;
using RubbishCleaner.Core.DiskCleanup;
using RubbishCleaner.Core.DiskCleanup.Rules;

namespace RubbishCleaner.Core.Tests.DiskCleanup;

public class TempAndFileTreeTests : IDisposable
{
    private readonly string _root;

    public TempAndFileTreeTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "rc-dc-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); }
        catch { }
    }

    private (UserProfileContext Profile, DiskCleanupScanContext Context) CreateContext(DateTime nowUtc, bool elevated = true)
    {
        var userRoot = Path.Combine(_root, "Users", "tester");
        var profile = new UserProfileContext("tester", userRoot);
        var policy = new DiskCleanupSafetyPolicy(
            profiles: [profile],
            windowsDirectory: Path.Combine(_root, "Windows"),
            programDataDirectory: Path.Combine(_root, "ProgramData"));
        var context = new DiskCleanupScanContext
        {
            NowUtc = nowUtc,
            IsElevated = elevated,
            Profiles = [profile],
            Processes = new RunningProcessSnapshot([]),
            SafetyPolicy = policy,
            ProcessRunner = new ProcessRunner(),
            WindowsDirectory = Path.Combine(_root, "Windows"),
            ProgramDataDirectory = Path.Combine(_root, "ProgramData"),
        };
        return (profile, context);
    }

    private static void WriteAgedFile(string path, DateTime writeUtc, string content = "payload-data")
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        File.SetLastWriteTimeUtc(path, writeUtc);
    }

    [Fact]
    public async Task ParentDirOlderThanCutoff_WithRecentChildFile_KeepsChildAndDirectory()
    {
        var now = new DateTime(2027, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        var (profile, context) = CreateContext(now);
        var temp = Path.Combine(profile.LocalAppData, "Temp");
        var dir = Path.Combine(temp, "qoder-cli-cn-test");
        var recentFile = Path.Combine(dir, "session.lock");
        WriteAgedFile(recentFile, now.AddMinutes(-30));
        WriteAgedFile(Path.Combine(temp, "stale-root-junk.bin"), now.AddDays(-3));
        Directory.SetLastWriteTimeUtc(dir, now.AddDays(-7));
        Directory.SetLastWriteTimeUtc(temp, now.AddDays(-7));

        var provider = new TempRuleProvider();
        var items = await provider.ScanAsync(context);
        Assert.Single(items);

        var policy = context.SafetyPolicy;
        var cutoff = now - TimeSpan.FromHours(24);
        var summary = FileTreeOperations.DeleteDirectoryContents(temp, cutoff, policy);

        Assert.Equal(1, summary.DeletedCount); // 只有旧垃圾 stale-root-junk.bin 被删
        Assert.True(File.Exists(recentFile), "目录虽旧但文件新，绝不能删文件");
        Assert.True(Directory.Exists(dir), "非空目录绝不能被剪掉");
        Assert.True(Directory.Exists(temp), "Temp 根目录绝不能被删");
    }

    [Fact]
    public void OldFiles_AreDeleted_AndOnlyEmptySubdirsArePruned()
    {
        var now = new DateTime(2027, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        var (_, context) = CreateContext(now);
        var temp = Path.Combine(context.Profiles[0].LocalAppData, "Temp");
        var dirA = Path.Combine(temp, "A");
        var dirB = Path.Combine(temp, "B");
        WriteAgedFile(Path.Combine(dirA, "old1.txt"), now.AddDays(-2));
        WriteAgedFile(Path.Combine(dirA, "sub", "old2.txt"), now.AddDays(-2));
        WriteAgedFile(Path.Combine(dirB, "old.txt"), now.AddDays(-2));
        var fresh = Path.Combine(dirB, "fresh.txt");
        WriteAgedFile(fresh, now.AddHours(-1));

        var summary = FileTreeOperations.DeleteDirectoryContents(temp, now.AddHours(-24), context.SafetyPolicy);

        Assert.Equal(3, summary.DeletedCount);
        Assert.True(summary.BytesDeleted > 0);
        Assert.False(Directory.Exists(dirA), "全空的子目录 A（含子子目录）应被剪枝");
        Assert.True(Directory.Exists(dirB), "仍有新文件的目录 B 必须保留");
        Assert.True(File.Exists(fresh));
        Assert.True(Directory.Exists(temp), "根目录永不删除");
    }

    [Fact]
    public void LockedFile_IsSkippedAndReported()
    {
        var now = new DateTime(2027, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        var (_, context) = CreateContext(now);
        var temp = Path.Combine(context.Profiles[0].LocalAppData, "Temp");
        var lockedPath = Path.Combine(temp, "locked.bin");
        WriteAgedFile(lockedPath, now.AddDays(-2));
        WriteAgedFile(Path.Combine(temp, "free.bin"), now.AddDays(-2));

        using var fs = new FileStream(lockedPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var summary = FileTreeOperations.DeleteDirectoryContents(temp, now.AddHours(-24), context.SafetyPolicy);

        Assert.Equal(1, summary.DeletedCount);
        Assert.True(summary.SkippedCount >= 1);
        Assert.True(File.Exists(lockedPath));
    }

    [Fact]
    public void ReparsePointDirectory_IsNeverEnteredOrDeleted()
    {
        var now = new DateTime(2027, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        var (_, context) = CreateContext(now);
        var temp = Path.Combine(context.Profiles[0].LocalAppData, "Temp");
        Directory.CreateDirectory(temp);

        var external = Path.Combine(_root, "external-sentinel");
        var sentinelFile = Path.Combine(external, "keep-me.txt");
        WriteAgedFile(sentinelFile, now.AddDays(-10));

        var link = Path.Combine(temp, "linked-junction");
        if (!TryCreateJunction(link, external))
        {
            return; // 环境完全禁止创建链接时跳过，不伪造通过
        }

        var stats = FileTreeOperations.MeasureEligible(temp, TimeSpan.FromHours(24), now);
        Assert.Equal(0, stats.FileCount);

        var summary = FileTreeOperations.DeleteDirectoryContents(temp, now.AddHours(-24), context.SafetyPolicy);
        Assert.Equal(0, summary.DeletedCount);
        Assert.True(File.Exists(sentinelFile), "重解析点外部目标文件绝不能被删");
        Assert.True(Directory.Exists(link) || File.Exists(link), "重解析点本身也不应被误删内容");
    }

    [Fact]
    public async Task RunningProcessDirectory_IsExcludedFromTempScan()
    {
        var now = new DateTime(2027, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        var profile = new UserProfileContext("tester", Path.Combine(_root, "Users", "tester"));
        var temp = Path.Combine(profile.LocalAppData, "Temp");
        var activeDir = Path.Combine(temp, "active-tool");
        var activeExe = Path.Combine(activeDir, "tool.exe");
        WriteAgedFile(activeExe, now.AddDays(-5));
        var sandboxWin = Path.Combine(_root, "Windows");
        var policy = new DiskCleanupSafetyPolicy([temp], [profile], windowsDirectory: sandboxWin);
        var context = new DiskCleanupScanContext
        {
            NowUtc = now,
            IsElevated = true,
            Profiles = [profile],
            Processes = new RunningProcessSnapshot([new RubbishCleaner.Common.Win32.ProcessInfo(123, "tool", activeExe)]),
            SafetyPolicy = policy,
            ProcessRunner = new ProcessRunner(),
            WindowsDirectory = sandboxWin,
            ProgramDataDirectory = Path.Combine(_root, "ProgramData"),
        };

        var items = await new TempRuleProvider().ScanAsync(context);
        Assert.Empty(items); // 唯一过期文件在运行中 exe 的顶层子目录内 → 整项无收益不输出
    }

    internal static bool TryCreateJunction(string linkPath, string targetPath)
    {
        try
        {
            Directory.CreateSymbolicLink(linkPath, targetPath);
            return true;
        }
        catch
        {
            var psi = new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{linkPath}\" \"{targetPath}\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            using var p = Process.Start(psi);
            if (p is null) return false;
            p.WaitForExit(10000);
            return p.ExitCode == 0 && Directory.Exists(linkPath);
        }
    }
}
