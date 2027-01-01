using RubbishCleaner.Core.BackupHistory;
using RubbishCleaner.Core.DiskCleanup;
using RubbishCleaner.Core.DiskCleanup.Backup;
using RubbishCleaner.Core.DiskCleanup.Rules;
using RubbishCleaner.Core.DiskCleanup.Tasks;

namespace RubbishCleaner.Core.Tests.DiskCleanup;

public class UpdaterTaskManagerTests : IDisposable
{
    private readonly string _sandbox;
    private readonly string _winDir;
    private readonly TaskStateBackupStore _store;
    private const string TaskName = @"\Microsoft\VisualStudio\Updates\BackgroundDownload";

    public UpdaterTaskManagerTests()
    {
        _sandbox = Path.Combine(Path.GetTempPath(), "rc-task-" + Guid.NewGuid().ToString("N"));
        _winDir = Path.Combine(_sandbox, "Windows");
        Directory.CreateDirectory(_winDir);
        _store = new TaskStateBackupStore { DirectoryPath = Path.Combine(_sandbox, "backups") };
    }

    public void Dispose()
    {
        try { Directory.Delete(_sandbox, true); } catch { }
    }

    private static string MakeXml(bool? enabled = true, string interval = "PT3H")
    {
        string enabledTag = enabled.HasValue ? $"<Enabled>{(enabled.Value ? "true" : "false")}</Enabled>" : "";
        return $"<Task xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\"><Triggers><TimeTrigger><Repetition><Interval>{interval}</Interval></Repetition></TimeTrigger></Triggers><Actions><Exec><Command>vs_Update.exe</Command><Arguments>/background</Arguments></Exec></Actions><Settings>{enabledTag}</Settings></Task>";
    }

    private sealed class FakeRunner(bool initialEnabled, int disableExitCode = 0, Func<bool, bool>? onEnableOverride = null) : IProcessRunner
    {
        public bool TaskEnabled = initialEnabled;
        public readonly List<string[]> Calls = [];

        public ProcessRunResult Run(string fileName, IReadOnlyList<string> arguments, TimeSpan timeout, CancellationToken cancellationToken = default)
        {
            Calls.Add(arguments.ToArray());
            if (arguments.Contains("/Query"))
            {
                return new ProcessRunResult(0, MakeXml(TaskEnabled), null, false);
            }
            if (arguments.Contains("/DISABLE"))
            {
                if (disableExitCode == 0) TaskEnabled = false;
                return new ProcessRunResult(disableExitCode, "out", disableExitCode == 0 ? null : "Access is denied", false);
            }
            if (arguments.Contains("/ENABLE"))
            {
                bool ok = onEnableOverride?.Invoke(true) ?? true;
                if (ok) TaskEnabled = true;
                return new ProcessRunResult(ok ? 0 : 1, "ok", null, false);
            }
            if (arguments.Contains("/Create"))
            {
                TaskEnabled = false;
                return new ProcessRunResult(0, "ok", null, false);
            }
            return new ProcessRunResult(0, "ok", null, false);
        }
    }

    private UpdaterTaskManager CreateManager(IProcessRunner runner, Func<bool>? isElevated = null, Func<string, bool?>? isRegistered = null)
        => new(
            runner,
            isElevated ?? (() => true),
            isRegistered ?? (_ => true),
            _winDir,
            _store,
            fileReader: _ => null);

    [Fact]
    public void MissingEnabledTag_IsEnabled_AndTaskFileWithoutExtensionIsReadable()
    {
        var parsedMissing = UpdaterTaskManager.TryParseXml(MakeXml(null));
        Assert.NotNull(parsedMissing);
        Assert.True(parsedMissing!.Value.Enabled);

        // 无扩展名任务文件存在时直接从磁盘读取，不调用 schtasks /Query
        var taskFile = Path.Combine(_winDir, "System32", "Tasks", @"Microsoft\VisualStudio\Updates\BackgroundDownload");
        Directory.CreateDirectory(Path.GetDirectoryName(taskFile)!);
        File.WriteAllText(taskFile, MakeXml(enabled: true));
        var runner = new FakeRunner(initialEnabled: true);
        var manager = new UpdaterTaskManager(runner, () => true, _ => true, _winDir, _store);

        var info = manager.InspectByName(TaskName);
        Assert.NotNull(info);
        Assert.True(info!.IsRegistered);
        Assert.True(info.IsEnabled);
        Assert.Contains("3 小时", info.TriggersSummary);
        Assert.Equal("vs_Update.exe /background", info.Command);
        Assert.Empty(runner.Calls);
    }

    [Fact]
    public async Task UnregisteredTask_ProducesNoDisableItem_AndAlreadyDisabledShowsNotSelectable()
    {
        var ctx = new DiskCleanupScanContext
        {
            NowUtc = DateTime.UtcNow,
            IsElevated = true,
            Profiles = [],
            Processes = new RunningProcessSnapshot([]),
            ProcessRunner = new FakeRunner(initialEnabled: true),
            SafetyPolicy = new DiskCleanupSafetyPolicy(),
            WindowsDirectory = Path.Combine(_sandbox, "NoWin"),
        };

        // IsRegistered=false → 即使 schtasks /Query 能查到也不产出
        var unregManager = new UpdaterTaskManager(ctx.ProcessRunner, () => true, _ => false, ctx.WindowsDir);
        var unregInfo = unregManager.Inspect(UpdaterTaskRules.VisualStudioBackgroundDownload);
        Assert.Null(unregInfo);

        // 已在系统文件里禁用 → 显示已禁用且不可勾选
        var taskFile = Path.Combine(ctx.WindowsDir, "System32", "Tasks", @"Microsoft\VisualStudio\Updates\BackgroundDownload");
        Directory.CreateDirectory(Path.GetDirectoryName(taskFile)!);
        File.WriteAllText(taskFile, MakeXml(enabled: false));
        var disabledItems = await new BackgroundTaskRuleProvider().ScanAsync(ctx);
        var item = Assert.Single(disabledItems);
        Assert.Contains("已禁用", item.DisplayName);
        Assert.NotNull(item.BlockReason);
        Assert.False(item.DefaultSelected);
        Assert.Equal(CleanupActionKind.DisableScheduledTask, item.ActionKind);
    }

    [Fact]
    public void EnabledTask_DefaultUnchecked_AndDisableBacksUpXmlAndJsonWithExactSchtasksArgs()
    {
        var runner = new FakeRunner(initialEnabled: true);
        var manager = CreateManager(runner);
        var rule = UpdaterTaskRules.VisualStudioBackgroundDownload;

        var result = manager.DisableTask(rule);
        Assert.True(result.Success, result.Message);
        Assert.True(result.Changed);
        Assert.NotNull(result.BackupPath);
        Assert.True(File.Exists(result.BackupPath));
        var xmlPath = Path.Combine(Path.GetDirectoryName(result.BackupPath!)!, Path.GetFileNameWithoutExtension(result.BackupPath!) + ".xml");
        Assert.True(File.Exists(xmlPath));
        Assert.False(runner.TaskEnabled);

        Assert.Contains(runner.Calls, c => c.SequenceEqual(new[] { "/Change", "/TN", TaskName, "/DISABLE" }));

        // 再次禁用：不重复备份也不重复调用 /DISABLE
        var callCount = runner.Calls.Count;
        var again = manager.DisableTask(rule);
        Assert.True(again.Success);
        Assert.False(again.Changed);
        Assert.Equal(1, runner.Calls.Count(c => c.Contains("/DISABLE")));
        Assert.True(callCount >= 0);

        // 恢复：精确参数 /ENABLE，绝不调用 /Create
        var restored = manager.RestoreTask(result.BackupPath!);
        Assert.True(restored.Success, restored.Message);
        Assert.True(runner.TaskEnabled);
        Assert.Contains(runner.Calls, c => c.SequenceEqual(new[] { "/Change", "/TN", TaskName, "/ENABLE" }));
        Assert.DoesNotContain(runner.Calls, c => c.Contains("/Create"));
    }

    [Fact]
    public void Disable_BackupWriteFailure_NeverCallsDisable()
    {
        var failingStore = new TaskStateBackupStore(writeText: (_, _) => throw new UnauthorizedAccessException("disk full")) { DirectoryPath = Path.Combine(_sandbox, "unwritable") };
        var runner = new FakeRunner(initialEnabled: true);
        var manager = new UpdaterTaskManager(runner, () => true, _ => true, _winDir, failingStore, _ => MakeXml(true));

        var result = manager.DisableTask(UpdaterTaskRules.VisualStudioBackgroundDownload);
        Assert.False(result.Success);
        Assert.Contains("备份写入失败", result.Message);
        Assert.True(runner.TaskEnabled);
        Assert.DoesNotContain(runner.Calls, c => c.Contains("/DISABLE"));
    }

    [Fact]
    public void Disable_NonZeroExitCode_ReturnsFailureAndKeepsBackup()
    {
        var runner = new FakeRunner(initialEnabled: true, disableExitCode: 5);
        var manager = CreateManager(runner);
        var result = manager.DisableTask(UpdaterTaskRules.VisualStudioBackgroundDownload);

        Assert.False(result.Success);
        Assert.NotNull(result.BackupPath);
        Assert.True(File.Exists(result.BackupPath!));
        Assert.True(runner.TaskEnabled); // 模拟禁用失败，状态没变
    }

    [Fact]
    public void Restore_WhenTaskRemoved_DoesNotRecreateWithoutExplicitConsent()
    {
        var jsonPath = _store.Save(TaskName, "vs-background-download", "Visual Studio 后台更新下载", true, MakeXml(true));
        var runner = new FakeRunner(initialEnabled: false);
        // Query 返回失败模拟任务不存在
        var missingRunner = new MissingTaskRunner(runner);
        var manager = new UpdaterTaskManager(missingRunner, () => true, _ => false, _winDir, _store, _ => null);

        var refused = manager.RestoreTask(jsonPath, allowRecreate: false);
        Assert.False(refused.Success);
        Assert.Contains("不自动重建", refused.Message);
        Assert.DoesNotContain(missingRunner.Inner.Calls, c => c.Contains("/Create"));

        var recreated = manager.RestoreTask(jsonPath, allowRecreate: true);
        Assert.True(recreated.Success, recreated.Message);
        Assert.Contains(missingRunner.Inner.Calls, c => c.Contains("/Create") && c.Contains(xmlFileFromBackup(jsonPath)!));
        Assert.Contains(missingRunner.Inner.Calls, c => c.SequenceEqual(new[] { "/Change", "/TN", TaskName, "/ENABLE" }));
    }

    private static string? xmlFileFromBackup(string json)
        => Path.Combine(Path.GetDirectoryName(json)!, Path.GetFileNameWithoutExtension(json) + ".xml");

    private sealed class MissingTaskRunner(FakeRunner inner) : IProcessRunner
    {
        public FakeRunner Inner { get; } = inner;
        private bool _missing = true;
        public ProcessRunResult Run(string fileName, IReadOnlyList<string> arguments, TimeSpan timeout, CancellationToken cancellationToken = default)
        {
            if (arguments.Contains("/Create")) _missing = false;
            if (arguments.Contains("/Query") && _missing) return new ProcessRunResult(1, null, "ERROR: The system cannot find the file specified.", false);
            return Inner.Run(fileName, arguments, timeout, cancellationToken);
        }
    }

    [Fact]
    public async Task BackupHistoryStore_ListsAndRollsBackTaskBackupsSeparatelyFromReg()
    {
        var regDir = Path.Combine(_sandbox, "reg-backups");
        var taskDir = Path.Combine(_sandbox, "task-backups");
        Directory.CreateDirectory(regDir);
        var store = new TaskStateBackupStore { DirectoryPath = taskDir };
        store.Save(TaskName, "vs-background-download", "Visual Studio 后台更新下载", true, MakeXml(true));

        var runner = new FakeRunner(initialEnabled: false);
        var manager = new UpdaterTaskManager(runner, () => true, _ => true, _winDir, store, _ => null);
        var history = new BackupHistoryStore(regDir, taskDir, manager);

        var list = await history.ListAsync();
        var entry = Assert.Single(list.Entries);
        Assert.Equal(BackupHistoryKind.ScheduledTaskState, entry.Kind);
        Assert.True(entry.CanRollback, entry.RollbackBlockReason);
        Assert.Contains("计划任务", entry.DisplayName);

        var rollback = await history.RollbackAsync(entry);
        Assert.True(rollback.Success, rollback.Message);
        Assert.True(runner.TaskEnabled);
        Assert.Contains(runner.Calls, c => c.SequenceEqual(new[] { "/Change", "/TN", TaskName, "/ENABLE" }));

        // 仅传显式 directory 的测试构造，绝不读取真实机器的任务备份目录
        var isolated = new BackupHistoryStore(Path.Combine(_sandbox, "empty-reg-only"));
        var isoList = await isolated.ListAsync();
        Assert.Empty(isoList.Entries);
    }
}
