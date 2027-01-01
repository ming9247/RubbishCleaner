using System.Security.Cryptography;
using System.Text;

namespace RubbishCleaner.Core.DiskCleanup;

/// <summary>「磁盘空间」子页的清理分组。卸载目录残留不在其中（归「卸载残留」子页单一数据源）。</summary>
public enum DiskCleanupGroup
{
    TempFiles,
    CrashAndErrorReports,
    WindowsUpdateCache,
    BrowserCache,
    DevCache,
    UpdaterPackageCache,
    BackgroundTaskRule,
}

public enum DiskCleanupItemKind
{
    FileSet,
    DirectoryContents,
    UpdaterPackageFiles,
    ScheduledTaskDisable,
}

public enum CleanupActionKind
{
    PermanentDelete,
    OfficialCliClean,
    RecycleBinMove,
    DisableScheduledTask,
}

/// <summary>一条磁盘空间清理项（Core 纯净模型，不含 UI 勾选状态）。</summary>
public sealed record DiskCleanupItem(
    string Id,
    DiskCleanupGroup Group,
    string CategoryLabel,
    string DisplayName,
    string TargetPath,
    DiskCleanupItemKind ItemKind,
    CleanupActionKind ActionKind,
    long TotalBytes,
    int FileCount,
    TimeSpan MinFileAge,
    DateTime LastActivityTime,
    bool DefaultSelected,
    bool RequiresAdmin,
    string? BlockReason,
    IReadOnlyList<string> Evidence)
{
    public bool CanSelect => BlockReason is null;

    public bool IsSizeEstimated { get; init; }

    public string? UserName { get; init; }

    /// <summary>OfficialCliClean 时的完整可执行文件路径（已解析校验存在，绝不直接起 shell）。</summary>
    public string? OfficialCliExecutable { get; init; }

    public IReadOnlyList<string>? OfficialCliArguments { get; init; }

    /// <summary>FileSet 限定文件后缀（如 .dmp）；null 表示不限。</summary>
    public string? FileExtensionFilter { get; init; }

    /// <summary>UpdaterPackageFiles / 特定文件清理时，具体要移入回收站或处理的文件列表。</summary>
    public IReadOnlyList<string> SpecificFilePaths { get; init; } = [];

    public string? ScheduledTaskPathName { get; init; }
    public string? ScheduledTaskRuleId { get; init; }

    public static string CreateId(string ruleId, string targetPath)
    {
        var raw = ruleId + "|" + targetPath.Trim().TrimEnd('\\').ToLowerInvariant();
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw)))[..16];
    }
}

public sealed record DiskCleanupGroupDescriptor(
    DiskCleanupGroup Group,
    string Name,
    string Description,
    bool DefaultGroupSelected,
    string RiskNotice)
{
    public static readonly IReadOnlyList<DiskCleanupGroupDescriptor> All =
    [
        new(DiskCleanupGroup.TempFiles, "临时文件", "用户与系统临时目录，仅清理 24 小时前未改动的文件", true, "立即释放空间，不经回收站"),
        new(DiskCleanupGroup.CrashAndErrorReports, "崩溃转储与错误报告", "CrashDumps、WER 报告队列/归档、Minidump（24 小时前）", true, "删除后不可还原，但不影响系统运行"),
        new(DiskCleanupGroup.WindowsUpdateCache, "Windows 更新下载缓存", "SoftwareDistribution\\Download 中 7 天前的文件", true, "不停系统服务、不动 DataStore；锁定文件自动跳过"),
        new(DiskCleanupGroup.BrowserCache, "浏览器缓存", "Chrome / Edge 的 Cache 与 Code Cache", false, "不影响书签、密码与登录状态；浏览器运行时不可清理"),
        new(DiskCleanupGroup.DevCache, "开发缓存", "uv / npm / pip / NuGet 缓存（下次构建或运行会重新下载）", false, "默认不勾选；离线开发环境请谨慎清理包缓存"),
        new(DiskCleanupGroup.UpdaterPackageCache, "软件更新安装包缓存", "仍在安装的软件留下的 *-updater 安装包（installer.exe 与 pending）", true, "移入回收站，可还原；清空回收站后才释放磁盘空间"),
        new(DiskCleanupGroup.BackgroundTaskRule, "后台自动下载任务", "已知高频制造垃圾的后台计划任务（白名单）", false, "只禁用不删除任务，备份原状态并支持在备份历史一键恢复"),
    ];
}

public sealed record SkippedCleanupItem(string ItemId, string DisplayName, string Reason);

/// <summary>计划中的单个执行目标：固定 cutoff，执行时绝不重新用当前时间计算。</summary>
public sealed record DiskCleanupPlanTarget(
    DiskCleanupItem Item,
    DateTime CutoffUtc,
    IReadOnlyList<string> ExplicitPaths)
{
    public string TargetPath => Item.TargetPath;
    public string DisplayName => Item.DisplayName;
    public CleanupActionKind ActionKind => Item.ActionKind;
    public string? BackupPath { get; init; }
}

public sealed class DiskCleanupPlan
{
    public required Guid PlanId { get; init; }
    public required DateTime PlannedAtUtc { get; init; }
    public IReadOnlyList<DiskCleanupPlanTarget> Targets { get; init; } = [];
    public IReadOnlyList<SkippedCleanupItem> Skipped { get; init; } = [];

    public long TotalPermanentBytes => Targets
        .Where(t => t.Item.ActionKind is CleanupActionKind.PermanentDelete or CleanupActionKind.OfficialCliClean)
        .Sum(t => t.Item.TotalBytes);

    public long TotalRecycleBinBytes => Targets
        .Where(t => t.Item.ActionKind == CleanupActionKind.RecycleBinMove)
        .Sum(t => t.Item.TotalBytes);

    public int TaskDisableCount => Targets.Count(t => t.Item.ActionKind == CleanupActionKind.DisableScheduledTask);

    public bool IsEmpty => Targets.Count == 0;
}

public sealed record DiskCleanupItemResult(
    string ItemId,
    bool Success,
    long BytesFreedEstimate,
    int DeletedFileCount,
    int LockedOrSkippedFileCount,
    string Message,
    string? BackupPath)
{
    public long ActualFreeSpaceDeltaBytes { get; init; }

    public bool Cancelled { get; init; }
}

public sealed record DiskCleanupProgress(string Stage, int Completed, int Total, string? Detail = null);

public sealed record DiskCleanupScanUpdate(DiskCleanupGroup Group, IReadOnlyList<DiskCleanupItem> Items);

public sealed class DiskCleanupScanOptions
{
    public bool IsElevated { get; init; }
    public DateTime? NowUtc { get; init; }
    public int MaxConcurrency { get; init; } = 3;
    public IReadOnlyList<UserProfileContext>? Profiles { get; init; }
}
