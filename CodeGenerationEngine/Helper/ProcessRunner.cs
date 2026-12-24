using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace CodeGenerationEngine.Helper;

/// <summary>The outcome of a child process run by <see cref="ProcessRunner"/>.</summary>
/// <param name="ExitCode">The child's exit code, or -1 when it was killed for exceeding the timeout.</param>
/// <param name="StandardOutput">Everything the child wrote to stdout.</param>
/// <param name="StandardError">Everything the child wrote to stderr.</param>
/// <param name="TimedOut">True when the child outlived the timeout and was killed.</param>
public sealed record ProcessResult(
    int ExitCode,
    string StandardOutput,
    string StandardError,
    bool TimedOut);

/// <summary>
/// Runs a child process to completion, capturing both output streams under a
/// bounded timeout.
/// </summary>
public static class ProcessRunner
{
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromMinutes(2);

    /// <summary>How long to wait for the pipes to drain after killing a child.</summary>
    private static readonly TimeSpan DrainTimeout = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Starts <paramref name="fileName"/> with <paramref name="arguments"/> and waits
    /// up to <paramref name="timeout"/> (default <see cref="DefaultTimeout"/>) for it to
    /// exit, killing its process tree if it does not.
    /// </summary>
    /// <exception cref="Win32Exception">The executable could not be started.</exception>
    public static ProcessResult Run(
        string fileName,
        string arguments,
        string? workingDirectory = null,
        TimeSpan? timeout = null)
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                WorkingDirectory = workingDirectory ?? string.Empty,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            }
        };

        process.Start();

        // Both pipes must be drained concurrently. Reading one to the end while the
        // child fills the other blocks the child on write and us on read: `dotnet add
        // package` emits enough restore output to hit this every time.
        var stdout = OnItsOwnThread(process.StandardOutput.ReadToEnd);
        var stderr = OnItsOwnThread(process.StandardError.ReadToEnd);

        var limit = timeout ?? DefaultTimeout;
        var limitMs = (int)Math.Clamp(limit.TotalMilliseconds, 0, int.MaxValue);

        if (!process.WaitForExit(limitMs))
        {
            KillTree(process);
            return new ProcessResult(-1, Drain(stdout), Drain(stderr), TimedOut: true);
        }

        // The timed overload returns as soon as the child exits; the parameterless one
        // additionally waits for the redirected streams to reach end-of-file.
        process.WaitForExit();

        return new ProcessResult(
            process.ExitCode, Drain(stdout), Drain(stderr), TimedOut: false);
    }

    /// <summary>
    /// Same as <see cref="Run"/>, but hands each output line over as it arrives.
    /// </summary>
    /// <remarks>
    /// <see cref="Run"/> reads both streams to the end, so nothing it runs can report progress
    /// — a three-minute build appears all at once at the end. This overload
    /// exists for the callers that want to show it happening, and accumulates the same complete
    /// output into its result so it is a drop-in replacement.
    /// </remarks>
    /// <param name="onLine">
    /// Called on a background thread, once per line, for both stdout and stderr, never
    /// concurrently and never after this returns. A caller updating a UI must marshal to its own
    /// thread.
    /// </param>
    /// <param name="standardInput">Written to the child's input whole, then closed; null leaves
    /// the input unredirected.</param>
    /// <param name="environment">Variables set in the child's environment, on top of this
    /// process's.</param>
    /// <param name="outputEncoding">How to read the child's output; null keeps the console code
    /// page, which is what the tools the existing callers run write.</param>
    /// <exception cref="Win32Exception">The executable could not be started.</exception>
    public static ProcessResult RunStreaming(
        string fileName,
        string arguments,
        Action<string> onLine,
        string? workingDirectory = null,
        TimeSpan? timeout = null,
        string? standardInput = null,
        IReadOnlyDictionary<string, string>? environment = null,
        Encoding? outputEncoding = null)
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                WorkingDirectory = workingDirectory ?? string.Empty,
                RedirectStandardInput = standardInput is not null,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            }
        };

        if (standardInput is not null)
            process.StartInfo.StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        if (outputEncoding is not null)
        {
            process.StartInfo.StandardOutputEncoding = outputEncoding;
            process.StartInfo.StandardErrorEncoding = outputEncoding;
        }

        if (environment is not null)
            foreach (var (name, value) in environment)
                process.StartInfo.Environment[name] = value;

        var stdout = new StringBuilder();
        var stderr = new StringBuilder();

        // Each line is handed over under this gate, and once closed nothing more is: after a
        // timeout the readers still had lines in the pipe, which reached onLine after this had
        // returned, or were lost when the process was disposed.
        var gate = new object();
        var closed = false;
        void Collect(string line, StringBuilder sink)
        {
            lock (gate)
            {
                if (closed)
                    return;
                lock (sink)
                    sink.AppendLine(line);
                onLine(line);
            }
        }

        process.Start();
        Task[] readers =
        [
            OnItsOwnThread(() => ReadLines(process.StandardOutput, line => Collect(line, stdout))),
            OnItsOwnThread(() => ReadLines(process.StandardError, line => Collect(line, stderr))),
        ];

        // Written whole and closed, so a child reading to end-of-input sees it end.
        if (standardInput is not null)
        {
            process.StandardInput.Write(standardInput);
            process.StandardInput.Close();
        }

        var limit = timeout ?? DefaultTimeout;
        var limitMs = (int)Math.Clamp(limit.TotalMilliseconds, 0, int.MaxValue);

        if (!process.WaitForExit(limitMs))
        {
            KillTree(process);

            // Killing the tree closes the pipes, so the readers reach their end once they have
            // handed over what was already written; a wedged grandchild holding a pipe open is
            // why this wait is bounded.
            var drained = Task.WaitAll(readers, DrainTimeout);
            lock (gate)
                closed = true;

            if (!drained)
            {
                const string notRead = "Output written after the timeout was not read.";
                lock (stderr)
                    stderr.AppendLine(notRead);
                onLine(notRead);
            }

            return new ProcessResult(-1, Text(stdout), Text(stderr), TimedOut: true);
        }

        // The child has exited, but its last lines may still be in the pipe: without this they can
        // be missing from both the callback and the result.
        Task.WaitAll(readers);

        return new ProcessResult(process.ExitCode, Text(stdout), Text(stderr), TimedOut: false);
    }

    /// <summary>
    /// Runs <paramref name="read"/> on a thread of its own rather than the pool's.
    /// </summary>
    /// <remarks>
    /// Reading a pipe through the pool waits for a free pool thread. With every one of them blocked,
    /// nothing read the output: a command that succeeded came back with none, and after a timeout
    /// the lines already written were lost.
    /// </remarks>
    private static Task<T> OnItsOwnThread<T>(Func<T> read)
        => Task.Factory.StartNew(
            read, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    /// <inheritdoc cref="OnItsOwnThread{T}(Func{T})"/>
    private static Task OnItsOwnThread(Action read)
        => Task.Factory.StartNew(
            read, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    private static void ReadLines(StreamReader reader, Action<string> onLine)
    {
        while (NextLine(reader) is { } line)
            onLine(line);
    }

    /// <summary>The next line, or null at the end of the stream or once the pipe is broken.</summary>
    private static string? NextLine(StreamReader reader)
    {
        try
        {
            return reader.ReadLine();
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            return null;
        }
    }

    /// <summary>The accumulated text, read under the same lock the handlers append under.</summary>
    private static string Text(StringBuilder sink)
    {
        lock (sink)
            return sink.ToString();
    }

    private static void KillTree(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
            process.WaitForExit((int)DrainTimeout.TotalMilliseconds);
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException)
        {
            // Raced with the child exiting on its own, or the OS refused. Either way
            // there is nothing left to wait for.
        }
    }

    /// <summary>
    /// Awaits a reader that should already be finished. Killing a child closes its
    /// pipes, but a wedged grandchild can hold the write handle open, so this never
    /// waits indefinitely.
    /// </summary>
    private static string Drain(Task<string> reader)
    {
        try
        {
            return reader.Wait(DrainTimeout) ? reader.Result : string.Empty;
        }
        catch (AggregateException)
        {
            return string.Empty;
        }
    }
}
