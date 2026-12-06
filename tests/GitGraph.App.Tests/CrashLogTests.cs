using GitGraph.App.Services;

namespace GitGraph.App.Tests;

public sealed class CrashLogTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"gitgraph-crashlog-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public void Write_creates_directory_and_records_source_app_info_and_stack_trace()
    {
        var path = Path.Combine(_root, "nested", "crash.log");
        Exception captured;
        try
        {
            throw new InvalidOperationException("outer failure", new ArgumentException("inner failure"));
        }
        catch (Exception ex)
        {
            captured = ex;
        }

        CrashLog.Write("Main", captured, path);

        Assert.True(File.Exists(path));
        var content = File.ReadAllText(path);
        Assert.Contains("[Main]", content);
        Assert.Contains("Git Graph ", content);
        Assert.Contains("outer failure", content);
        Assert.Contains("inner failure", content);
        Assert.Contains(nameof(Write_creates_directory_and_records_source_app_info_and_stack_trace), content);
    }

    [Fact]
    public void Write_skips_duplicate_entry_for_same_exception_instance()
    {
        var path = Path.Combine(_root, "crash.log");
        var ex = new InvalidOperationException("boom");

        CrashLog.Write("Main", ex, path);
        CrashLog.Write("AppDomain.UnhandledException (terminating=True)", ex, path);

        var firstContent = File.ReadAllText(path);
        Assert.Contains("[Main]", firstContent);
        Assert.DoesNotContain("AppDomain.UnhandledException", firstContent);
        Assert.Single(firstContent.Split("=== ", StringSplitOptions.RemoveEmptyEntries));

        CrashLog.Write("Main", new InvalidOperationException("second"), path);

        var secondContent = File.ReadAllText(path);
        Assert.Contains("second", secondContent);
        Assert.Equal(2, secondContent.Split("=== ", StringSplitOptions.RemoveEmptyEntries).Length);
    }

    [Fact]
    public void Write_rotates_log_when_size_reaches_limit()
    {
        var path = Path.Combine(_root, "crash.log");

        CrashLog.Write("Main", new InvalidOperationException("first-entry"), path, maxBytes: 64);
        CrashLog.Write("Main", new InvalidOperationException("second-entry"), path, maxBytes: 64);

        var rotatedPath = path + ".1";
        Assert.True(File.Exists(rotatedPath));
        var rotated = File.ReadAllText(rotatedPath);
        var current = File.ReadAllText(path);

        Assert.Contains("first-entry", rotated);
        Assert.DoesNotContain("second-entry", rotated);
        Assert.Contains("second-entry", current);
        Assert.DoesNotContain("first-entry", current);
    }

    [Fact]
    public void Write_swallows_io_errors()
    {
        Directory.CreateDirectory(_root);
        var ex = Record.Exception(() => CrashLog.Write("Main", new InvalidOperationException("ignored"), _root));
        Assert.Null(ex);
    }
}
