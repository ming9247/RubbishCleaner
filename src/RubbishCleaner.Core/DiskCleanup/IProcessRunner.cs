using System.Diagnostics;

namespace RubbishCleaner.Core.DiskCleanup;

public sealed record ProcessRunResult(int ExitCode, string? StandardOutput, string? StandardError, bool TimedOut)
{
    public bool Success => !TimedOut && ExitCode == 0;
}

public interface IProcessRunner
{
    ProcessRunResult Run(
        string fileName,
        IReadOnlyList<string> arguments,
        TimeSpan timeout,
        CancellationToken cancellationToken = default);
}

/// <summary>基于 ProcessStartInfo + ArgumentList 的无 shell 进程执行器，带超时杀进程树。</summary>
public sealed class ProcessRunner : IProcessRunner
{
    public ProcessRunResult Run(
        string fileName,
        IReadOnlyList<string> arguments,
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        var psi = new ProcessStartInfo
        {
            FileName = fileName,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8,
        };
        foreach (var arg in arguments)
        {
            psi.ArgumentList.Add(arg);
        }

        Process? process;
        try
        {
            process = Process.Start(psi);
        }
        catch (Exception ex)
        {
            return new ProcessRunResult(-1, null, ex.Message, false);
        }

        if (process is null)
        {
            return new ProcessRunResult(-1, null, "进程创建失败", false);
        }

        using (process)
        {
            var stdoutTask = process.StandardOutput.ReadToEndAsync();
            var stderrTask = process.StandardError.ReadToEndAsync();

            using var timeoutCts = new CancellationTokenSource(timeout);
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(timeoutCts.Token, cancellationToken);

            try
            {
                process.WaitForExitAsync(linkedCts.Token).GetAwaiter().GetResult();
                Task.WaitAll(new[] { stdoutTask, stderrTask }, TimeSpan.FromSeconds(5));
                return new ProcessRunResult(SafeExitCode(process), SafeResult(stdoutTask), SafeResult(stderrTask), false);
            }
            catch (OperationCanceledException)
            {
                TryKillTree(process);
                return new ProcessRunResult(-2, null, cancellationToken.IsCancellationRequested ? "已取消" : "执行超时，已终止", !cancellationToken.IsCancellationRequested);
            }
            catch (AggregateException ex)
            {
                TryKillTree(process);
                return new ProcessRunResult(-1, null, ex.GetBaseException().Message, false);
            }
        }
    }

    private static void TryKillTree(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                process.WaitForExit(5000);
            }
        }
        catch
        {
            // 进程已退出
        }
    }

    private static int SafeExitCode(Process process)
    {
        try { return process.HasExited ? process.ExitCode : -2; }
        catch { return -2; }
    }

    private static string? SafeResult(Task<string> task)
    {
        try { return task.IsCompletedSuccessfully ? task.Result : null; }
        catch { return null; }
    }
}
