using System.IO;
using RubbishCleaner.Common.Logging;
using RubbishCleaner.Core.Models;
using RubbishCleaner.Core.Residue;
using RubbishCleaner.Core.Uninstall;

namespace RubbishCleaner.App.ViewModels;

/// <summary>
/// 卸载前后快照与定向残留扫描的协调者：只在安全门禁通过时使用新鲜 InstalledAppsResult 扫描。
/// </summary>
public sealed class UninstallResidueCoordinator : IUninstallResidueCoordinator
{
    private readonly UninstallResidueScanner _scanner;
    private readonly string _snapshotDirectory;
    private readonly Func<InstalledAppsResult> _installedAppsResultProvider;

    public UninstallResidueCoordinator(
        UninstallResidueScanner? scanner = null,
        string? snapshotDirectory = null,
        Func<IReadOnlyList<InstalledApp>>? installedAppsProvider = null,
        Func<InstalledAppsResult>? installedAppsResultProvider = null)
    {
        _scanner = scanner ?? new UninstallResidueScanner();
        _snapshotDirectory = snapshotDirectory ?? UninstallSnapshotStore.DefaultDirectory;
        _installedAppsResultProvider = installedAppsResultProvider
            ?? (installedAppsProvider is not null
                ? () => new InstalledAppsResult(installedAppsProvider(), 0, 0)
                : DefaultInstalledAppsResult);
    }

    public string? LastSkipReason { get; private set; }

    public bool CaptureBefore(InstalledApp app)
    {
        try
        {
            var snapshot = UninstallSnapshotStore.TakeSnapshot(app)
                           ?? UninstallSnapshotStore.TakeNameOnlySnapshot(app);

            var path = UninstallSnapshotStore.Save(snapshot, _snapshotDirectory);
            UninstallSnapshotStore.Prune(_snapshotDirectory);

            Log.Info($"已记录卸载前快照：{app.DisplayName}（{snapshot.FileCount} 个文件）-> {path}");
            return true;
        }
        catch (Exception ex)
        {
            Log.Warn($"卸载前快照失败：{ex.Message}");
            return false;
        }
    }

    public async Task<UninstallResidueResult?> ScanAfterAsync(
        InstalledApp app,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        LastSkipReason = null;

        try
        {
            var snapshot = UninstallSnapshotStore.LoadLatest(_snapshotDirectory, app.DisplayName);
            if (snapshot is null)
            {
                return null;
            }

            InstalledAppsResult installed;
            try
            {
                installed = _installedAppsResultProvider();
            }
            catch (Exception ex)
            {
                LastSkipReason = "已安装软件列表读取失败，为安全起见未生成联动清理清单";
                Log.Warn($"读取已安装软件失败，跳过卸载后联动：{ex.Message}");
                DeleteSnapshotFile(snapshot);
                return null;
            }

            if (installed.HasError)
            {
                LastSkipReason = "已安装软件列表部分不可访问，为安全起见未生成联动清理清单";
                Log.Warn($"已安装软件列表读取不完整（{installed.Error}），跳过卸载后联动");
                DeleteSnapshotFile(snapshot);
                return null;
            }

            if (IsTargetStillInstalled(app, snapshot, installed.Apps))
            {
                LastSkipReason = $"「{snapshot.SoftwareName}」仍在已安装软件列表中，可能未完成卸载或需重启后生效；未生成联动清理清单";
                Log.Info(LastSkipReason);
                DeleteSnapshotFile(snapshot);
                return null;
            }

            Log.Info($"开始卸载后定向扫描：{app.DisplayName}（快照于 {snapshot.TakenAt:HH:mm:ss}，{snapshot.FileCount} 个文件）");

            var result = await _scanner
                .ScanAsync(snapshot, BuildOptions(installed), null, cancellationToken)
                .ConfigureAwait(false);

            DeleteSnapshotFile(snapshot);

            Log.Info($"定向扫描完成：残留 {result.RemainingFiles.Count} 个文件、{result.Directories.Count} 个目录"
                     + $"（卸载器已清理 {result.RemovedCount}/{result.SnapshotCount}）");

            return result;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.Warn($"卸载后定向扫描失败：{ex.Message}");
            return null;
        }
    }

    public void PruneSnapshots(string softwareName)
    {
        try
        {
            UninstallSnapshotStore.Prune(_snapshotDirectory);
        }
        catch (Exception ex)
        {
            Log.Warn($"清理快照失败：{ex.Message}");
        }
    }

    public void DiscardSnapshot(InstalledApp app)
    {
        try
        {
            var latest = UninstallSnapshotStore.LoadLatest(_snapshotDirectory, app.DisplayName);
            if (latest is not null)
            {
                DeleteSnapshotFile(latest);
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"丢弃卸载快照失败：{ex.Message}");
        }
    }

    internal static bool IsTargetStillInstalled(
        InstalledApp app,
        UninstallSnapshot snapshot,
        IReadOnlyList<InstalledApp> installedApps)
        => installedApps.Any(candidate =>
            (!string.IsNullOrWhiteSpace(app.Id) && string.Equals(candidate.Id, app.Id, StringComparison.OrdinalIgnoreCase))
            || IsSameNonEmptyPath(candidate.InstallLocation, snapshot.InstallLocation)
            || (string.Equals(candidate.DisplayName, snapshot.SoftwareName, StringComparison.OrdinalIgnoreCase)
                && IsSameNonEmptyText(candidate.UninstallCommand, snapshot.UninstallCommand)));

    private static bool IsSameNonEmptyPath(string? left, string? right)
        => !string.IsNullOrWhiteSpace(left)
           && !string.IsNullOrWhiteSpace(right)
           && string.Equals(NormalizePath(left), NormalizePath(right), StringComparison.OrdinalIgnoreCase);

    private static string NormalizePath(string path)
    {
        try
        {
            return Path.GetFullPath(path.Trim().Trim('"')).TrimEnd(Path.DirectorySeparatorChar);
        }
        catch
        {
            return path.Trim().Trim('"').TrimEnd(Path.DirectorySeparatorChar);
        }
    }

    private static bool IsSameNonEmptyText(string? left, string? right)
        => !string.IsNullOrWhiteSpace(left)
           && !string.IsNullOrWhiteSpace(right)
           && string.Equals(left.Trim(), right.Trim(), StringComparison.OrdinalIgnoreCase);

    private UninstallResidueOptions BuildOptions(InstalledAppsResult installed) => new()
    {
        InstalledApps = installed.Apps,
        AdditionalClaimPaths = installed.ClaimPaths,
        SettleDelaySeconds = 2,
    };

    private void DeleteSnapshotFile(UninstallSnapshot snapshot)
        => UninstallSnapshotStore.Delete(Path.Combine(
            _snapshotDirectory,
            Sanitize(snapshot.SoftwareName) + "-" + snapshot.TakenAt.ToString("yyyyMMddHHmmss") + ".json"));

    private static InstalledAppsResult DefaultInstalledAppsResult()
        => new InstalledAppEnumerator().Enumerate();

    private static string Sanitize(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return "unknown";
        }

        var invalid = Path.GetInvalidFileNameChars();
        return new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim() is { Length: > 0 } s
            ? s
            : "unknown";
    }
}
