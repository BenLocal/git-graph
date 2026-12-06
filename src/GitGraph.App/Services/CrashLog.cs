namespace GitGraph.App.Services;

/// <summary>
/// Persists unhandled managed exceptions to <c>crash.log</c> in the local application data directory,
/// since desktop launches without an attached console discard stderr and native OS crash reports do not
/// symbolicate .NET JIT frames.
/// </summary>
public static class CrashLog
{
    public const long MaxBytes = 1024 * 1024;

    public static string DefaultPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GitGraph", "crash.log");

    private static readonly object Gate = new();
    private static int _installed;
    private static (string Path, object Exception)? _lastLogged;

    /// <summary>Subscribes once to process-wide unhandled and unobserved task exception hooks.</summary>
    public static void Install()
    {
        if (Interlocked.Exchange(ref _installed, 1) != 0) return;

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            Write($"AppDomain.UnhandledException (terminating={e.IsTerminating})", e.ExceptionObject);

        TaskScheduler.UnobservedTaskException += (_, e) =>
            Write("TaskScheduler.UnobservedTaskException", e.Exception);
    }

    /// <summary>
    /// Appends a formatted exception entry to <paramref name="path"/> (or <see cref="DefaultPath"/>),
    /// rotating to <c>.1</c> once the file reaches <paramref name="maxBytes"/>. Never throws.
    /// </summary>
    public static void Write(string source, object? exception, string? path = null, long maxBytes = MaxBytes)
    {
        var target = path ?? DefaultPath;
        try
        {
            lock (Gate)
            {
                // Main catches, logs, and rethrows into AppDomain.UnhandledException with the same instance.
                if (exception is not null
                    && _lastLogged is var (lastPath, lastEx)
                    && lastPath == target
                    && ReferenceEquals(lastEx, exception))
                {
                    return;
                }

                if (exception is not null) _lastLogged = (target, exception);

                var body = exception?.ToString() ?? "(null)";
                var entry = $"=== {DateTimeOffset.Now:O} [{source}] ===\n{AppInfo.Summary}\n{body}\n\n";

                var dir = Path.GetDirectoryName(target);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

                if (File.Exists(target) && new FileInfo(target).Length >= maxBytes)
                    File.Move(target, target + ".1", overwrite: true);

                File.AppendAllText(target, entry);
            }
        }
        catch
        {
            // Crash logging must never throw a secondary exception that masks the original failure.
        }
    }
}
