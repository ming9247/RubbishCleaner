using RubbishCleaner.Common.Win32;
using RubbishCleaner.Core.DiskCleanup;
using RubbishCleaner.Core.DiskCleanup.Tasks;
using RubbishCleaner.Core.Models;
using RubbishCleaner.Core.Uninstall;

namespace RubbishCleaner.Core.Tests.DiskCleanup;

public class DiskCleanupExecutorTests : IDisposable
{
    private readonly string _sandbox;
    private readonly string _tempRoot;
    private readonly UserProfileContext _profile;

    public DiskCleanupExecutorTests()
    {
        _sandbox = Path.Combine(Path.GetTempPath(), "rc-exec-" + Guid.NewGuid().ToString("N"));
        _tempRoot = Path.Combine(_sandbox, "AllowedTemp");
        _profile = new UserProfileContext("tester", Path.Combine(_sandbox, "Users", "tester"));
        Directory.CreateDirectory(_tempRoot);
    }

    public void Dispose()
    {
        try { Directory.Delete(_sandbox, true); } catch { }
    }

    private DiskCleanupSafetyPolicy Policy => new(
        additionalAllowedRoots: [_tempRoot],
        profiles: [_profile],
        windowsDirectory: Path.Combine(_sandbox, "Windows"),
        programDataDirectory: Path.Combine(_sandbox, "ProgramData"));

    private static string WriteFile(string path, int bytes = 512, DateTime? writeUtc = null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[bytes]);
        if (writeUtc.HasValue) File.SetLastWriteTimeUtc(path, writeUtc.Value);
        return path;
    }

    private static DiskCleanupItem PermItem(string root, DateTime? nowForAge = null, long bytes = 1000, int count = 1, TimeSpan? minAge = null)
        => new(DiskCleanupItem.CreateId("t", root), DiskCleanupGroup.TempFiles, "临时文件", "临时测试 " + Path.GetFileName(root),
            root, DiskCleanupItemKind.DirectoryContents, CleanupActionKind.PermanentDelete, bytes, count,
            minAge ?? TimeSpan.FromHours(24), nowForAge ?? DateTime.UtcNow, true, false, null, []);

    private sealed class SyncProgress<T>(Action<T> action) : IProgress<T>
    {
        public void Report(T value) => action(value);
    }

    [Fact]
    public async Task NewFileCreatedAfterPlanCutoff_IsNotDeleted_AndCutoffIsFixedAtPlanTime()
    {
        var plannedAt = new DateTime(2027, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        var oldFile = WriteFile(Path.Combine(_tempRoot, "old.txt"), 800, plannedAt.AddHours(-2));
        var freshFile = WriteFile(Path.Combine(_tempRoot, "fresh.txt"), 800, plannedAt.AddMinutes(5));

        var item = PermItem(_tempRoot, minAge: TimeSpan.FromHours(1));
        var plan = new DiskCleanupPlanBuilder().BuildPlan([item], new HashSet<string> { item.Id }, plannedAt);

        Assert.Equal(plannedAt - TimeSpan.FromHours(1), plan.Targets[0].CutoffUtc);

        var executor = new DiskCleanupExecutor(processSnapshotFactory: () => new RunningProcessSnapshot([]));
        var summary = await executor.ExecuteAsync(plan, Policy);

        Assert.False(summary.WasCancelled);
        Assert.True(File.Exists(freshFile), "晚于 CutoffUtc 的文件绝不能被删除");
        Assert.False(File.Exists(oldFile), "早于 CutoffUtc 的文件应被删除");
        Assert.True(Directory.Exists(_tempRoot), "根目录本身必须保留");
    }

    [Fact]
    public async Task PlanBuilder_SkipsBlockedItems_AndDedupesIds()
    {
        var good = PermItem(_tempRoot);
        var blocked = good with { Id = "blocked-id", BlockReason = "浏览器正在运行" };
        var plan = new DiskCleanupPlanBuilder().BuildPlan(
            [good, good, blocked], new HashSet<string> { good.Id, blocked.Id }, new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc));

        Assert.Single(plan.Targets);
        Assert.Single(plan.Skipped);
        Assert.Equal("blocked-id", plan.Skipped[0].ItemId);
        Assert.False(plan.IsEmpty);
    }

    [Fact]
    public async Task Tou_RejectedRootOrReparsePoint_ChangesAfterScan_NeverDeletesFiles()
    {
        var outside = Path.Combine(_sandbox, "OutsideWhitelist");
        var sentinel = WriteFile(Path.Combine(outside, "precious.txt"), 100, DateTime.UtcNow.AddDays(-5));
        // 1. 不在白名单内的目录即使文件很旧也拒绝永久删
        var item1 = PermItem(outside);
        var executor = new DiskCleanupExecutor(processSnapshotFactory: () => new RunningProcessSnapshot([]));
        var res1 = await executor.ExecuteAsync(new DiskCleanupPlanBuilder().BuildPlan([item1], new HashSet<string> { item1.Id }), Policy);
        Assert.False(Assert.Single(res1.Results).Success);
        Assert.True(File.Exists(sentinel));
        Assert.Contains("安全复核", res1.Results[0].Message);

        // 2. 扫描后目录被替换成符号链接（重解析点）→ 拒绝进入外部目录
        var linkPath = Path.Combine(_tempRoot, "swapped-link");
        var externalTarget = Path.Combine(_sandbox, "ExternalTarget");
        var externalFile = WriteFile(Path.Combine(externalTarget, "keep.txt"), 100, DateTime.UtcNow.AddDays(-5));
        Assert.True(TempAndFileTreeTests.TryCreateJunction(linkPath, externalTarget));
        var item2 = PermItem(linkPath);
        var res2 = await executor.ExecuteAsync(new DiskCleanupPlanBuilder().BuildPlan([item2], new HashSet<string> { item2.Id }), Policy);
        Assert.False(Assert.Single(res2.Results).Success);
        Assert.True(File.Exists(externalFile));

        // 3. 执行时新启动的进程位于 Temp 顶层子目录 → 该子目录内文件受运行进程保护不删除
        var activeDir = Path.Combine(_tempRoot, "active-proc");
        var activeExe = WriteFile(Path.Combine(activeDir, "running.exe"), 200, DateTime.UtcNow.AddDays(-3));
        var staleSibling = WriteFile(Path.Combine(_tempRoot, "stale-sibling.txt"), 100, DateTime.UtcNow.AddDays(-3));
        var livePolicy = Policy;
        var item3 = PermItem(_tempRoot);
        var execWithRunning = new DiskCleanupExecutor(
            processSnapshotFactory: () => new RunningProcessSnapshot([new ProcessInfo(77, "running", activeExe)]));
        await execWithRunning.ExecuteAsync(new DiskCleanupPlanBuilder().BuildPlan([item3], new HashSet<string> { item3.Id }), livePolicy);
        Assert.True(File.Exists(activeExe), "运行中 exe 所在顶层子目录整体豁免");
        Assert.False(File.Exists(staleSibling));
    }

    [Fact]
    public async Task UpdaterRecycleBin_OnlyExplicitInstallerAndPendingFiles_NeverMovesDirectoryOrUserData()
    {
        var updaterDir = Path.Combine(_sandbox, "foo-updater");
        var installer = WriteFile(Path.Combine(updaterDir, "installer.exe"), 1000);
        var pendingFile = WriteFile(Path.Combine(updaterDir, "pending", "pkg.msi"), 2000);
        var userState = WriteFile(Path.Combine(updaterDir, "settings.json"), 100);

        var received = new List<string>();
        var moveFake = new Func<string, (bool Success, string Message)>(path =>
        {
            received.Add(path);
            return (true, "ok");
        });

        var item = new DiskCleanupItem(
            DiskCleanupItem.CreateId("up", updaterDir), DiskCleanupGroup.UpdaterPackageCache, "软件更新安装包缓存", "foo-updater",
            updaterDir, DiskCleanupItemKind.UpdaterPackageFiles, CleanupActionKind.RecycleBinMove, 3000, 2, TimeSpan.Zero,
            DateTime.UtcNow, true, false, null, [])
        {
            SpecificFilePaths = [installer, pendingFile, userState, updaterDir], // 后两个是越界/非白名单目标，必须被拦截
        };

        var executor = new DiskCleanupExecutor(moveToRecycleBin: moveFake);
        var summary = await executor.ExecuteAsync(new DiskCleanupPlanBuilder().BuildPlan([item], new HashSet<string> { item.Id }), Policy);

        Assert.Equal(2, received.Count);
        Assert.Contains(installer, received);
        Assert.Contains(pendingFile, received);
        Assert.DoesNotContain(updaterDir, received);
        Assert.DoesNotContain(userState, received);
        Assert.DoesNotContain(received, Directory.Exists);

        var r = Assert.Single(summary.Results);
        Assert.True(r.Success);
        Assert.True(r.LockedOrSkippedFileCount >= 2);
        Assert.Equal(3000, r.BytesFreedEstimate);
    }

    [Fact]
    public async Task RecycleBin_FailureNeverFallsBackToPermanentDelete()
    {
        var updaterDir = Path.Combine(_sandbox, "bar-updater");
        var installer = WriteFile(Path.Combine(updaterDir, "installer.exe"), 5000);
        var item = new DiskCleanupItem(
            DiskCleanupItem.CreateId("up2", updaterDir), DiskCleanupGroup.UpdaterPackageCache, "软件更新安装包缓存", "bar-updater",
            updaterDir, DiskCleanupItemKind.UpdaterPackageFiles, CleanupActionKind.RecycleBinMove, 5000, 1, TimeSpan.Zero,
            DateTime.UtcNow, true, false, null, [])
        { SpecificFilePaths = [installer] };

        var executor = new DiskCleanupExecutor(moveToRecycleBin: _ => (false, "模拟回收站不可用"));
        var summary = await executor.ExecuteAsync(new DiskCleanupPlanBuilder().BuildPlan([item], new HashSet<string> { item.Id }), Policy);

        Assert.False(Assert.Single(summary.Results).Success);
        Assert.True(File.Exists(installer), "回收站失败绝不能反向永久删除文件");
    }

    [Fact]
    public async Task Cancellation_StopsStartingRemainingTargets()
    {
        var itemA = PermItem(WriteDir("A"));
        var itemB = PermItem(WriteDir("B"));
        var itemC = PermItem(WriteDir("C"));
        var plan = new DiskCleanupPlanBuilder().BuildPlan([itemA, itemB, itemC], new HashSet<string> { itemA.Id, itemB.Id, itemC.Id });

        using var cts = new CancellationTokenSource();
        var progress = new SyncProgress<DiskCleanupProgress>(p =>
        {
            if (p.Stage == "已完成项" && p.Completed == 1) cts.Cancel();
        });

        var executor = new DiskCleanupExecutor(processSnapshotFactory: () => new RunningProcessSnapshot([]));
        var summary = await executor.ExecuteAsync(plan, Policy, progress, cts.Token);

        Assert.True(summary.WasCancelled);
        Assert.Single(summary.Results);
        Assert.Contains("已完成 1/3 项，用户取消了剩余项", summary.Message);
        Assert.False(Directory.EnumerateFiles(Path.Combine(_tempRoot, "A")).Any());
        Assert.True(Directory.EnumerateFiles(Path.Combine(_tempRoot, "B")).Any());
        Assert.True(Directory.EnumerateFiles(Path.Combine(_tempRoot, "C")).Any());
    }

    private string WriteDir(string name)
    {
        var d = Path.Combine(_tempRoot, name);
        WriteFile(Path.Combine(d, "old.bin"), 100, DateTime.UtcNow.AddDays(-3));
        return d;
    }

    private sealed class FakeRunner(ProcessRunResult cliResult) : IProcessRunner
    {
        public List<string[]> Calls { get; } = [];
        public ProcessRunResult Run(string fileName, IReadOnlyList<string> arguments, TimeSpan timeout, CancellationToken cancellationToken = default)
        {
            Calls.Add(arguments.ToArray());
            if (fileName.EndsWith("schtasks.exe", StringComparison.OrdinalIgnoreCase) && arguments.Contains("/Query"))
            {
                return new ProcessRunResult(0, "<Task><Settings><Enabled>true</Enabled></Settings></Task>", null, false);
            }
            return cliResult;
        }
    }

    [Fact]
    public async Task OfficialCli_UsesExactArgs_AndFallsBackToPermanentOnFailure()
    {
        var cacheRoot = Path.Combine(_profile.LocalAppData, "uv", "cache");
        var wheel = WriteFile(Path.Combine(cacheRoot, "pkg.whl"), 4096, DateTime.UtcNow.AddDays(-2));
        var item = PermItem(cacheRoot) with
        {
            ActionKind = CleanupActionKind.OfficialCliClean,
            OfficialCliExecutable = "C:\\fake-bin\\uv.exe",
            OfficialCliArguments = ["cache", "clean"],
            MinFileAge = TimeSpan.Zero,
        };
        var plan = new DiskCleanupPlanBuilder().BuildPlan([item], new HashSet<string> { item.Id });

        var okRunner = new FakeRunner(new ProcessRunResult(0, "ok", null, false));
        var okRes = await new DiskCleanupExecutor(okRunner).ExecuteAsync(plan, Policy);
        Assert.True(Assert.Single(okRes.Results).Success);
        Assert.Equal(["cache", "clean"], okRunner.Calls[0]);
        Assert.True(File.Exists(wheel), "CLI 成功时执行器不应再额外删文件");

        var failRunner = new FakeRunner(new ProcessRunResult(1, null, "boom", false));
        var fbRes = await new DiskCleanupExecutor(failRunner).ExecuteAsync(plan, Policy);
        Assert.True(Assert.Single(fbRes.Results).Success);
        Assert.False(File.Exists(wheel), "CLI 失败应降级清理白名单缓存内容");
        Assert.Contains("降级", fbRes.Results[0].Message);
    }

    [Fact]
    public async Task DisableTask_DelegatesToUpdaterTaskManager_WithBackupPath()
    {
        var state = new TaskStateHolder(true);
        var taskRunner = new StatefulTaskRunner(state);
        var tmpBackupDir = Path.Combine(_sandbox, "task-backups");
        var mgr = new UpdaterTaskManager(taskRunner, () => true, _ => true, Path.Combine(_sandbox, "Win"),
            new RubbishCleaner.Core.DiskCleanup.Backup.TaskStateBackupStore { DirectoryPath = tmpBackupDir },
            fileReader: _ => null);

        var item = new DiskCleanupItem(
            DiskCleanupItem.CreateId("task", "vs"), DiskCleanupGroup.BackgroundTaskRule, "后台自动下载任务",
            "Visual Studio 后台更新下载", @"\Microsoft\VisualStudio\Updates\BackgroundDownload",
            DiskCleanupItemKind.ScheduledTaskDisable, CleanupActionKind.DisableScheduledTask,
            0, 0, TimeSpan.Zero, DateTime.UtcNow, false, true, null, [])
        { ScheduledTaskRuleId = "vs-background-download" };

        var executor = new DiskCleanupExecutor(taskManager: mgr);
        var summary = await executor.ExecuteAsync(new DiskCleanupPlanBuilder().BuildPlan([item], new HashSet<string> { item.Id }), Policy);
        var r = Assert.Single(summary.Results);
        Assert.True(r.Success, r.Message);
        Assert.NotNull(r.BackupPath);
        Assert.False(state.Enabled);
    }

    private sealed class TaskStateHolder(bool enabled) { public bool Enabled = enabled; }

    private sealed class StatefulTaskRunner(TaskStateHolder s) : IProcessRunner
    {
        public ProcessRunResult Run(string fileName, IReadOnlyList<string> arguments, TimeSpan timeout, CancellationToken ct = default)
        {
            if (arguments.Contains("/DISABLE")) s.Enabled = false;
            if (arguments.Contains("/ENABLE")) s.Enabled = true;
            var en = s.Enabled ? "true" : "false";
            return new ProcessRunResult(0, $"<Task><Settings><Enabled>{en}</Enabled></Settings></Task>", null, false);
        }
    }

    private sealed class StubProvider(DiskCleanupGroup group, IReadOnlyList<DiskCleanupItem> items, TimeSpan delay) : IDiskCleanupRuleProvider
    {
        public string RuleId => group.ToString();
        public DiskCleanupGroup Group => group;
        public async Task<IReadOnlyList<DiskCleanupItem>> ScanAsync(DiskCleanupScanContext context, CancellationToken ct = default)
        {
            Assert.NotNull(context.ClaimIndex);
            await Task.Delay(delay, ct);
            return items;
        }
    }

    [Fact]
    public async Task Scanner_StreamsEachProviderResult_AndSharesClaimIndex()
    {
        var apps = new List<InstalledApp>
        {
            new() { Id = "a", DisplayName = "Foo", RegistryPath = "HKLM\\foo", InstallLocation = @"D:\Foo" },
        };
        var item1 = PermItem(_tempRoot) with { Group = DiskCleanupGroup.TempFiles };
        var item2 = PermItem(_tempRoot) with { Group = DiskCleanupGroupCompat.DevCache, Id = "dev1" };

        var updates = new List<DiskCleanupScanUpdate>();
        var progress = new SyncProgress<DiskCleanupScanUpdate>(u => { lock (updates) updates.Add(u); });
        var scanner = new DiskCleanupScanner(
            [new StubProvider(DiskCleanupGroup.TempFiles, [item1], TimeSpan.FromMilliseconds(80)),
             new StubProvider(DiskCleanupGroup.DevCache, [item2], TimeSpan.FromMilliseconds(10))],
            profileProvider: () => [_profile],
            installedAppsProvider: () => new InstalledAppsResult(apps, 0, 0, null),
            processProvider: () => new RunningProcessSnapshot([]),
            windowsDirectory: Path.Combine(_sandbox, "Win"),
            programDataDirectory: Path.Combine(_sandbox, "PD"),
            linkReader: _ => throw new InvalidOperationException("no links"),
            processRunner: new ProcessRunner(),
            safetyPolicyFactory: _ => Policy);

        var all = await scanner.ScanAsync(progress, CancellationToken.None, maxConcurrency: 2);
        Assert.Equal(2, all.Count);
        Assert.Equal(2, updates.Count);
        Assert.NotNull(scanner.LastClaimIndex);
    }

    private static class DiskCleanupGroupCompat { public static DiskCleanupGroup DevCache => DiskCleanupGroup.DevCache; }
}
