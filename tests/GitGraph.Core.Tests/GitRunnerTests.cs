using System.Diagnostics;
using GitGraph.Core.Git;

namespace GitGraph.Core.Tests;

// Counts the process's open pipes, so no other test may start git at the same time.
[CollectionDefinition(nameof(GitRunnerTests), DisableParallelization = true)]
public sealed class GitRunnerCollection;

[Collection(nameof(GitRunnerTests))]
public sealed class GitRunnerTests
{
    private static int OpenPipes() =>
        new DirectoryInfo("/proc/self/fd").GetFileSystemInfos().Count(f => f.LinkTarget?.StartsWith("pipe:") == true);

    [Fact]
    public async Task Each_run_closes_its_pipes()
    {
        if (!OperatingSystem.IsLinux()) return;
        var dir = Path.GetTempPath();
        await GitRunner.RunAsync(dir, ["--version"]);
        var before = OpenPipes();

        for (var i = 0; i < 50; i++)
        {
            await GitRunner.RunAsync(dir, ["--version"]);
            await GitRunner.RunBytesAsync(dir, ["--version"]);
        }

        // Without closing the streams, every run left two read ends open until the GC finalized them.
        Assert.InRange(OpenPipes() - before, int.MinValue, 4);
    }

    [Fact]
    public async Task A_deleted_repository_fails_with_a_git_exception()
    {
        // Callers handle GitException; the Win32Exception from Process.Start crashed the auto-fetch timer.
        var gone = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        var e = await Assert.ThrowsAsync<GitException>(() => GitRunner.RunRawAsync(gone, ["status"]));
        Assert.Contains(gone, e.Message);
    }

    [Theory]
    [InlineData(1, 1, 8192)]
    [InlineData(63, 7999, 8192)]
    [InlineData(1, 8000, 8192)]
    [InlineData(7999, 8001, 8192)]
    [InlineData(0, 1, 4)]
    [InlineData(1, 1, 4)]
    [InlineData(0, 4, 4)]
    [InlineData(4, 4, 4)]
    public async Task Binary_detection_depends_on_the_byte_position_independent_of_pipe_reads(int firstWrite, int nulAt, int cap)
    {
        if (OperatingSystem.IsWindows()) return;
        var dir = Directory.CreateTempSubdirectory("gitgraph-pipe-");
        try
        {
            await GitRunner.RunAsync(dir.FullName, ["init", "-q"]);
            // The pause makes the initial short read occur before the NUL is written to the OS pipe.
            var alias = $"!printf '%*s' {firstWrite} ''; sleep 0.15; printf '%*s\\000tail' {nulAt - firstWrite} ''";
            Task<string> Read() => GitRunner.RunBoundedTextAsync(dir.FullName, ["-c", $"alias.split-output={alias}", "split-output"], cap);
            if (nulAt < Math.Min(8000, cap)) Assert.Equal("\0", await Read());
            else if (nulAt + "\0tail".Length > cap) await Assert.ThrowsAsync<IOException>(Read);
            else Assert.Equal(new string(' ', nulAt) + "\0tail", await Read());
        }
        finally { dir.Delete(recursive: true); }
    }

    [Fact]
    public async Task Piped_reader_failure_preserves_the_error_when_stdin_is_blocked()
    {
        if (OperatingSystem.IsWindows()) return;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var failure = new FormatException("bad output");
        var read = GitRunner.RunPipedAsync<int>(Path.GetTempPath(),
            ["-c", "alias.wait-input=!echo ready; exec sleep 30", "wait-input"], new string('x', 1024 * 1024),
            async (stream, ct) =>
            {
                await stream.ReadExactlyAsync(new byte[1], ct);
                throw failure;
            }, timeout.Token);
        Assert.Same(failure, await Assert.ThrowsAsync<FormatException>(() => read));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Cancellation_or_reader_failure_stops_the_git_child(bool failReader)
    {
        if (!OperatingSystem.IsLinux()) return;
        var dir = Directory.CreateTempSubdirectory("gitgraph-cancel-");
        using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var ready = new TaskCompletionSource<Process>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            await GitRunner.RunAsync(dir.FullName, ["init", "-q"]);
            var read = GitRunner.ReadLinesAsync(dir.FullName,
                ["-c", "alias.wait-output=!echo $$; exec sleep 30", "wait-output"], line =>
                {
                    ready.SetResult(Process.GetProcessById(int.Parse(line)));
                    if (failReader) throw new FormatException("bad output");
                    return true;
                }, cancel.Token);
            var child = await ready.Task.WaitAsync(cancel.Token);
            if (failReader)
                await Assert.ThrowsAsync<FormatException>(() => read);
            else
            {
                cancel.Cancel();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read);
            }

            bool IsRunning()
            {
                var path = $"/proc/{child.Id}/stat";
                try
                {
                    var stat = File.ReadAllText(path);
                    return stat[stat.LastIndexOf(')') + 2] != 'Z';
                }
                // Linux can return ESRCH if the child exits between opening stat and reading it.
                catch (IOException) when (!File.Exists(path)) { return false; }
            }
            for (var i = 0; i < 100 && IsRunning(); i++) await Task.Delay(10);
            Assert.False(IsRunning());
        }
        finally
        {
            if (ready.Task.IsCompletedSuccessfully)
            {
                var child = await ready.Task;
                try { child.Kill(); } catch (InvalidOperationException) { }
                child.Dispose();
            }
            dir.Delete(recursive: true);
        }
    }
}
