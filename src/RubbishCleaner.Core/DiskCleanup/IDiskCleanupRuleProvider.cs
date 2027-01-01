namespace RubbishCleaner.Core.DiskCleanup;

public interface IDiskCleanupRuleProvider
{
    string RuleId { get; }

    DiskCleanupGroup Group { get; }

    Task<IReadOnlyList<DiskCleanupItem>> ScanAsync(
        DiskCleanupScanContext context,
        CancellationToken cancellationToken = default);
}

public sealed class DiskCleanupScanContext
{
    public required DateTime NowUtc { get; init; }
    public required bool IsElevated { get; init; }
    public required IReadOnlyList<UserProfileContext> Profiles { get; init; }
    public required RunningProcessSnapshot Processes { get; init; }
    public required DiskCleanupSafetyPolicy SafetyPolicy { get; init; }
    public required IProcessRunner ProcessRunner { get; init; }
    public string? WindowsDirectory { get; init; }
    public string? ProgramDataDirectory { get; init; }
    public Claims.InstalledAppClaimIndex? ClaimIndex { get; init; }

    public string WindowsDir => WindowsDirectory
        ?? Environment.GetFolderPath(Environment.SpecialFolder.Windows);

    public string ProgramDataDir => ProgramDataDirectory
        ?? Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
}
