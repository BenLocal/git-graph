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
        using var proc = await StartAsync(workDir, args);
        using var cancellation = StopOnCancellation(proc, ct);
        using var output = proc.StandardOutput;
        using var error = proc.StandardError;
        var stdout = output.ReadToEndAsync(ct);
        var stderr = error.ReadToEndAsync(ct);
        await proc.WaitForExitAsync(ct);
        return new GitResult(proc.ExitCode, await stdout, await stderr);
    }

    /// <summary>Output as bytes, for file contents that aren't text (images).</summary>
    public static async Task<byte[]> RunBytesAsync(string workDir, IReadOnlyList<string> args, CancellationToken ct = default)
    {
        using var proc = await StartAsync(workDir, args);
        using var cancellation = StopOnCancellation(proc, ct);
        using var output = proc.StandardOutput;
        using var error = proc.StandardError;
        using var buffer = new MemoryStream();
        var stdout = output.BaseStream.CopyToAsync(buffer, ct);
        var stderr = error.ReadToEndAsync(ct);
        await proc.WaitForExitAsync(ct);
        await stdout;
        if (proc.ExitCode != 0) throw new GitException((await stderr).Trim(), proc.ExitCode, string.Join(' ', args));
        return buffer.ToArray();
    }

    /// <summary>
    /// Reads UTF-8 text from git stdout up to <paramref name="maxBytes"/>, stopping early and returning
    /// <c>"\0"</c> if a NUL byte appears within that limit and the first 8,000 bytes (git's binary heuristic).
    /// </summary>
    public static async Task<string> RunBoundedTextAsync(string workDir, IReadOnlyList<string> args, long maxBytes, CancellationToken ct = default)
    {
        using var proc = await StartAsync(workDir, args);
        using var cancellation = StopOnCancellation(proc, ct);
        using var output = proc.StandardOutput;
        using var error = proc.StandardError;
        using var buffer = new MemoryStream();
        var stderr = error.ReadToEndAsync(ct);
        var chunk = new byte[8192];
        var binary = false;
        var tooLarge = false;
        while (true)
        {
            var read = await output.BaseStream.ReadAsync(chunk, ct).ConfigureAwait(false);
            if (read == 0) break;
            var remaining = maxBytes - buffer.Length;
            var probe = Math.Min(remaining, BinaryProbeSize - buffer.Length);
            if (probe > 0 && chunk.AsSpan(0, (int)Math.Min(read, probe)).Contains((byte)0))
            {
                binary = true;
                break;
            }
            if (read > remaining)
            {
                tooLarge = true;
                break;
            }
            buffer.Write(chunk, 0, read);
        }
        if (binary || tooLarge) Stop(proc);
        await proc.WaitForExitAsync(ct).ConfigureAwait(false);
        if (binary) return "\0";
        if (tooLarge)
            throw new IOException($"File is too large to diff (exceeds {maxBytes / (1024 * 1024)} MB).");
        if (proc.ExitCode != 0) throw new GitException((await stderr).Trim(), proc.ExitCode, string.Join(' ', args));
        return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }

    /// <summary>
    /// Streams stdout lines to <paramref name="onLine"/>; returning false stops early and kills the git process.
    /// </summary>
    public static async Task ReadLinesAsync(string workDir, IReadOnlyList<string> args, Func<string, bool> onLine,
        CancellationToken ct = default, params int[] okExitCodes)
    {
        using var proc = await StartAsync(workDir, args);
        using var cancellation = StopOnCancellation(proc, ct);
        using var output = proc.StandardOutput;
        using var error = proc.StandardError;
        var stderr = error.ReadToEndAsync(ct);
        var stoppedEarly = false;
        while (await output.ReadLineAsync(ct).ConfigureAwait(false) is { } line)
        {
            if (!onLine(line))
            {
                stoppedEarly = true;
                Stop(proc);
                break;
            }
        }
        await proc.WaitForExitAsync(ct).ConfigureAwait(false);
        if (!stoppedEarly && proc.ExitCode != 0 && Array.IndexOf(okExitCodes, proc.ExitCode) < 0)
        {
            var err = (await stderr).Trim();
            throw new GitException(err, proc.ExitCode, string.Join(' ', args));
        }
    }

    /// <summary>Writes <paramref name="input"/> to stdin while <paramref name="read"/> consumes stdout, for <c>--batch</c> commands.</summary>
    public static async Task<T> RunPipedAsync<T>(string workDir, IReadOnlyList<string> args, string input,
        Func<Stream, CancellationToken, Task<T>> read, CancellationToken ct = default)
    {
        using var proc = await StartAsync(workDir, args, keepInput: true);
        using var cancellation = StopOnCancellation(proc, ct);
        using var output = proc.StandardOutput;
        using var error = proc.StandardError;
        var stderr = error.ReadToEndAsync(ct);
        T result;
        try
        {
            var write = WriteAndCloseAsync(proc.StandardInput, input, ct);
            result = await read(output.BaseStream, ct);
            await write;
        }
        catch
        {
            Stop(proc);
            throw;
        }
        await proc.WaitForExitAsync(ct);
        if (proc.ExitCode != 0) throw new GitException((await stderr).Trim(), proc.ExitCode, string.Join(' ', args));
        return result;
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
