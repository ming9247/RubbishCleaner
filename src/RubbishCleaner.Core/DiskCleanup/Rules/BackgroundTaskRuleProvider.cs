using RubbishCleaner.Core.DiskCleanup.Tasks;

namespace RubbishCleaner.Core.DiskCleanup.Rules;

/// <summary>首期仅针对白名单任务（D8），默认不勾选，禁用可随时在「备份历史」恢复。</summary>
public sealed class BackgroundTaskRuleProvider : IDiskCleanupRuleProvider
{
    private readonly IReadOnlyList<UpdaterTaskRule> _rules;

    public BackgroundTaskRuleProvider(IReadOnlyList<UpdaterTaskRule>? rules = null)
    {
        _rules = rules ?? UpdaterTaskRules.BuiltIn;
    }

    public string RuleId => "background-task";
    public DiskCleanupGroup Group => DiskCleanupGroup.BackgroundTaskRule;

    public Task<IReadOnlyList<DiskCleanupItem>> ScanAsync(DiskCleanupScanContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        var manager = new UpdaterTaskManager(
            context.ProcessRunner,
            () => context.IsElevated,
            windowsDirectory: context.WindowsDir);

        var items = new List<DiskCleanupItem>();
        foreach (var rule in _rules)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var info = manager.Inspect(rule, cancellationToken);
            if (info is null || !info.IsRegistered)
            {
                continue;
            }

            string? blockReason = null;
            if (!info.IsEnabled)
            {
                blockReason = "该计划任务当前已处于禁用状态，无需重复操作";
            }
            else if (!context.IsElevated)
            {
                blockReason = "禁用此任务需要管理员权限，请重启提权后操作";
            }

            items.Add(new DiskCleanupItem(
                DiskCleanupItem.CreateId(RuleId, rule.TaskPathName),
                Group,
                "后台自动下载任务",
                info.IsEnabled ? rule.FriendlyName : $"{rule.FriendlyName}（已禁用）",
                rule.TaskPathName,
                DiskCleanupItemKind.ScheduledTaskDisable,
                CleanupActionKind.DisableScheduledTask,
                TotalBytes: 0,
                FileCount: 0,
                MinFileAge: TimeSpan.Zero,
                context.NowUtc,
                DefaultSelected: false,
                RequiresAdmin: true,
                BlockReason: blockReason,
                Evidence:
                [
                    $"任务路径：{rule.TaskPathName}",
                    $"触发计划：{info.TriggersSummary}",
                    string.IsNullOrWhiteSpace(info.Command) ? "执行命令：未在 XML 中找到 Command" : $"执行命令：{info.Command}",
                    rule.ReasonLabel,
                    rule.SideEffectNote + "；绝不删除任务定义。",
                ])
            {
                ScheduledTaskPathName = rule.TaskPathName,
                ScheduledTaskRuleId = rule.RuleId,
            });
        }

        return Task.FromResult<IReadOnlyList<DiskCleanupItem>>(items);
    }
}
