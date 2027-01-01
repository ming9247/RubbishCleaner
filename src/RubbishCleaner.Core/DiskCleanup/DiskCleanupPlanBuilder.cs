namespace RubbishCleaner.Core.DiskCleanup;

public sealed class DiskCleanupPlanBuilder
{
    /// <summary>
    /// 根据当前勾选项生成执行计划：PlannedAtUtc 只取一次，所有目标共享 CutoffUtc = PlannedAtUtc - MinFileAge。
    /// BlockReason 非空或未勾选的项绝不进入 Targets。
    /// </summary>
    public DiskCleanupPlan BuildPlan(IEnumerable<DiskCleanupItem> items, ISet<string> selectedIds, DateTime? nowUtc = null)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(selectedIds);

        var plannedAt = nowUtc ?? DateTime.UtcNow;
        if (plannedAt.Kind == DateTimeKind.Local)
        {
            plannedAt = plannedAt.ToUniversalTime();
        }
        else if (plannedAt.Kind == DateTimeKind.Unspecified)
        {
            plannedAt = DateTime.SpecifyKind(plannedAt, DateTimeKind.Utc);
        }

        var targets = new List<DiskCleanupPlanTarget>();
        var skipped = new List<SkippedCleanupItem>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var item in items)
        {
            if (!selectedIds.Contains(item.Id) || !seen.Add(item.Id))
            {
                continue;
            }

            if (item.BlockReason is not null || !item.CanSelect)
            {
                skipped.Add(new SkippedCleanupItem(item.Id, item.DisplayName, item.BlockReason ?? "该项不可选择"));
                continue;
            }

            var cutoff = plannedAt - item.MinFileAge;
            var explicitPaths = item.SpecificFilePaths?.Count > 0 ? item.SpecificFilePaths.ToList() : [];
            targets.Add(new DiskCleanupPlanTarget(item, cutoff, explicitPaths));
        }

        return new DiskCleanupPlan
        {
            PlanId = Guid.NewGuid(),
            PlannedAtUtc = plannedAt,
            Targets = targets,
            Skipped = skipped,
        };
    }
}
