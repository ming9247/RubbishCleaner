using RubbishCleaner.Common.Logging;
using RubbishCleaner.Common.Win32;
using RubbishCleaner.Core.DiskCleanup.Backup;
using RubbishCleaner.Core.DiskCleanup.Tasks;

namespace RubbishCleaner.Core.DiskCleanup;

public sealed record DiskCleanupExecutionSummary(
    IReadOnlyList<DiskCleanupItemResult> Results,
    bool WasCancelled,
    string Message)
{
    public int SucceededCount => Results.Count(r => r.Success);
    public int FailedCount => Results.Count(r => !r.Success);
    public int SkippedFileCountTotal => Results.Sum(r => r.LockedOrSkippedFileCount);
    public long BytesFreedEstimateTotal => Results.Sum(r => r.BytesFreedEstimate);
    public long ActualFreeSpaceDeltaTotal => Results.Sum(r => r.ActualFreeSpaceDeltaBytes);
}

/// <summary>
/// 磁盘空间清理执行器：执行前逐项 TOCTOU 复核，CutoffUtc 在计划生成时固定，取消立即停止启动后续项。
/// 回收站移动只针对明确文件/明确残留目录，绝不把安装包失败反向扩成全目录永久删除。
/// </summary>
public sealed class DiskCleanupExecutor
{
    private readonly IProcessRunner _processRunner;
    private readonly Func<string, (bool Success, string Message)> _moveToRecycleBin;
    private readonly Func<RunningProcessSnapshot> _processSnapshotFactory;
    private readonly Func<UpdaterTaskManager> _taskManagerFactory;
    private readonly UpdaterTaskManager? _injectedTaskManager;

    public DiskCleanupExecutor(
        IProcessRunner? processRunner = null,
        Func<string, (bool Success, string Message)>? moveToRecycleBin = null,
        Func<RunningProcessSnapshot>? processSnapshotFactory = null,
        UpdaterTaskManager? taskManager = null,
        Func<TaskStateBackupStore>? taskBackupStoreFactory = null)
    {
        _processRunner = processRunner ?? new ProcessRunner();
        _moveToRecycleBin = moveToRecycleBin ?? (path =>
        {
            var r = RecycleBin.MoveToRecycleBin(path);
            return (r.Success, r.Message);
        });
        _processSnapshotFactory = processSnapshotFactory ?? (() => new RunningProcessSnapshotProvider().Capture());
        _taskManagerFactory = () => taskManager ?? new UpdaterTaskManager(_processRunner, backupStore: taskBackupStoreFactory?.Invoke());
        _injectedTaskManager = taskManager;
    }

    public Task<DiskCleanupExecutionSummary> ExecuteAsync(
        DiskCleanupPlan plan,
        DiskCleanupSafetyPolicy safetyPolicy,
        IProgress<DiskCleanupProgress>? progress = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(safetyPolicy);
        return Task.Run(() => Execute(plan, safetyPolicy, progress, ct), CancellationToken.None);
    }

    public DiskCleanupExecutionSummary Execute(
        DiskCleanupPlan plan,
        DiskCleanupSafetyPolicy safetyPolicy,
        IProgress<DiskCleanupProgress>? progress = null,
        CancellationToken ct = default)
    {
        var processes = SafeSnapshot();
        var results = new List<DiskCleanupItemResult>();
        var total = plan.Targets.Count;
        int index = 0;
        var cancelled = false;

        foreach (var target in plan.Targets)
        {
            if (ct.IsCancellationRequested)
            {
                cancelled = true;
                break;
            }

            index++;
            progress?.Report(new DiskCleanupProgress("正在清理", index - 1, total, target.DisplayName));

            var drivesBefore = CaptureFreeSpace(target);
            DiskCleanupItemResult itemResult;
            try
            {
                itemResult = ExecuteTargetCore(target, plan, safetyPolicy, processes, ct);
            }
            catch (OperationCanceledException)
            {
                itemResult = new DiskCleanupItemResult(target.Item.Id, false, 0, 0, 0, "已取消该项后续清理", null) { Cancelled = true };
                cancelled = true;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Log.Error($"磁盘清理项异常 {target.TargetPath}", ex);
                itemResult = new DiskCleanupItemResult(target.Item.Id, false, 0, 0, 0, $"清理异常：{ex.Message}", null);
            }

            var freeDelta = ComputeFreeDelta(drivesBefore, target);
            itemResult = itemResult with { ActualFreeSpaceDeltaBytes = freeDelta };
            results.Add(itemResult);

            Log.Info($"磁盘清理 PlanId={plan.PlanId} 项={target.DisplayName} 动作={target.ActionKind} 成功={itemResult.Success} " +
                     $"删文件={itemResult.DeletedFileCount} 估释放字节={itemResult.BytesFreedEstimate} 跳过={itemResult.LockedOrSkippedFileCount}");

            progress?.Report(new DiskCleanupProgress("已完成项", index, total, target.DisplayName));

            if (itemResult.Cancelled || ct.IsCancellationRequested)
            {
                cancelled = true;
                break;
            }
        }

        string message = cancelled
            ? $"已完成 {index}/{total} 项，用户取消了剩余项"
            : $"清理完成：成功 {results.Count(r => r.Success)} 项，未成功 {results.Count(r => !r.Success)} 项";

        return new DiskCleanupExecutionSummary(results, cancelled, message);
    }

    private DiskCleanupItemResult ExecuteTargetCore(
        DiskCleanupPlanTarget target,
        DiskCleanupPlan plan,
        DiskCleanupSafetyPolicy policy,
        RunningProcessSnapshot processes,
        CancellationToken ct)
    {
        var item = target.Item;
        switch (item.ActionKind)
        {
            case CleanupActionKind.PermanentDelete:
                return ExecutePermanent(target, policy, processes, ct, fallbackNote: null);

            case CleanupActionKind.OfficialCliClean:
            {
                var exe = item.OfficialCliExecutable;
                var args = item.OfficialCliArguments ?? [];
                if (string.IsNullOrWhiteSpace(exe))
                {
                    return ExecutePermanent(target, policy, processes, ct, "官方清理命令未配置，已按白名单规则直接清理缓存目录");
                }

                var run = _processRunner.Run(exe, args, TimeSpan.FromSeconds(60), ct);
                if (run.Success && !ct.IsCancellationRequested)
                {
                    return new DiskCleanupItemResult(
                        item.Id, true, item.TotalBytes, item.FileCount, 0,
                        $"已调用官方命令清理（{Path.GetFileName(exe)} {string.Join(' ', args)}）", null);
                }

                if (ct.IsCancellationRequested)
                {
                    return new DiskCleanupItemResult(item.Id, false, 0, 0, 0, "官方命令执行被取消", null) { Cancelled = true };
                }

                var why = run.TimedOut ? "官方命令执行超时" : $"官方命令返回非零退出码 {run.ExitCode}";
                return ExecutePermanent(target, policy, processes, ct, $"{why}，已降级为按白名单目录清理过期缓存");
            }

            case CleanupActionKind.RecycleBinMove:
                return ExecuteRecycleBin(target, policy, ct);

            case CleanupActionKind.DisableScheduledTask:
            {
                var rule = UpdaterTaskRules.BuiltIn.FirstOrDefault(r =>
                    string.Equals(r.TaskPathName, item.TargetPath, StringComparison.OrdinalIgnoreCase))
                    ?? new UpdaterTaskRule(item.ScheduledTaskRuleId ?? "custom-task", item.TargetPath, item.DisplayName, "", "");
                var manager = _injectedTaskManager ?? _taskManagerFactory();
                var res = manager.DisableTask(rule, ct);
                return new DiskCleanupItemResult(item.Id, res.Success, 0, 0, res.Success ? 0 : 1, res.Message, res.BackupPath);
            }

            default:
                return new DiskCleanupItemResult(item.Id, false, 0, 0, 0, "未知的清理动作类型", null);
        }
    }

    private DiskCleanupItemResult ExecutePermanent(
        DiskCleanupPlanTarget target,
        DiskCleanupSafetyPolicy policy,
        RunningProcessSnapshot processes,
        CancellationToken ct,
        string? fallbackNote)
    {
        var item = target.Item;
        var rootError = policy.CheckPermanentRoot(item.TargetPath);
        if (rootError is not null)
        {
            return new DiskCleanupItemResult(item.Id, false, 0, 0, 1, $"执行前安全复核未通过：{rootError}", null);
        }

        if (!Directory.Exists(item.TargetPath))
        {
            return new DiskCleanupItemResult(item.Id, true, 0, 0, 0, "目标目录已不存在（可能已被清理），无需处理", null);
        }

        var prefix = string.IsNullOrEmpty(fallbackNote) ? "" : fallbackNote + "。";

        if (item.ItemKind == DiskCleanupItemKind.FileSet)
        {
            var files = FileTreeOperations.EnumerateEligibleFiles(
                    item.TargetPath, target.CutoffUtc, item.FileExtensionFilter, processes, ct)
                .Take(50_000)
                .ToList();
            var summary = FileTreeOperations.DeleteSpecificFiles(files, item.TargetPath, policy, target.CutoffUtc, ct);
            return MakeFileResult(target, summary.BytesDeleted, summary.DeletedCount, summary.SkippedCount, summary.Cancelled,
                prefix + "按固定时间阈值删除了匹配后缀文件（仍须早于 CutoffUtc 才删除）");
        }

        var del = FileTreeOperations.DeleteDirectoryContents(
            item.TargetPath, target.CutoffUtc, policy, item.FileExtensionFilter, processes, ct);
        return MakeFileResult(target, del.BytesDeleted, del.DeletedCount, del.SkippedCount, del.Cancelled,
            prefix + "已清理过期临时/缓存文件并剪枝空子目录，锁定或刚修改的文件已保留");
    }

    private DiskCleanupItemResult MakeFileResult(DiskCleanupPlanTarget target, long bytes, int deleted, int skipped, bool cancelled, string detail)
    {
        var item = target.Item;
        return new DiskCleanupItemResult(
            item.Id,
            !cancelled && (deleted > 0 || skipped == 0),
            bytes,
            deleted,
            skipped,
            $"{detail}（删除 {deleted} 个文件{(skipped > 0 ? $"，跳过锁定/未过期 {skipped} 个" : "")}）",
            null)
        {
            Cancelled = cancelled,
        };
    }

    private DiskCleanupItemResult ExecuteRecycleBin(DiskCleanupPlanTarget target, DiskCleanupSafetyPolicy policy, CancellationToken ct)
    {
        var item = target.Item;

        // updater 安装包：只允许动 ExplicitPaths 里的 installer.exe 与 pending\ 下文件，绝不碰 updater 根目录或用户状态文件
        if (item.ItemKind == DiskCleanupItemKind.UpdaterPackageFiles || target.ExplicitPaths.Count > 0)
        {
            var root = Path.GetFullPath(item.TargetPath).TrimEnd(Path.DirectorySeparatorChar);
            if (IsReparse(root))
            {
                return new DiskCleanupItemResult(item.Id, false, 0, 0, 1, "执行前复核：updater 目录已变为重解析点，已拒绝移入回收站", null);
            }

            var candidates = target.ExplicitPaths.Count > 0 ? target.ExplicitPaths : item.SpecificFilePaths;
            long bytes = 0;
            int moved = 0, failedOrSkipped = 0;
            var problems = new List<string>();
            var movedPaths = new List<string>();

            foreach (var rawPath in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (ct.IsCancellationRequested)
                {
                    break;
                }

                string full;
                try { full = Path.GetFullPath(rawPath); }
                catch
                {
                    failedOrSkipped++;
                    problems.Add($"路径无法解析：{rawPath}");
                    continue;
                }

                if (!IsUpdaterPackageFileInsideRoot(full, root))
                {
                    failedOrSkipped++;
                    problems.Add($"拒绝非安装包文件或越界路径：{full}");
                    continue;
                }

                var check = policy.CheckRecycleBinTarget(full);
                if (check is not null)
                {
                    if (File.Exists(full)) failedOrSkipped++;
                    else { problems.Add("目标已被其它程序清理"); }
                    continue;
                }

                try
                {
                    var length = new FileInfo(full).Length;
                    var move = _moveToRecycleBin(full);
                    if (move.Success)
                    {
                        moved++;
                        bytes += length;
                        movedPaths.Add(full);
                    }
                    else
                    {
                        failedOrSkipped++;
                        problems.Add($"{Path.GetFileName(full)} 移入回收站失败：{move.Message}");
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    failedOrSkipped++;
                    problems.Add($"{Path.GetFileName(full)}：{ex.Message}");
                }
            }

            Log.Info($"回收站清理 PlanId 项={item.DisplayName} 文件数={movedPaths.Count}（逐文件明细最多抽样 50 条）：{string.Join("; ", movedPaths.Take(50))}");

            string msg = $"已将 {moved} 个安装包缓存文件移入回收站（约 {RubbishCleaner.Common.Formatting.ByteSize.Format(bytes)}，可还原；清空回收站后才真正释放空间）";
            if (failedOrSkipped > 0)
            {
                msg += $"；{failedOrSkipped} 个文件因被占用或安全复核未通过跳过（{string.Join("；", problems.Take(3))}）";
            }

            return new DiskCleanupItemResult(item.Id, moved > 0 || failedOrSkipped == 0, bytes, moved, failedOrSkipped, msg, null);
        }

        // 目录移入回收站：绝不用永久删兜底
        var targetCheck = policy.CheckRecycleBinTarget(item.TargetPath);
        if (targetCheck is not null)
        {
            return new DiskCleanupItemResult(item.Id, false, 0, 0, 1, $"执行前复核未通过，拒绝移入回收站：{targetCheck}（绝不会改为永久删除）", null);
        }

        var moveResult = _moveToRecycleBin(item.TargetPath);
        return new DiskCleanupItemResult(
            item.Id, moveResult.Success, moveResult.Success ? item.TotalBytes : 0, moveResult.Success ? 1 : 0, 0,
            moveResult.Success ? "已移入回收站（可在回收站还原）" : $"移入回收站失败：{moveResult.Message}（未执行任何永久删除）", null);
    }

    internal static bool IsUpdaterPackageFileInsideRoot(string fullPath, string rootFull)
    {
        if (!fullPath.StartsWith(rootFull + "\\", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var rel = fullPath[(rootFull.Length + 1)..];
        if (rel.Equals("installer.exe", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return rel.StartsWith("pending\\", StringComparison.OrdinalIgnoreCase)
               && rel.Length > "pending\\".Length;
    }

    private RunningProcessSnapshot SafeSnapshot()
    {
        try { return _processSnapshotFactory(); }
        catch { return new RunningProcessSnapshot([]); }
    }

    private static Dictionary<string, long?> CaptureFreeSpace(DiskCleanupPlanTarget target)
    {
        var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var path = target.Item.ActionKind == CleanupActionKind.DisableScheduledTask ? @"C:\" : target.TargetPath;
        var r = Path.GetPathRoot(path);
        if (!string.IsNullOrEmpty(r)) roots.Add(r);

        var result = new Dictionary<string, long?>(StringComparer.OrdinalIgnoreCase);
        foreach (var driveRoot in roots)
        {
            try { result[driveRoot] = new DriveInfo(driveRoot).AvailableFreeSpace; }
            catch { result[driveRoot] = null; }
        }
        return result;
    }

    private static long ComputeFreeDelta(Dictionary<string, long?> before, DiskCleanupPlanTarget target)
    {
        long delta = 0;
        foreach (var kv in CaptureFreeSpace(target))
        {
            if (before.TryGetValue(kv.Key, out var b) && b.HasValue && kv.Value.HasValue)
            {
                delta += kv.Value.Value - b.Value;
            }
        }
        return delta;
    }

    private static bool IsReparse(string dir)
    {
        try { return Directory.Exists(dir) && new DirectoryInfo(dir).Attributes.HasFlag(FileAttributes.ReparsePoint); }
        catch { return false; }
    }
}
