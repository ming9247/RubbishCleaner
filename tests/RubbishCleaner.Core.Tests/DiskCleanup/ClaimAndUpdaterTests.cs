using RubbishCleaner.Common.Mft;
using RubbishCleaner.Common.Win32;
using RubbishCleaner.Core.DiskCleanup;
using RubbishCleaner.Core.DiskCleanup.Claims;
using RubbishCleaner.Core.DiskCleanup.Rules;
using RubbishCleaner.Core.Leftover;
using RubbishCleaner.Core.Models;

namespace RubbishCleaner.Core.Tests.DiskCleanup;

public class ClaimAndUpdaterTests : IDisposable
{
    private readonly string _sandbox;

    public ClaimAndUpdaterTests()
    {
        _sandbox = Path.Combine(Path.GetTempPath(), "rc-claim-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_sandbox);
    }

    public void Dispose()
    {
        try { Directory.Delete(_sandbox, true); } catch { }
    }

    private sealed class EmptyIndex : IVolumeFileIndex
    {
        public FileIndexAvailability Availability => FileIndexAvailability.Available;
        public string? UnavailableReason => null;
        public string Description => "empty test index";
        public Task<bool> PrepareAsync(IReadOnlyCollection<string> rootPaths, IProgress<string>? progress = null, CancellationToken cancellationToken = default)
            => Task.FromResult(true);
        public IReadOnlyList<IndexedFile> FindFiles(string directoryPath, IReadOnlySet<string> fileNames) => [];
        public DirectoryStatistics GetStatistics(string directoryPath) => new(0, 0, 0, DateTimeOffset.UtcNow);
        public void Release() { }
    }

    private sealed class RealDirEnvironment : ILeftoverEnvironment
    {
        public bool DirectoryExists(string path) => Directory.Exists(path);
        public string? SelfDirectory => Path.Combine(Path.GetTempPath(), "rc-self-sentinel");
    }

    private static InstalledApp App(string name, string? installLocation = null, string? displayIcon = null, string? uninstall = null)
        => new()
        {
            Id = name,
            DisplayName = name,
            RegistryPath = @"HKLM\Software\Microsoft\Windows\CurrentVersion\Uninstall\" + name,
            InstallLocation = installLocation,
            DisplayIcon = displayIcon,
            UninstallCommand = uninstall ?? @"C:\Windows\System32\msiexec.exe /x{00000000-0000-0000-0000-000000000000}",
        };

    private static UserProfileContext Profile(string root)
        => new("tester", Path.Combine(root, "Users", "tester"));

    private DiskCleanupScanContext DiskContext(UserProfileContext profile, InstalledAppClaimIndex index, RunningProcessSnapshot? processes = null)
        => new()
        {
            NowUtc = DateTime.UtcNow,
            IsElevated = true,
            Profiles = [profile],
            Processes = processes ?? new RunningProcessSnapshot([]),
            SafetyPolicy = new DiskCleanupSafetyPolicy(profiles: [profile], windowsDirectory: Path.Combine(_sandbox, "Windows")),
            ProcessRunner = new ProcessRunner(),
            WindowsDirectory = Path.Combine(_sandbox, "Windows"),
            ProgramDataDirectory = Path.Combine(_sandbox, "ProgramData"),
            ClaimIndex = index,
        };

    private Task<LeftoverScanResult> ScanLeftoversAsync(string localAppData, InstalledAppClaimIndex index, string? runningExe = null)
    {
        var processes = runningExe is null ? new RunningProcessSnapshot([]) : new RunningProcessSnapshot([new ProcessInfo(42, Path.GetFileNameWithoutExtension(runningExe), runningExe)]);
        var withProcesses = InstalledAppClaimIndex.Build(
            [], additionalClaimPaths: index.PathClaims, scanDefaultShortcuts: false, processes: processes);
        var scanner = new LeftoverScanner(new EmptyIndex(), new RealDirEnvironment());
        return scanner.ScanAsync(new LeftoverScanOptions
        {
            Roots = [localAppData],
            InstalledApps = [],
            ClaimIndex = withProcesses,
            IncludeUpdaterLeftovers = true,
            UpdaterLocalAppDataRoots = [localAppData],
        });
    }

    [Fact]
    public void DriveRoot_IsNeverClaimed_AndTwoSegmentInstallLocationIsClaimed()
    {
        var rootClaims = PathClaimGuard.BuildClaims([App("RootApp", installLocation: @"D:\")]); Assert.DoesNotContain(rootClaims, c => c.Equals(@"D:\", StringComparison.OrdinalIgnoreCase) || c.Equals(@"D:", StringComparison.OrdinalIgnoreCase));
        var claims = PathClaimGuard.BuildClaims([App("Foo", installLocation: @"D:\Foo")]);
        Assert.Contains(claims, c => c.Equals(@"D:\Foo", StringComparison.OrdinalIgnoreCase));
        Assert.True(PathClaimGuard.IsClaimed(@"D:\Foo", new HashSet<string>(claims, StringComparer.OrdinalIgnoreCase)));
    }

    [Theory]
    [InlineData("\"D:\\Tools\\Foo\\foo.exe\",0", "D:\\Tools\\Foo\\foo.exe")]
    [InlineData("\"D:\\Tools\\Foo\\foo.exe\"", "D:\\Tools\\Foo\\foo.exe")]
    [InlineData("D:\\Tools\\Foo\\foo.exe,0", "D:\\Tools\\Foo\\foo.exe")]
    [InlineData("D:\\Tools\\Foo\\foo.exe", "D:\\Tools\\Foo\\foo.exe")]
    [InlineData("C:\\Windows\\System32\\shell32.dll,-1", null)]
    public void DisplayIcon_ExtractsExePath(string raw, string? expected)
        => Assert.Equal(expected, PathClaimGuard.ExtractExecutableFromDisplayIcon(raw));

    [Fact]
    public void DisplayIcon_ProducesDirectoryClaimAndToken_AndMatchesCrossDriveRoamingFolder()
    {
        var app = App("直播伴侣", installLocation: @"D:\直播伴侣\webcast_mate", displayIcon: "\"D:\\直播伴侣\\webcast_mate\\mate.exe\",0");
        var index = InstalledAppClaimIndex.Build([app], scanDefaultShortcuts: false, processes: new RunningProcessSnapshot([]));

        Assert.True(index.MatchesInstallToken("webcast_mate"));
        Assert.True(index.MatchesInstallToken(Path.Combine("C:\\Users\\taco\\AppData\\Roaming", "webcast_mate")));
        Assert.False(index.MatchesInstallToken("webcast"));

        var iconOnly = InstalledAppClaimIndex.Build(
            [App("IconTool", displayIcon: "\"D:\\Tools\\IconToolDir\\icon.exe\",0")],
            scanDefaultShortcuts: false, processes: new RunningProcessSnapshot([]));
        Assert.True(iconOnly.IsPathClaimed(@"D:\Tools\IconToolDir\subfolder"));
        Assert.True(iconOnly.MatchesInstallToken("icongrouptool") == false);
        Assert.True(iconOnly.MatchesInstallToken("iconToolDir"));
    }

    [Fact]
    public void ShortcutTarget_ViaFakeLinkReader_ClaimsTargetDirectoryAndToken()
    {
        var desktop = Path.Combine(_sandbox, "Desktop");
        Directory.CreateDirectory(desktop);
        var lnk = Path.Combine(desktop, "FooPortable.lnk");
        File.WriteAllBytes(lnk, [0]);

        var index = InstalledAppClaimIndex.Build(
            [], shortcutDirectories: [desktop], scanDefaultShortcuts: false,
            processes: new RunningProcessSnapshot([]),
            linkReader: path => new ShellLinkInfo(@"D:\PortableTest\foo_client\foo.exe", null, null, null, null));

        Assert.True(index.IsPathClaimed(Path.Combine("D:\\PortableTest\\foo_client", "sub")));
        Assert.True(index.MatchesInstallToken(Path.Combine("C:\\Users\\taco\\AppData\\Local", "foo_client")));
        Assert.Contains(@"D:\PortableTest\foo_client", index.PathClaims);
    }

    private static async Task<ClaimAndUpdaterTestsData> CreateUpdaterSandboxAsync(string leaf, bool withUserData = true)
    {
        await Task.CompletedTask;
        var root = Path.Combine(Path.GetTempPath(), "rc-upd-sb-" + Guid.NewGuid().ToString("N"));
        var profile = Profile(root);
        var updaterDir = Path.Combine(profile.LocalAppData, leaf);
        Directory.CreateDirectory(Path.Combine(updaterDir, "pending"));
        var installer = Path.Combine(updaterDir, "installer.exe");
        var pending = Path.Combine(updaterDir, "pending", "pkg-1.2.3.exe");
        File.WriteAllBytes(installer, new byte[2048]);
        File.WriteAllBytes(pending, new byte[4096]);
        var old = DateTime.UtcNow.AddDays(-8);
        if (withUserData)
        {
            var userData = Path.Combine(updaterDir, "settings.json");
            File.WriteAllText(userData, "{}");
            File.SetLastWriteTimeUtc(userData, old);
        }
        File.SetLastWriteTimeUtc(installer, old);
        File.SetLastWriteTimeUtc(pending, old);
        return new ClaimAndUpdaterTestsData(root, profile, updaterDir, installer, pending);
    }

    private sealed record ClaimAndUpdaterTestsData(string Root, UserProfileContext Profile, string UpdaterDir, string Installer, string Pending)
    {
        public string PendingFile => Pending;
    }

    [Fact]
    public async Task LiveUpdater_OnlyInDiskCleanup_OnlyInstallerAndPendingFiles_AndRecycleBinNotBlocked()
    {
        var data = await CreateUpdaterSandboxAsync("foo-updater");
        try
        {
            var app = App("Foo", installLocation: @"D:\Foo");
            var index = InstalledAppClaimIndex.Build([app], scanDefaultShortcuts: false, processes: new RunningProcessSnapshot([]));

            var diskItems = await new UpdaterCacheRuleProvider().ScanAsync(DiskContext(data.Profile, index));
            var item = Assert.Single(diskItems);
            Assert.Equal(CleanupActionKind.RecycleBinMove, item.ActionKind);
            Assert.Null(item.BlockReason); // 验证 CheckRecycleBinTarget 不会把 AppData 下文件误拒
            Assert.True(item.DefaultSelected);
            Assert.Equal(2, item.SpecificFilePaths.Count);
            Assert.Contains(data.Installer, item.SpecificFilePaths);
            Assert.Contains(data.PendingFile, item.SpecificFilePaths);
            Assert.DoesNotContain(item.SpecificFilePaths, p => p.EndsWith("settings.json"));

            // 互斥另一半：卸载残留扫描里绝不出现
            var leftoverResult = await ScanLeftoversAsync(data.Profile.LocalAppData, index);
            Assert.DoesNotContain(leftoverResult.Items, i => string.Equals(i.DirectoryPath, data.UpdaterDir, StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            try { Directory.Delete(data.Root, true); } catch { }
        }
    }

    [Fact]
    public async Task OrphanUpdater_OnlyInLeftovers_WithHighConfidence_WhenStaleOver7Days()
    {
        var data = await CreateUpdaterSandboxAsync("orphanedtool-updater");
        try
        {
            var index = InstalledAppClaimIndex.Build([App("Other", installLocation: @"D:\Other")], scanDefaultShortcuts: false, processes: new RunningProcessSnapshot([]));
            var diskItems = await new UpdaterCacheRuleProvider().ScanAsync(DiskContext(data.Profile, index));
            Assert.Empty(diskItems);

            var leftoverResult = await ScanLeftoversAsync(data.Profile.LocalAppData, index);
            var orphan = Assert.Single(leftoverResult.Items, i => string.Equals(i.DirectoryPath, data.UpdaterDir, StringComparison.OrdinalIgnoreCase));
            Assert.Equal(LeftoverKind.OrphanedUninstallerDirectory, orphan.Kind);
            Assert.Equal(LeftoverConfidence.High, orphan.Confidence);
            Assert.Null(orphan.BlockReason);
        }
        finally
        {
            try { Directory.Delete(data.Root, true); } catch { }
        }
    }

    [Fact]
    public async Task OrphanUpdater_WithRunningExecutable_IsBlockedInLeftoverResults()
    {
        var data = await CreateUpdaterSandboxAsync("runtool-updater");
        try
        {
            var runningExe = Path.Combine(data.UpdaterDir, "runtool.exe");
            File.WriteAllBytes(runningExe, [1]);
            File.SetLastWriteTimeUtc(runningExe, DateTime.UtcNow.AddDays(-8));

            var index = InstalledAppClaimIndex.Build([], scanDefaultShortcuts: false, processes: new RunningProcessSnapshot([]));
            var result = await ScanLeftoversAsync(data.Profile.LocalAppData, index, runningExe);
            var orphan = Assert.Single(result.Items, i => string.Equals(i.DirectoryPath, data.UpdaterDir, StringComparison.OrdinalIgnoreCase));
            Assert.NotNull(orphan.BlockReason);
            Assert.Contains("正在运行", orphan.BlockReason);
        }
        finally
        {
            try { Directory.Delete(data.Root, true); } catch { }
        }
    }

    [Fact]
    public void LeftoverCleaner_WhenFreshClaimCheckReturnsTrue_SkipsDeleteAndReports()
    {
        var dir = Path.Combine(_sandbox, "now-claimed");
        Directory.CreateDirectory(dir);
        var calls = 0;
        var cleaner = new LeftoverCleaner(p =>
        {
            calls++;
            return LeftoverDeleteOutcome.Ok();
        });
        var target = new LeftoverCleanupTarget(dir, "test", LeftoverKind.OrphanedUninstallerDirectory, 100, 1, []);

        var results = cleaner.Execute(new LeftoverCleanupPlan { Targets = [target] }, isClaimedNow: _ => true);

        Assert.Equal(0, calls);
        var r = Assert.Single(results);
        Assert.False(r.Success);
        Assert.Contains("认领", r.Message);
        Assert.True(Directory.Exists(dir));
    }

    [Fact]
    public void LeftoverCleaner_WhenSafetyGuardFails_SkipsDelete()
    {
        var calls = 0;
        var cleaner = new LeftoverCleaner(_ =>
        {
            calls++;
            return LeftoverDeleteOutcome.Ok();
        });
        var target = new LeftoverCleanupTarget(@"C:\Windows\System32", "bad", LeftoverKind.OrphanedUninstallerDirectory, 100, 1, []);

        var results = cleaner.Execute(new LeftoverCleanupPlan { Targets = [target] });
        Assert.Equal(0, calls);
        Assert.False(Assert.Single(results).Success);
    }
}
