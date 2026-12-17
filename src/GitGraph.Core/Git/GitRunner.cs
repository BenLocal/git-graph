using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace GitGraph.Core.Git;

public sealed class GitException(string message, int exitCode, string args) : Exception(message)
{
    public int ExitCode { get; } = exitCode;
    public string Args { get; } = args;
}

public sealed record GitResult(int ExitCode, string StdOut, string StdErr);

/// <summary>
/// Runs the git CLI. Every call is a separate process; output is decoded as UTF-8. Disposing a Process doesn't close
/// streams read through StandardOutput/StandardError, so each call disposes them, or the pipes stay open until the GC.
/// </summary>
public static class GitRunner
{
    internal const int BinaryProbeSize = 8000;

    public static string GitPath { get; set; } = "git";

    public static async Task<GitResult> RunRawAsync(string workDir, IEnumerable<string> args, CancellationToken ct = default)
    {
        var (code, text, error) = await RunWithOutputAsync(workDir, args, ct, (_, output) => output.ReadToEndAsync(ct));
        return new GitResult(code, text, error);
    }

    /// <summary>Output as bytes, for file contents that aren't text (images).</summary>
    public static async Task<byte[]> RunBytesAsync(string workDir, IReadOnlyList<string> args, CancellationToken ct = default)
    {
        var (code, bytes, error) = await RunWithOutputAsync(workDir, args, ct, async (_, output) =>
        {
            using var buffer = new MemoryStream();
            await output.BaseStream.CopyToAsync(buffer, ct).ConfigureAwait(false);
            return buffer.ToArray();
        });
        if (code != 0) throw new GitException(error.Trim(), code, string.Join(' ', args));
        return bytes;
    }

    /// <summary>
    /// Reads UTF-8 text from git stdout up to <paramref name="maxBytes"/>, stopping early and returning
    /// <c>"\0"</c> if a NUL byte appears within that limit and the first 8,000 bytes (git's binary heuristic).
    /// </summary>
    public static async Task<string> RunBoundedTextAsync(string workDir, IReadOnlyList<string> args, long maxBytes, CancellationToken ct = default)
    {
        var (code, text, error) = await RunWithOutputAsync(workDir, args, ct, async (proc, output) =>
        {
            using var buffer = new MemoryStream();
            var chunk = new byte[8192];
            while (true)
            {
                var read = await output.BaseStream.ReadAsync(chunk, ct).ConfigureAwait(false);
                if (read == 0) break;
                var remaining = maxBytes - buffer.Length;
                var probe = Math.Min(remaining, BinaryProbeSize - buffer.Length);
                if (probe > 0 && chunk.AsSpan(0, (int)Math.Min(read, probe)).Contains((byte)0))
                {
                    Stop(proc);
                    return "\0";
                }
                if (read > remaining)
                    throw new IOException($"File is too large to diff (exceeds {maxBytes / (1024 * 1024)} MB).");
                buffer.Write(chunk, 0, read);
            }
            return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
        }).ConfigureAwait(false);
        if (text != "\0" && code != 0) throw new GitException(error.Trim(), code, string.Join(' ', args));
        return text;
    }

    /// <summary>
    /// Streams stdout lines to <paramref name="onLine"/>; returning false stops early and kills the git process.
    /// </summary>
    public static async Task ReadLinesAsync(string workDir, IReadOnlyList<string> args, Func<string, bool> onLine,
        CancellationToken ct = default, params int[] okExitCodes)
    {
        var (code, stoppedEarly, error) = await RunWithOutputAsync(workDir, args, ct, async (proc, output) =>
        {
            while (await output.ReadLineAsync(ct).ConfigureAwait(false) is { } line)
            {
                if (onLine(line)) continue;
                Stop(proc);
                return true;
            }
            return false;
        }).ConfigureAwait(false);
        if (!stoppedEarly && code != 0 && Array.IndexOf(okExitCodes, code) < 0)
            throw new GitException(error.Trim(), code, string.Join(' ', args));
    }

    /// <summary>Writes <paramref name="input"/> to stdin while <paramref name="read"/> consumes stdout, for <c>--batch</c> commands.</summary>
    public static async Task<T> RunPipedAsync<T>(string workDir, IReadOnlyList<string> args, string input,
        Func<Stream, CancellationToken, Task<T>> read, CancellationToken ct = default)
    {
        var (code, result, error) = await RunWithOutputAsync(workDir, args, ct, (_, output) => read(output.BaseStream, ct), input);
        if (code != 0) throw new GitException(error.Trim(), code, string.Join(' ', args));
        return result;
    }

    private static async Task<(int ExitCode, T Value, string Error)> RunWithOutputAsync<T>(
        string workDir, IEnumerable<string> args, CancellationToken ct,
        Func<Process, StreamReader, Task<T>> read, string? input = null)
    {
        ct.ThrowIfCancellationRequested();
        using var proc = await StartAsync(workDir, args, keepInput: input != null).ConfigureAwait(false);
        using var cancellation = StopOnCancellation(proc, ct);
        using var output = proc.StandardOutput;
        using var error = proc.StandardError;
        var stderr = error.ReadToEndAsync(ct);
        var write = input == null ? Task.CompletedTask : WriteAndCloseAsync(proc.StandardInput, input, ct);
        try
        {
            var result = await read(proc, output).ConfigureAwait(false);
            await write.ConfigureAwait(false);
            await proc.WaitForExitAsync(ct).ConfigureAwait(false);
            var message = await stderr.ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            return (proc.ExitCode, result, message);
        }
        catch
        {
            // A failed reader can leave git blocked on stdout and our writer blocked on stdin.
            // Stop the producer first, then observe both tasks without masking the original error.
            Stop(proc);
            await Task.WhenAll(write, stderr).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            ct.ThrowIfCancellationRequested();
            throw;
        }
    }

    private static async Task WriteAndCloseAsync(StreamWriter input, string text, CancellationToken ct)
    {
        await using (input) await input.WriteAsync(text.AsMemory(), ct);
    }

    private static CancellationTokenRegistration StopOnCancellation(Process proc, CancellationToken ct) =>
        ct.Register(static state => Stop((Process)state!), proc);

    private static void Stop(Process proc)
    {
        try { proc.Kill(true); } catch { /* already gone */ }
    }

    /// <summary>
    /// Starts git on the thread pool: starting a process takes 13–17 ms on macOS, and a repository tab starts
    /// about fifteen when it opens, which froze the UI for a third of a second when called from the UI thread.
    /// </summary>
    private static Task<Process> StartAsync(string workDir, IEnumerable<string> args, bool keepInput = false) =>
        Task.Run(() => Start(workDir, args, keepInput));

    private static Process Start(string workDir, IEnumerable<string> args, bool keepInput = false)
    {
        var psi = new ProcessStartInfo(GitPath)
        {
            WorkingDirectory = workDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            StandardInputEncoding = new UTF8Encoding(false),
        };
        // Read-only queries must never take the index lock away from the user's own git commands.
        psi.Environment["GIT_OPTIONAL_LOCKS"] = "0";
        psi.Environment["GIT_TERMINAL_PROMPT"] = "0";
        psi.Environment["LC_ALL"] = "C";
        psi.ArgumentList.Add("-c");
        psi.ArgumentList.Add("core.quotepath=false");
        psi.ArgumentList.Add("-c");
        psi.ArgumentList.Add("log.showSignature=false");
        foreach (var a in args) psi.ArgumentList.Add(a);

        Process proc;
        // A missing git or a deleted working directory (a repository removed while it is open) throws
        // Win32Exception; report it as GitException, which every caller already handles.
        try { proc = Process.Start(psi) ?? throw new GitException("Could not start git.", -1, string.Join(' ', args)); }
        catch (Win32Exception e) { throw new GitException(e.Message, -1, string.Join(' ', args)); }
        if (!keepInput) proc.StandardInput.Close();
        return proc;
    }

    public static async Task<string> RunAsync(string workDir, IEnumerable<string> args, CancellationToken ct = default, params int[] okExitCodes)
    {
        var argList = args as IReadOnlyList<string> ?? args.ToList();
        var r = await RunRawAsync(workDir, argList, ct);
        if (r.ExitCode != 0 && Array.IndexOf(okExitCodes, r.ExitCode) < 0)
        {
            var msg = string.IsNullOrWhiteSpace(r.StdErr) ? r.StdOut : r.StdErr;
            throw new GitException(msg.Trim(), r.ExitCode, string.Join(' ', argList));
        }
        return r.StdOut;
    }
}
