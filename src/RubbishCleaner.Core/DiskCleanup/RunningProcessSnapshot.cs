using RubbishCleaner.Common.Win32;

namespace RubbishCleaner.Core.DiskCleanup;

public interface IRunningProcessSnapshotProvider
{
    RunningProcessSnapshot Capture();
}

public sealed class RunningProcessSnapshotProvider : IRunningProcessSnapshotProvider
{
    public RunningProcessSnapshot Capture()
    {
        try
        {
            return new RunningProcessSnapshot(ProcessHelper.Enumerate());
        }
        catch
        {
            return new RunningProcessSnapshot([]);
        }
    }
}

public sealed class RunningProcessSnapshot
{
    public RunningProcessSnapshot(IEnumerable<ProcessInfo> processes)
    {
        ExecutablePaths = processes
            .Select(p => p.ExecutablePath)
            .Where(p => !string.IsNullOrWhiteSpace(p) && Path.IsPathRooted(p))
            .Select(p => p!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        ProcessNames = processes
            .Select(p => NormalizeName(p.Name))
            .Where(n => n.Length > 0)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    public IReadOnlyList<string> ExecutablePaths { get; }
    public IReadOnlySet<string> ProcessNames { get; }

    public bool IsRunning(string processName) => ProcessNames.Contains(NormalizeName(processName));

    public IEnumerable<string> GetExecutablesUnder(string directoryPath)
    {
        var prefix = directoryPath.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        foreach (var exe in ExecutablePaths)
        {
            if (exe.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                yield return exe;
            }
        }
    }

    public bool IsFileOrDirectoryUsedByProcess(string directoryPath)
        => GetExecutablesUnder(directoryPath).Any();

    private static string NormalizeName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return string.Empty;
        }
        var trimmed = name.Trim();
        return trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? trimmed[..^4]
            : trimmed;
    }
}
