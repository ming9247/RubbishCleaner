using RubbishCleaner.Common.Mft;
using RubbishCleaner.Core.Leftover;
using RubbishCleaner.Core.Models;
using RubbishCleaner.Core.Residue;

namespace RubbishCleaner.Core.Tests;

public class ResidueClaimSafetyTests
{
    private sealed class FakeIndex : IVolumeFileIndex
    {
        public FileIndexAvailability Availability => FileIndexAvailability.Available;
        public string? UnavailableReason => null;
        public string Description => "fake";
        public Task<bool> PrepareAsync(IReadOnlyCollection<string> rootPaths, IProgress<string>? progress = null, CancellationToken cancellationToken = default)
            => Task.FromResult(true);
        public IReadOnlyList<IndexedFile> FindFiles(string directoryPath, IReadOnlySet<string> fileNames) => [];
        public DirectoryStatistics GetStatistics(string directoryPath) => new(1024, 1, 0, DateTimeOffset.Now);
        public void Release() { }
    }

    private sealed class Env(string root) : ILeftoverEnvironment
    {
        public bool DirectoryExists(string path)
            => string.Equals(path.TrimEnd(Path.DirectorySeparatorChar), root.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase)
               || Directory.Exists(path);
        public string? SelfDirectory => @"D:\Tools\RubbishCleaner";
    }

    private static InstalledApp App(string name, string? location, string? uninstall = null) => new()
    {
        Id = name,
        DisplayName = name,
        RegistryPath = @"HKLM\Software\Microsoft\Windows\CurrentVersion\Uninstall\" + name,
        InstallLocation = location,
        UninstallCommand = uninstall,
    };

    [Fact]
    public async Task InstallRootClaimedByAdditionalClaimPath_SuppressesInstallDirAndRemainingFiles()
    {
        var root = Path.Combine(Path.GetTempPath(), "RcClaimRoot", Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(root);
        try
        {
            var file = Path.Combine(root, "keep.log");
            File.WriteAllText(file, "x");
            var snapshot = new UninstallSnapshot("测试软件", root, DateTimeOffset.Now,
                [new SnapshotEntry("keep.log", false, 1)], Path.Combine(root, "unins.exe"));

            var result = await new UninstallResidueScanner(new FakeIndex(), new Env(root)).ScanAsync(
                snapshot,
                new UninstallResidueOptions
                {
                    ExtraRoots = [],
                    AdditionalClaimPaths = [root],
                    SettleDelaySeconds = 0,
                });

            Assert.Empty(result.RemainingFiles);
            Assert.DoesNotContain(result.Directories, d => string.Equals(d.DirectoryPath, root, StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, true);
            }
        }
    }

    [Fact]
    public async Task InstallRootClaimedByUninstallCommandDir_IsNotReported()
    {
        var root = Path.Combine(Path.GetTempPath(), "RcClaimUnins", Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(root);
        try
        {
            var snapshot = new UninstallSnapshot("测试软件", root, DateTimeOffset.Now,
                [new SnapshotEntry("app.exe", false, 1)], Path.Combine(root, "unins.exe"));
            var owner = App("其他组件", location: null, uninstall: Path.Combine(root, "unins.exe"));

            var result = await new UninstallResidueScanner(new FakeIndex(), new Env(root)).ScanAsync(
                snapshot,
                new UninstallResidueOptions
                {
                    ExtraRoots = [],
                    InstalledApps = [owner],
                    SettleDelaySeconds = 0,
                });

            Assert.DoesNotContain(result.Directories, d => string.Equals(d.DirectoryPath, root, StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, true);
            }
        }
    }

    [Fact]
    public async Task ContainerClaimPath_DoesNotSuppressWholeProgramFilesTree()
    {
        var claims = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        PathClaimGuard.AddClaim(claims, @"C:\Program Files");

        Assert.False(PathClaimGuard.IsClaimed(@"C:\Program Files\LeftoverApp", claims));
    }

    [Fact]
    public void PathClaimGuard_ChecksBothDirections()
    {
        var claims = PathClaimGuard.BuildClaims([App("A", @"C:\Program Files\Vendor\Product")]);

        Assert.True(PathClaimGuard.IsClaimed(@"C:\Program Files\Vendor\Product\bin", claims));
        Assert.True(PathClaimGuard.IsClaimed(@"C:\Program Files\Vendor", claims));
        Assert.False(PathClaimGuard.IsClaimed(@"C:\Program Files\OtherVendor\Product", claims));
    }
}
