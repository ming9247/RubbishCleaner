using RubbishCleaner.Core.BackupHistory;
using RubbishCleaner.Core.DiskCleanup;
using RubbishCleaner.Core.DiskCleanup.Backup;
using RubbishCleaner.Core.DiskCleanup.Claims;
using RubbishCleaner.Core.DiskCleanup.Rules;
using RubbishCleaner.Core.DiskCleanup.Tasks;
using RubbishCleaner.Core.Leftover;
using RubbishCleaner.Core.Models;
using RubbishCleaner.Core.Uninstall;

namespace RubbishCleaner.DiskCleanupE2E;

/// <summary>
/// 磁盘空间清理沙盒端到端探针：
/// 真实跑规则扫描 → 计划生成（固定 cutoff）→ 执行器执行（真实文件删除 / 假回收站 / 假 schtasks）→ 备份历史恢复。
/// 所有文件根目录必须位于调用方传入的独立沙盒（目录名以 rc-e2e- 开头），绝不触碰真实 Windows、真实 Temp 或真实计划任务。
/// </summary>
internal static class Program
{
    private static readonly List<string> Failures = [];

    private static async Task<int> Main(string[] args)
    {
        string? sandboxArg = null;
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (args[i].Equals("--sandbox", StringComparison.OrdinalIgnoreCase))
            {
                sandboxArg = args[i + 1];
            }
        }

        if (string.IsNullOrWhiteSpace(sandboxArg))
        {
            Console.Error.WriteLine("用法：RubbishCleaner.DiskCleanupE2E --sandbox <以 rc-e2e- 开头的独立沙盒目录>");
            return 2;
        }

        var sandbox = Path.GetFullPath(sandboxArg);
        var leaf = Path.GetFileName(sandbox.TrimEnd(Path.DirectorySeparatorChar));
        var tempRootFull = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;

        if (!leaf.StartsWith("rc-e2e-", StringComparison.OrdinalIgnoreCase)
            || !sandbox.StartsWith(tempRootFull, StringComparison.OrdinalIgnoreCase)
            || sandbox.TrimEnd(Path.DirectorySeparatorChar).Equals(tempRootFull.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
        {
            Console.Error.WriteLine($"拒绝运行：沙盒目录必须位于系统临时目录下且目录名以 rc-e2e- 开头，当前为 {sandbox}");
            return 2;
        }

        try
        {
            Directory.CreateDirectory(sandbox);
            Console.WriteLine($"沙盒根目录：{sandbox}");

            await ScenarioTempExecutor(sandbox).ConfigureAwait(false);
            await ScenarioUpdaterVsLeftoverMutualExclusion(sandbox).ConfigureAwait(false);
            await ScenarioTaskDisableBackupRestore(sandbox).ConfigureAwait(false);

            Console.WriteLine(new string('=', 78));
            if (Failures.Count == 0)
            {
                Console.WriteLine("全部磁盘清理沙盒 E2E 场景通过。");
                return 0;
            }

            Console.WriteLine($"失败 {Failures.Count} 项：");
            foreach (var f in Failures)
            {
                Console.WriteLine("  [FAIL] " + f);
            }
            return 1;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("E2E 未处理异常：" + ex);
            return 1;
        }
        finally
        {
            try
            {
                if (Directory.Exists(sandbox) && Path.GetFileName(sandbox).StartsWith("rc-e2e-", StringComparison.OrdinalIgnoreCase))
                {
                    Directory.Delete(sandbox, true);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"沙盒自清理提示：{ex.Message}");
            }
        }
    }

    private static void Check(bool condition, string what)
    {
        Console.WriteLine((condition ? "  [OK] " : "  [FAIL] ") + what);
        if (!condition)
        {
            Failures.Add(what);
        }
    }

    private static string WriteFile(string path, int bytes, DateTime writeUtc)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[bytes]);
        File.SetLastWriteTimeUtc(path, writeUtc);
        return path;
    }

    private static async Task ScenarioTempExecutor(string sandbox)
    {
        Console.WriteLine();
        Console.WriteLine("== 场景 1：用户 Temp 规则 → 固定 cutoff 计划 → 真实执行器（防 mtime 误删/锁文件/重解析点/新文件） ==");
        var now = DateTime.UtcNow;
        var profile = new UserProfileContext("tester", Path.Combine(sandbox, "Users", "tester"));
        var tempDir = Path.Combine(profile.LocalAppData, "Temp");
        var windowsDir = Path.Combine(sandbox, "Windows");
        var pdDir = Path.Combine(sandbox, "ProgramData");

        var oldFile = WriteFile(Path.Combine(tempDir, "old.bin"), 4096, now.AddDays(-3));
        var freshFile = WriteFile(Path.Combine(tempDir, "fresh.bin"), 4096, now.AddMinutes(-5));

        // 父目录 mtime 很旧，但里面有刚写入的新文件（本次 qoder-cli-cn 事故原型）
        var parentOldDir = Path.Combine(tempDir, "old-parent-with-fresh-child");
        var freshChild = WriteFile(Path.Combine(parentOldDir, "child-just-written.tmp"), 4096, now.AddMinutes(-1));
        Directory.SetLastWriteTimeUtc(parentOldDir, now.AddDays(-7));

        var subAOld = WriteFile(Path.Combine(tempDir, "subdirA", "a1.tmp"), 2048, now.AddDays(-4));
        var subBOld = WriteFile(Path.Combine(tempDir, "subdirB", "b1.tmp"), 2048, now.AddDays(-4));
        var subBNew = WriteFile(Path.Combine(tempDir, "subdirB", "b2-new.tmp"), 2048, now.AddMinutes(-2));

        var lockedDir = Path.Combine(tempDir, "locked-case");
        var lockedFile = WriteFile(Path.Combine(lockedDir, "locked.tmp"), 1024, now.AddDays(-3));

        var sentinelDir = Path.Combine(sandbox, "ExternalSentinel");
        var sentinelFile = WriteFile(Path.Combine(sentinelDir, "keep-me.txt"), 4096, now.AddDays(-10));
        var junctionPath = Path.Combine(tempDir, "junction-to-external");
        var junctionCreated = TryCreateJunction(junctionPath, sentinelDir);

        using var lockStream = new FileStream(lockedFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        var policy = new DiskCleanupSafetyPolicy(
            additionalAllowedRoots: [tempDir],
            profiles: [profile],
            windowsDirectory: windowsDir,
            programDataDirectory: pdDir);

        var scanner = new DiskCleanupScanner(
            providers: [new TempRuleProvider()],
            profileProvider: () => [profile],
            installedAppsProvider: () => new InstalledAppsResult([], 0, 0, null),
            processProvider: () => new RunningProcessSnapshot([]),
            windowsDirectory: windowsDir,
            programDataDirectory: pdDir,
            linkReader: _ => throw new InvalidOperationException("E2E 无快捷方式"),
            processRunner: new FakeTaskRunner(),
            safetyPolicyFactory: _ => policy);

        var items = await scanner.ScanAsync().ConfigureAwait(false);
        var userTempItem = items.SingleOrDefault(i => string.Equals(i.TargetPath, tempDir, StringComparison.OrdinalIgnoreCase));
        Check(userTempItem is not null, "Temp 规则在沙盒用户 Temp 找到清理项");
        if (userTempItem is null)
        {
            return;
        }

        Check(userTempItem.CanSelect && userTempItem.ActionKind == CleanupActionKind.PermanentDelete, "沙盒用户 Temp 项可勾选且动作是彻底清理");
        Check(items.All(i => i.TargetPath.StartsWith(sandbox + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)),
            "扫描结果所有目标路径都严格位于沙盒内（绝不包含真实 Temp）");

        var selected = new HashSet<string> { userTempItem.Id };
        var plan = new DiskCleanupPlanBuilder().BuildPlan([userTempItem], selected, now);

        // 计划生成后再放一个晚于 cutoff 的新文件
        var afterPlanFile = WriteFile(Path.Combine(tempDir, "created-after-plan.tmp"), 512, now.AddMinutes(1));

        var executor = new DiskCleanupExecutor(processSnapshotFactory: () => new RunningProcessSnapshot([]));
        var summary = await executor.ExecuteAsync(plan, policy).ConfigureAwait(false);

        Check(!summary.WasCancelled && summary.Results.Count == 1, "执行器完成 1 个计划目标且未被取消");
        var r = summary.Results[0];
        Check(r.LockedOrSkippedFileCount >= 1, $"锁定文件被跳过并计数（LockedOrSkippedFileCount={r.LockedOrSkippedFileCount}）");
        Check(!File.Exists(oldFile), "早于 cutoff 的旧文件已删除");
        Check(!File.Exists(subAOld) && !Directory.Exists(Path.Combine(tempDir, "subdirA")), "全旧文件子目录 A 文件删除且空目录被剪枝");
        Check(File.Exists(freshFile) && File.Exists(freshChild) && File.Exists(subBNew) && File.Exists(afterPlanFile), "新文件与 cutoff 后新建文件全部保留");
        Check(Directory.Exists(parentOldDir), "父目录 mtime 虽旧但含新文件 → 父目录未被删除");
        Check(Directory.Exists(Path.Combine(tempDir, "subdirB")) && !File.Exists(subBOld), "子目录 B 旧删新留、目录保留");
        Check(File.Exists(lockedFile), "被进程锁定的文件未被删除");
        Check(Directory.Exists(tempDir), "Temp 根目录本身保留");
        if (junctionCreated)
        {
            Check(File.Exists(sentinelFile), "重解析点指向的外部哨兵目录文件零损失");
            try { Directory.Delete(junctionPath, false); } catch { }
        }
    }

    private static async Task ScenarioUpdaterVsLeftoverMutualExclusion(string sandbox)
    {
        Console.WriteLine();
        Console.WriteLine("== 场景 2：在装 updater 安装包（磁盘空间）vs 孤儿 updater（卸载残留）互斥 + 回收站失败不反向永久删 ==");
        var now = DateTime.UtcNow;
        var profile = new UserProfileContext("tester", Path.Combine(sandbox, "Users", "tester"));
        var localAppData = profile.LocalAppData;
        Directory.CreateDirectory(localAppData);
        var installDir = Path.Combine(sandbox, "Apps", "foo");
        Directory.CreateDirectory(installDir);

        var app = new InstalledApp
        {
            Id = "test:foo",
            DisplayName = "Foo",
            RegistryPath = @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Foo",
            UninstallCommand = Path.Combine(installDir, "uninst.exe"),
            InstallLocation = installDir,
        };

        var installedUpdater = Path.Combine(localAppData, "foo-updater");
        var installerExe = WriteFile(Path.Combine(installedUpdater, "installer.exe"), 5000, now.AddDays(-8));
        var pendingMsi = WriteFile(Path.Combine(installedUpdater, "pending", "pkg.msi"), 3000, now.AddDays(-8));
        var settingsJson = WriteFile(Path.Combine(installedUpdater, "settings.json"), 200, now.AddDays(-8));

        var orphanUpdater = Path.Combine(localAppData, "xyz_uninstalled_client-updater");
        WriteFile(Path.Combine(orphanUpdater, "installer.exe"), 4096, now.AddDays(-9));
        WriteFile(Path.Combine(orphanUpdater, "settings.json"), 100, now.AddDays(-9));

        var claimIndex = InstalledAppClaimIndex.Build(
            [app],
            additionalClaimPaths: null,
            shortcutDirectories: [],
            scanDefaultShortcuts: false,
            processes: new RunningProcessSnapshot([]),
            linkReader: _ => throw new InvalidOperationException("no links"));

        var policy = new DiskCleanupSafetyPolicy(profiles: [profile], windowsDirectory: Path.Combine(sandbox, "Win"), programDataDirectory: Path.Combine(sandbox, "PD"));
        var runner = new FakeTaskRunner();
        var ctx = new DiskCleanupScanContext
        {
            NowUtc = now,
            IsElevated = false,
            Profiles = [profile],
            Processes = new RunningProcessSnapshot([]),
            SafetyPolicy = policy,
            ProcessRunner = runner,
            WindowsDirectory = Path.Combine(sandbox, "Win"),
            ProgramDataDirectory = Path.Combine(sandbox, "PD"),
            ClaimIndex = claimIndex,
        };

        var updaterItems = await new UpdaterCacheRuleProvider().ScanAsync(ctx).ConfigureAwait(false);
        var cacheItem = updaterItems.SingleOrDefault(i => i.TargetPath.Equals(installedUpdater, StringComparison.OrdinalIgnoreCase));
        Check(cacheItem is not null, "在装软件 foo-updater 归入「磁盘空间 → 软件更新安装包缓存」");
        Check(updaterItems.All(i => !i.TargetPath.Contains("xyz_uninstalled_client", StringComparison.OrdinalIgnoreCase)),
            "孤儿 xyz_uninstalled_client-updater 不出现在「磁盘空间」子页");
        if (cacheItem is null)
        {
            return;
        }

        Check(cacheItem.ActionKind == CleanupActionKind.RecycleBinMove, "updater 安装包动作是移入回收站（非永久删）");
        Check(cacheItem.SpecificFilePaths.Contains(installerExe) && cacheItem.SpecificFilePaths.Contains(pendingMsi)
              && !cacheItem.SpecificFilePaths.Contains(settingsJson), "SpecificFilePaths 只含 installer.exe 与 pending 文件，不含 settings.json");

        var moved = new List<string>();
        var exec = new DiskCleanupExecutor(
            moveToRecycleBin: p => { moved.Add(p); return (true, "fake recycle ok"); },
            processSnapshotFactory: () => new RunningProcessSnapshot([]));
        var plan = new DiskCleanupPlanBuilder().BuildPlan([cacheItem], new HashSet<string> { cacheItem.Id });
        var summary = await exec.ExecuteAsync(plan, policy).ConfigureAwait(false);

        Check(summary.Results.Single().Success && moved.Count == 2, $"假回收站收到且只收到 2 个安装包文件（实际 {moved.Count} 个）");
        Check(File.Exists(settingsJson) && Directory.Exists(installedUpdater), "settings.json 与 updater 目录本体均未被删除或移动");

        var failExec = new DiskCleanupExecutor(
            moveToRecycleBin: _ => (false, "模拟回收站故障"),
            processSnapshotFactory: () => new RunningProcessSnapshot([]));
        var failSummary = await failExec.ExecuteAsync(plan, policy).ConfigureAwait(false);
        Check(!failSummary.Results.Single().Success && File.Exists(installerExe), "回收站失败时不反向永久删 installer.exe");

        var orphanScanRoot = Path.Combine(sandbox, "LeftoverRoot");
        Directory.CreateDirectory(orphanScanRoot);
        var leftoverScanner = new LeftoverScanner();
        var leftoverResult = await leftoverScanner.ScanAsync(new LeftoverScanOptions
        {
            Roots = [orphanScanRoot],
            InstalledApps = [app],
            StartupProfiles = [],
            AdditionalClaimPaths = [],
            ExcludedPaths = [],
            ClaimIndex = claimIndex,
            IncludeUpdaterLeftovers = true,
            UpdaterLocalAppDataRoots = [localAppData],
            MeasureSize = true,
        }).ConfigureAwait(false);

        var leftoverPaths = leftoverResult.Items.Select(i => i.DirectoryPath).ToList();
        Check(leftoverPaths.Contains(orphanUpdater, StringComparer.OrdinalIgnoreCase), "孤儿 updater 出现在「卸载残留」子页数据源");
        Check(!leftoverPaths.Contains(installedUpdater, StringComparer.OrdinalIgnoreCase), "在装 updater 绝不出现在「卸载残留」子页");
        Check(!leftoverPaths.Any(p => cacheItem.TargetPath.StartsWith(p, StringComparison.OrdinalIgnoreCase)
                                      || p.StartsWith(cacheItem.TargetPath + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)),
            "两子页目标路径零重叠（互斥硬指标）");
    }

    private static async Task ScenarioTaskDisableBackupRestore(string sandbox)
    {
        Console.WriteLine();
        Console.WriteLine("== 场景 3：白名单后台下载计划任务禁用 → XML/JSON 备份 → 备份历史恢复（全程 Fake schtasks） ==");
        var runner = new FakeTaskRunner();
        var windowsDir = Path.Combine(sandbox, "WinTask");
        var taskBackupDir = Path.Combine(sandbox, "task-backups");
        var store = new TaskStateBackupStore { DirectoryPath = taskBackupDir };
        var mgr = new UpdaterTaskManager(runner, () => true, _ => true, windowsDir, store, fileReader: _ => null);
        var policy = new DiskCleanupSafetyPolicy(windowsDirectory: windowsDir, programDataDirectory: Path.Combine(sandbox, "PDTask"));

        var ruleProvider = new BackgroundTaskRuleProvider();
        var ctx = new DiskCleanupScanContext
        {
            NowUtc = DateTime.UtcNow,
            IsElevated = true,
            Profiles = [],
            Processes = new RunningProcessSnapshot([]),
            SafetyPolicy = policy,
            ProcessRunner = runner,
            WindowsDirectory = windowsDir,
        };

        var taskItems = await ruleProvider.ScanAsync(ctx).ConfigureAwait(false);
        var taskItem = taskItems.SingleOrDefault(i => i.TargetPath == UpdaterTaskRules.VisualStudioBackgroundDownload.TaskPathName);
        Check(taskItem is not null, "默认启用的 BackgroundDownload 在白名单规则中检出");
        if (taskItem is null)
        {
            return;
        }

        Check(!taskItem.DefaultSelected && taskItem.BlockReason is null, "计划任务默认不勾选，且启用状态下可勾选");

        var exec = new DiskCleanupExecutor(taskManager: mgr, processSnapshotFactory: () => new RunningProcessSnapshot([]));
        var plan = new DiskCleanupPlanBuilder().BuildPlan([taskItem], new HashSet<string> { taskItem.Id });
        var summary = await exec.ExecuteAsync(plan, policy).ConfigureAwait(false);
        var res = summary.Results.Single();

        Check(res.Success && !runner.Enabled, "执行器成功禁用任务（Fake schtasks /DISABLE）");
        Check(res.BackupPath is not null && File.Exists(res.BackupPath), "禁用前已生成 JSON 状态备份文件");
        Check(Directory.EnumerateFiles(taskBackupDir, "*.xml").Any(), "禁用前已导出原始任务 XML 备份");

        var afterDisable = await ruleProvider.ScanAsync(ctx).ConfigureAwait(false);
        var disabledItem = afterDisable.SingleOrDefault();
        Check(disabledItem is not null && !disabledItem.DefaultSelected && disabledItem.BlockReason is { Length: > 0 } br && br.Contains("已处于禁用状态"),
            "已禁用状态再次扫描显示「已禁用」且不再默认勾选（D7/用户机器背景要求）");

        var regBackupDir = Path.Combine(sandbox, "reg-backups");
        var history = new BackupHistoryStore(regBackupDir, taskBackupDir, mgr);
        var listResult = await history.ListAsync().ConfigureAwait(false);
        var entry = listResult.Entries.FirstOrDefault(e => e.Kind == BackupHistoryKind.ScheduledTaskState);
        Check(entry is not null, "备份历史列表合并显示计划任务状态备份");

        if (entry is not null)
        {
            var rollback = await history.RollbackAsync(entry).ConfigureAwait(false);
            Check(rollback.Success && runner.Enabled, "备份历史回滚通过 /ENABLE 恢复任务启用状态");
        }

        Check(!runner.Calls.Any(c => c.Contains("/Delete", StringComparison.OrdinalIgnoreCase)), "全过程从未调用 schtasks /Delete 删除任务定义");
    }

    private static bool TryCreateJunction(string linkPath, string targetDir)
    {
        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{linkPath}\" \"{targetDir}\"")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            using var proc = System.Diagnostics.Process.Start(psi);
            proc?.WaitForExit(5000);
            return Directory.Exists(linkPath);
        }
        catch
        {
            return false;
        }
    }

    private sealed class FakeTaskRunner : IProcessRunner
    {
        public bool Enabled { get; private set; } = true;
        public List<string> Calls { get; } = [];

        public ProcessRunResult Run(string fileName, IReadOnlyList<string> arguments, TimeSpan timeout, CancellationToken cancellationToken = default)
        {
            Calls.Add(string.Join(" ", arguments));
            if (arguments.Contains("/DISABLE", StringComparer.OrdinalIgnoreCase))
            {
                Enabled = false;
                return new ProcessRunResult(0, "SUCCESS", null, false);
            }
            if (arguments.Contains("/ENABLE", StringComparer.OrdinalIgnoreCase))
            {
                Enabled = true;
                return new ProcessRunResult(0, "SUCCESS", null, false);
            }
            if (arguments.Contains("/Query", StringComparer.OrdinalIgnoreCase))
            {
                var en = Enabled ? "true" : "false";
                return new ProcessRunResult(0, $"<Task><Settings><Enabled>{en}</Enabled></Settings><Triggers /></Task>", null, false);
            }
            return new ProcessRunResult(0, "OK", null, false);
        }
    }
}
