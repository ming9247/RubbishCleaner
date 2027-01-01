using RubbishCleaner.Common.Win32;
using RubbishCleaner.Core.DiskCleanup.Claims;
using RubbishCleaner.Core.DiskCleanup.Rules;
using RubbishCleaner.Core.Models;
using RubbishCleaner.Core.Uninstall;

namespace RubbishCleaner.Core.DiskCleanup;

/// <summary>
/// 「磁盘空间」子页扫描调度器：并发限制在 MaxConcurrency（默认 3），逐规则完成立即通过 progress 推送。
/// 每次扫描只构建一份四层归属索引 ClaimIndex，通过 LastClaimIndex 暴露给同批次卸载残留扫描，避免双页重叠。
/// </summary>
public sealed class DiskCleanupScanner
{
    private readonly IReadOnlyList<IDiskCleanupRuleProvider> _providers;
    private readonly Func<IReadOnlyList<UserProfileContext>> _profileProvider;
    private readonly Func<InstalledAppsResult> _installedAppsProvider;
    private readonly Func<RunningProcessSnapshot> _processProvider;
    private readonly Func<string, ShellLinkInfo>? _linkReader;
    private readonly string? _windowsDirectory;
    private readonly string? _programDataDirectory;
    private readonly IProcessRunner? _processRunner;
    private readonly Func<IReadOnlyList<UserProfileContext>, DiskCleanupSafetyPolicy>? _safetyPolicyFactory;

    public InstalledAppClaimIndex? LastClaimIndex { get; private set; }

    public DiskCleanupScanner(
        IEnumerable<IDiskCleanupRuleProvider>? providers = null,
        Func<IReadOnlyList<UserProfileContext>>? profileProvider = null,
        Func<InstalledAppsResult>? installedAppsProvider = null,
        Func<RunningProcessSnapshot>? processProvider = null,
        string? windowsDirectory = null,
        string? programDataDirectory = null,
        Func<string, ShellLinkInfo>? linkReader = null,
        IProcessRunner? processRunner = null,
        Func<IReadOnlyList<UserProfileContext>, DiskCleanupSafetyPolicy>? safetyPolicyFactory = null)
    {
        _providers = providers?.ToList() ?? DefaultProviders();
        _profileProvider = profileProvider ?? (() => UserProfilePaths.EnumerateRealProfiles());
        _installedAppsProvider = installedAppsProvider ?? (() => new InstalledAppEnumerator().Enumerate());
        _processProvider = processProvider ?? (() => new RunningProcessSnapshotProvider().Capture());
        _windowsDirectory = windowsDirectory;
        _programDataDirectory = programDataDirectory;
        _linkReader = linkReader;
        _processRunner = processRunner;
        _safetyPolicyFactory = safetyPolicyFactory ?? safetyPolicyFactory;
    }

    public static IReadOnlyList<IDiskCleanupRuleProvider> DefaultProviders() =>
    [
        new TempRuleProvider(),
        new CrashDumpRuleProvider(),
        new WindowsUpdateDownloadRuleProvider(),
        new BrowserCacheRuleProvider(),
        new DevCacheRuleProvider(),
        new UpdaterCacheRuleProvider(),
        new BackgroundTaskRuleProvider(),
    ];

    public async Task<IReadOnlyList<DiskCleanupItem>> ScanAsync(
        IProgress<DiskCleanupScanUpdate>? progress = null,
        CancellationToken cancellationToken = default,
        int maxConcurrency = 3)
    {
        var result = await ScanWithContextAsync(null, maxConcurrency, progress, cancellationToken).ConfigureAwait(false);
        return result;
    }

    public async Task<IReadOnlyList<DiskCleanupItem>> ScanWithContextAsync(
        DiskCleanupScanOptions? options = null,
        int maxConcurrency = 3,
        IProgress<DiskCleanupScanUpdate>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var profiles = options?.Profiles?.ToList() ?? _profileProvider().ToList();
        var isElevated = options?.IsElevated ?? PrivilegeHelper.IsElevated;
        var nowUtc = options?.NowUtc ?? DateTime.UtcNow;
        var processes = _processProvider();

        var safetyPolicy = _safetyPolicyFactory?.Invoke(profiles)
            ?? new DiskCleanupSafetyPolicy(profiles: profiles, windowsDirectory: _windowsDirectory, programDataDirectory: _programDataDirectory);

        var installed = await Task.Run(() =>
        {
            try { return _installedAppsProvider(); }
            catch { return new InstalledAppsResult([], 0, 0, "读取已安装软件失败"); }
        }, cancellationToken).ConfigureAwait(false);

        cancellationToken.ThrowIfCancellationRequested();

        var claimIndex = InstalledAppClaimIndex.Build(
            installed.Apps,
            installed.ClaimPaths,
            processes: processes,
            linkReader: _linkReader);
        LastClaimIndex = claimIndex;

        var context = new DiskCleanupScanContext
        {
            NowUtc = nowUtc,
            IsElevated = isElevated,
            Profiles = profiles,
            Processes = processes,
            SafetyPolicy = safetyPolicy,
            ProcessRunner = _processRunner ?? new ProcessRunner(),
            WindowsDirectory = _windowsDirectory,
            ProgramDataDirectory = _programDataDirectory,
            ClaimIndex = claimIndex,
        };

        var semaphore = new SemaphoreSlim(Math.Max(1, Math.Min(maxConcurrency, 8)));
        var allItems = new List<DiskCleanupItem>();
        object sync = new();

        var tasks = _providers.Select(async provider =>
        {
            await semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var items = await provider.ScanAsync(context, cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                lock (sync)
                {
                    allItems.AddRange(items);
                }
                progress?.Report(new DiskCleanupScanUpdate(provider.Group, items));
            }
            finally
            {
                semaphore.Release();
            }
        });

        await Task.WhenAll(tasks).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return allItems;
    }

    private sealed class CleanerPolicyFactory
    {
        public DiskCleanupSafetyPolicy Build(IReadOnlyList<UserProfileContext> profiles, string? windowsDir, string? programData)
            => new(profiles: profiles, windowsDirectory: windowsDir, programDataDirectory: programData);
    }
}
