using System.IO;
using RubbishCleaner.App.ViewModels;
using RubbishCleaner.Core.Leftover;
using RubbishCleaner.Core.Models;
using RubbishCleaner.Core.Residue;
using RubbishCleaner.Core.Uninstall;

namespace RubbishCleaner.App.Tests;

public class Tier1SafetyTests
{
    private sealed class FakeScanner(params LeftoverItem[] items) : ILeftoverScanner
    {
        public Task<LeftoverScanResult> ScanAsync(LeftoverScanOptions options, IProgress<LeftoverScanProgress>? progress = null, CancellationToken cancellationToken = default)
            => Task.FromResult(new LeftoverScanResult
            {
                Items = items,
                IndexDescription = "fake",
                Duration = TimeSpan.Zero,
            });
    }

    private static LeftoverItem Dir(string path) => new()
    {
        Id = path.ToLowerInvariant(),
        DirectoryPath = path,
        Kind = LeftoverKind.OrphanedUninstallerDirectory,
        Confidence = LeftoverConfidence.High,
        SoftwareName = Path.GetFileName(path),
        Evidence = ["test"],
    };

    private static InstalledApp App(string name, string location, string id = "app-id") => new()
    {
        Id = id,
        DisplayName = name,
        RegistryPath = @"HKLM\Software\Microsoft\Windows\CurrentVersion\Uninstall\" + id,
        InstallLocation = location,
        UninstallCommand = Path.Combine(location, "unins.exe"),
    };

    [Fact]
    public async Task CleanAsync_SkipsItemsClaimedAfterScan()
    {
        const string target = @"C:\Program Files\ReinstalledApp";
        InstalledAppsResult current = new([], 0, 0);
        var deleted = new List<string>();
        string? notifyBody = null;

        var vm = new LeftoversViewModel(
            new FakeScanner(Dir(target)),
            () => new LeftoverCleaner(path =>
            {
                deleted.Add(path);
                return LeftoverDeleteOutcome.Ok();
            }, _ => true),
            () => current,
            () => []);
        vm.ConfirmHandler = (_, _) => true;
        vm.NotifyHandler = (_, body) => notifyBody = body;

        await vm.ScanAsync();
        current = new InstalledAppsResult([App("刚装回的软件", target)], 1, 0);
        await vm.CleanAsync();

        Assert.Empty(deleted);
        Assert.NotNull(notifyBody);
        Assert.Contains("认领", notifyBody);
    }

    [Fact]
    public async Task CleanAsync_FailsClosedWhenInstalledAppsHasError()
    {
        const string target = @"C:\Program Files\LeftoverApp";
        var deleted = new List<string>();
        var vm = new LeftoversViewModel(
            new FakeScanner(Dir(target)),
            () => new LeftoverCleaner(path =>
            {
                deleted.Add(path);
                return LeftoverDeleteOutcome.Ok();
            }, _ => true),
            () => new InstalledAppsResult([], 0, 0, "registry read failed"),
            () => []);
        vm.ConfirmHandler = (_, _) => true;
        vm.NotifyHandler = (_, _) => { };

        await vm.ScanAsync();
        await vm.CleanAsync();

        Assert.Empty(deleted);
        Assert.Contains("安全起见", vm.StatusText);
    }

    [Fact]
    public void ShowUninstallResidue_DoesNotDuplicateCoveredFilesOrSayUninstallCompleted()
    {
        var vm = new LeftoversViewModel();
        vm.ShowUninstallResidue(new UninstallResidueResult
        {
            SoftwareName = "已结束软件",
            Directories = [Dir(@"C:\Program Files\LeftOnly")],
            RemainingFiles = [@"C:\Program Files\LeftOnly\a.dll", @"C:\Program Files\LeftOnly\b.dll"],
            RemovedCount = 10,
            SnapshotCount = 12,
        });

        Assert.Equal(1, vm.TotalCount);
        Assert.Equal(1, vm.CleanableCount);
        Assert.DoesNotContain("卸载完成", vm.StatusText);
        Assert.Contains("定向残留", vm.StatusText);
    }

    [Fact]
    public async Task Coordinator_TargetStillInstalled_ReturnsNullWithReasonAndDeletesSnapshot()
    {
        var dir = Path.Combine(Path.GetTempPath(), "rc-coord-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            var app = App("仍在的软件", @"C:\Program Files\StillHere", id: "reg-1");
            UninstallSnapshotStore.Save(new UninstallSnapshot(app.DisplayName, app.InstallLocation, DateTimeOffset.Now,
                [], app.UninstallCommand), dir);

            var coordinator = new UninstallResidueCoordinator(
                snapshotDirectory: dir,
                installedAppsResultProvider: () => new InstalledAppsResult([app], 1, 0));

            var result = await coordinator.ScanAfterAsync(app);

            Assert.Null(result);
            Assert.Contains("仍在已安装软件列表", coordinator.LastSkipReason);
            Assert.Null(UninstallSnapshotStore.LoadLatest(dir, app.DisplayName));
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, true);
            }
        }
    }

    [Fact]
    public async Task Coordinator_InstalledAppsHasError_FailsClosed()
    {
        var dir = Path.Combine(Path.GetTempPath(), "rc-coord-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            var app = App("卸载软件", @"C:\Program Files\GoneApp");
            UninstallSnapshotStore.Save(new UninstallSnapshot(app.DisplayName, app.InstallLocation, DateTimeOffset.Now,
                [], app.UninstallCommand), dir);

            var coordinator = new UninstallResidueCoordinator(
                snapshotDirectory: dir,
                installedAppsResultProvider: () => new InstalledAppsResult([], 1, 1, "HKLM 不可读"));

            var result = await coordinator.ScanAfterAsync(app);

            Assert.Null(result);
            Assert.Contains("未生成联动清理清单", coordinator.LastSkipReason);
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, true);
            }
        }
    }

    [Fact]
    public void AllMessageBoxAndCommonDialogCalls_AreCentralizedInOwnerAwareHelper()
    {
        var root = FindRepoRoot();
        var appDir = Path.Combine(root, "src", "RubbishCleaner.App");
        foreach (var file in Directory.EnumerateFiles(appDir, "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                || file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            {
                continue;
            }

            var text = File.ReadAllText(file);
            if (file.EndsWith("DialogOwner.cs", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            Assert.DoesNotContain("MessageBox.Show(", text);
            Assert.DoesNotContain(".ShowDialog()", text);
        }
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "RubbishCleaner.sln")))
            {
                return dir.FullName;
            }

            dir = dir.Parent!;
        }

        throw new InvalidOperationException("找不到解决方案根目录");
    }
}
