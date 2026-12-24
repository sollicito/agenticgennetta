using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using CodeGenNetta.Security;

namespace CodeGenNetta.Infrastructure;

public sealed record ProcessResult(
    int ExitCode,
    string StandardOutput,
    string StandardError,
    TimeSpan Duration,
    bool TimedOut,
    string RedactedCommand)
{
    public bool Success => ExitCode == 0 && !TimedOut;

    public string CombinedOutput =>
        string.IsNullOrWhiteSpace(StandardError)
            ? StandardOutput
            : string.IsNullOrWhiteSpace(StandardOutput)
                ? StandardError
                : $"{StandardOutput}{Environment.NewLine}{StandardError}";
}

public interface IProcessRunner
{
    Task<ProcessResult> RunAsync(
        string command,
        IReadOnlyList<string> arguments,
        string workingDirectory,
        TimeSpan? timeout = null,
        CancellationToken ct = default);
}

public sealed class ProcessRunner : IProcessRunner
{
    private readonly TimeSpan _defaultTimeout;

    public ProcessRunner(TimeSpan? defaultTimeout = null)
    {
        _defaultTimeout = defaultTimeout ?? TimeSpan.FromMinutes(5);
    }

    public async Task<ProcessResult> RunAsync(
        string command,
        IReadOnlyList<string> arguments,
        string workingDirectory,
        TimeSpan? timeout = null,
        CancellationToken ct = default)
    {
        string redactedCmd = SecretRedactor.RedactArguments(command, arguments);
        var sw = Stopwatch.StartNew();

        var psi = new ProcessStartInfo
        {
            FileName = command,
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        foreach (string arg in arguments)
        {
            psi.ArgumentList.Add(arg);
        }

        using var process = new Process { StartInfo = psi };
        var stdout = new StringBuilder();
        var stderr = new StringBuilder();
        var stdoutDone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stderrDone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        process.OutputDataReceived += (_, e) =>
        {
            if (e.Data is null) stdoutDone.TrySetResult();
            else stdout.AppendLine(e.Data);
        };
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is null) stderrDone.TrySetResult();
            else stderr.AppendLine(e.Data);
        };

        try
        {
            if (!process.Start())
            {
                sw.Stop();
                return new ProcessResult(-1, string.Empty, $"Failed to start process '{command}'.", sw.Elapsed, false, redactedCmd);
            }
        }
        catch (Win32Exception ex)
        {
            sw.Stop();
            return new ProcessResult(-1, string.Empty, $"Executable '{command}' not found or could not start: {ex.Message}", sw.Elapsed, false, redactedCmd);
        }

        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        TimeSpan effectiveTimeout = timeout ?? _defaultTimeout;
        using var timeoutCts = new CancellationTokenSource(effectiveTimeout);
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);

        bool timedOut = false;
        try
        {
            await process.WaitForExitAsync(linkedCts.Token);
        }
        catch (OperationCanceledException) when (timeoutCts.IsCancellationRequested && !ct.IsCancellationRequested)
        {
            timedOut = true;
            TryKillTree(process);
        }
        catch (OperationCanceledException)
        {
            TryKillTree(process);
            throw;
        }

        // Wait for async stream readers to flush remaining buffered lines
        await Task.WhenAll(
            stdoutDone.Task.WaitAsync(TimeSpan.FromSeconds(2)).ContinueWith(_ => { }),
            stderrDone.Task.WaitAsync(TimeSpan.FromSeconds(2)).ContinueWith(_ => { }));

        sw.Stop();
        int exitCode = timedOut ? -1 : process.ExitCode;
        string cleanOut = SecretRedactor.Redact(stdout.ToString().TrimEnd());
        string cleanErr = SecretRedactor.Redact(stderr.ToString().TrimEnd());

        if (timedOut)
        {
            cleanErr = string.IsNullOrWhiteSpace(cleanErr)
                ? $"Process timed out after {effectiveTimeout.TotalSeconds:F1}s."
                : $"{cleanErr}{Environment.NewLine}Process timed out after {effectiveTimeout.TotalSeconds:F1}s.";
        }

        return new ProcessResult(exitCode, cleanOut, cleanErr, sw.Elapsed, timedOut, redactedCmd);
    }

    private static void TryKillTree(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch
        {
            // Process may have exited concurrently.
        }
    }
}
