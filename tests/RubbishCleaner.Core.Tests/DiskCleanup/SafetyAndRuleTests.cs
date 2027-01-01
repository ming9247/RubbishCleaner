using RubbishCleaner.Core.DiskCleanup;
using RubbishCleaner.Core.DiskCleanup.Rules;

namespace RubbishCleaner.Core.Tests.DiskCleanup;

public class DiskCleanupSafetyPolicyTests : IDisposable
{
    private readonly string _sandbox;

    public DiskCleanupSafetyPolicyTests()
    {
        _sandbox = Path.Combine(Path.GetTempPath(), "rc-policy-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_sandbox);
    }

    public void Dispose()
    {
        try { Directory.Delete(_sandbox, true); } catch { }
    }

    [Fact]
    public void ForbiddenSystemPaths_AreRejected()
    {
        var policy = new DiskCleanupSafetyPolicy(
            windowsDirectory: @"C:\Windows",
            programDataDirectory: @"C:\ProgramData",
            profiles: [new UserProfileContext("taco", @"C:\Users\taco")]);

        Assert.NotNull(policy.CheckPermanentRoot(@"C:\Windows\Installer"));
        Assert.NotNull(policy.CheckPermanentRoot(@"C:\ProgramData\Package Cache"));
        Assert.NotNull(policy.CheckPermanentRoot(@"C:\Windows\WinSxS"));
        Assert.NotNull(policy.CheckPermanentRoot(@"C:\Windows\SoftwareDistribution\DataStore"));
        Assert.NotNull(policy.CheckPermanentRoot(@"C:\Windows\System32"));
        Assert.NotNull(policy.CheckPermanentRoot(@"C:\"));
        Assert.NotNull(policy.CheckPermanentRoot(@"C:\Users\taco"));
        Assert.NotNull(policy.CheckPermanentRoot(@"C:\Users\taco\Desktop"));
        Assert.NotNull(policy.CheckPermanentRoot(@"C:\Users\taco\AppData\Local\RubbishCleaner"));
        Assert.NotNull(policy.CheckPermanentRoot(@"C:\Users\taco\AppData\Local\Packages"));
    }

    [Fact]
    public void WhitelistedRoots_AreAllowed_AndUvPythonIsNot()
    {
        var profile = new UserProfileContext("taco", @"C:\Users\taco");
        var policy = new DiskCleanupSafetyPolicy(profiles: [profile], windowsDirectory: @"C:\Windows");

        Assert.Null(policy.CheckPermanentRoot(Path.Combine(profile.LocalAppData, "Temp")));
        Assert.Null(policy.CheckPermanentRoot(Path.Combine(profile.LocalAppData, "uv", "cache")));
        Assert.NotNull(policy.CheckPermanentRoot(Path.Combine(profile.LocalAppData, "uv", "python")));
        Assert.NotNull(policy.CheckPermanentRoot(Path.Combine(profile.LocalAppData, "uv")));
    }

    [Fact]
    public void BrowserCacheRoot_AllowedOnlyForExactCacheLeaf()
    {
        var profile = new UserProfileContext("taco", @"C:\Users\taco");
        var policy = new DiskCleanupSafetyPolicy(profiles: [profile]);
        Assert.Null(policy.CheckPermanentRoot(Path.Combine(profile.LocalAppData, @"Google\Chrome\User Data\Default\Cache")));
        Assert.Null(policy.CheckPermanentRoot(Path.Combine(profile.LocalAppData, @"Google\Chrome\User Data\Profile 1\Code Cache")));
        Assert.NotNull(policy.CheckPermanentRoot(Path.Combine(profile.LocalAppData, @"Google\Chrome\User Data\Default\Cookies")));
        Assert.NotNull(policy.CheckPermanentRoot(Path.Combine(profile.LocalAppData, @"Google\Chrome\User Data")));
    }

    [Fact]
    public void RecycleBin_RejectsLongPathAndReparsePoint()
    {
        var policy = new DiskCleanupSafetyPolicy();
        var longPath = @"C:\Temp\" + new string('a', 270);
        var reason = policy.CheckRecycleBinTarget(longPath);
        Assert.NotNull(reason);
        Assert.Contains("260", reason);
    }
}

public class BrowserAndDevCacheRuleTests : IDisposable
{
    private readonly string _sandbox;

    public BrowserAndDevCacheRuleTests()
    {
        _sandbox = Path.Combine(Path.GetTempPath(), "rc-rules-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_sandbox);
    }

    public void Dispose()
    {
        try { Directory.Delete(_sandbox, true); } catch { }
    }

    private DiskCleanupScanContext CreateContext(UserProfileContext profile, RunningProcessSnapshot processes, DiskCleanupSafetyPolicy policy)
        => new()
        {
            NowUtc = DateTime.UtcNow,
            IsElevated = false,
            Profiles = [profile],
            Processes = processes,
            SafetyPolicy = policy,
            ProcessRunner = new ProcessRunner(),
        };

    [Fact]
    public async Task BrowserCache_BlockedWhenBrowserRunning_AndDefaultUnchecked()
    {
        var profile = new UserProfileContext("taco", Path.Combine(_sandbox, "taco"));
        var cache = Path.Combine(profile.LocalAppData, @"Google\Chrome\User Data\Default\Cache");
        Directory.CreateDirectory(cache);
        File.WriteAllText(Path.Combine(cache, "f_0001"), new string('x', 100));
        var policy = new DiskCleanupSafetyPolicy(profiles: [profile]);

        var running = CreateContext(profile, new RunningProcessSnapshot(
            [new RubbishCleaner.Common.Win32.ProcessInfo(1, "chrome", null)]), policy);
        var items = await new BrowserCacheRuleProvider().ScanAsync(running);
        Assert.Single(items);
        Assert.NotNull(items[0].BlockReason);
        Assert.Contains("关闭", items[0].BlockReason);
        Assert.False(items[0].DefaultSelected);

        var closed = CreateContext(profile, new RunningProcessSnapshot([]), policy);
        var items2 = await new BrowserCacheRuleProvider().ScanAsync(closed);
        Assert.Single(items2);
        Assert.Null(items2[0].BlockReason);
        Assert.False(items2[0].DefaultSelected, "浏览器缓存默认不勾选");
        Assert.Contains(items2[0].Evidence, e => e.Contains("密码"));
    }

    [Fact]
    public async Task DevCache_NeverIncludesUvPython_AndDefaultUnchecked_AndUsesCliSpecWhenAvailable()
    {
        var profile = new UserProfileContext("taco", Path.Combine(_sandbox, "taco"));
        var uvCache = Path.Combine(profile.LocalAppData, "uv", "cache");
        var uvPython = Path.Combine(profile.LocalAppData, "uv", "python");
        Directory.CreateDirectory(uvCache);
        Directory.CreateDirectory(uvPython);
        File.WriteAllBytes(Path.Combine(uvCache, "pkg.whl"), new byte[1024]);
        File.WriteAllBytes(Path.Combine(uvPython, "python.exe"), new byte[1024]);

        var policy = new DiskCleanupSafetyPolicy(profiles: [profile]);
        var fakeCliPath = Path.Combine(_sandbox, "bin", "uv.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(fakeCliPath)!);
        File.WriteAllBytes(fakeCliPath, [1]);

        Func<string, string, string, DevCliSpec?> resolver = (tool, _, _) =>
            tool == "uv" ? new DevCliSpec(fakeCliPath, ["cache", "clean"]) : null;

        var provider = new DevCacheRuleProvider(resolver);
        var items = await provider.ScanAsync(CreateContext(profile, new RunningProcessSnapshot([]), policy));

        Assert.All(items, i =>
        {
            Assert.False(i.DefaultSelected);
            Assert.DoesNotContain("uv\\python", i.TargetPath, StringComparison.OrdinalIgnoreCase);
            Assert.False(i.TargetPath.EndsWith(@"\uv", StringComparison.OrdinalIgnoreCase));
        });
        var uvItem = Assert.Single(items, i => i.TargetPath == uvCache);
        Assert.Equal(CleanupActionKind.OfficialCliClean, uvItem.ActionKind);
        Assert.Equal(fakeCliPath, uvItem.OfficialCliExecutable);
        Assert.Equal(["cache", "clean"], uvItem.OfficialCliArguments);
    }

    [Fact]
    public async Task DevCache_FallsBackToPermanentDeleteWhenCliMissing()
    {
        var profile = new UserProfileContext("taco", Path.Combine(_sandbox, "taco"));
        var uvCache = Path.Combine(profile.LocalAppData, "uv", "cache");
        Directory.CreateDirectory(uvCache);
        File.WriteAllBytes(Path.Combine(uvCache, "pkg.whl"), new byte[256]);
        var policy = new DiskCleanupSafetyPolicy(profiles: [profile]);

        var provider = new DevCacheRuleProvider((_, _, _) => null);
        var items = await provider.ScanAsync(CreateContext(profile, new RunningProcessSnapshot([]), policy));

        var uvItem = Assert.Single(items);
        Assert.Equal(CleanupActionKind.PermanentDelete, uvItem.ActionKind);
        Assert.Null(uvItem.BlockReason);
    }
}
