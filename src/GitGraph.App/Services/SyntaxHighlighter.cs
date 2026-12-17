using Avalonia.Media;
using GitGraph.Core.Diff;
using TextMateSharp.Grammars;
using TextMateSharp.Internal.Grammars;
using TextMateSharp.Internal.Grammars.Reader;
using TextMateSharp.Internal.Types;
using TextMateSharp.Registry;
using TextMateSharp.Themes;
using FontStyle = Avalonia.Media.FontStyle;

namespace GitGraph.App.Services;

/// <summary>A coloured run of a line, with its colour in the dark and the light theme.</summary>
public readonly record struct SyntaxSpan(int Start, int Length, Color Dark, Color Light, FontStyle Style, FontWeight Weight);

/// <summary>The syntax colours of both versions of a diffed file, by line number.</summary>
public sealed class DiffSyntax(IReadOnlyDictionary<int, SyntaxSpan[]> oldLines, IReadOnlyDictionary<int, SyntaxSpan[]> newLines)
{
    public static readonly DiffSyntax Empty = new(new Dictionary<int, SyntaxSpan[]>(), new Dictionary<int, SyntaxSpan[]>());

    /// <summary>The spans of a diff line: deleted lines come from the old file, the others from the new one.</summary>
    public SyntaxSpan[]? For(DiffLine? line) => line switch
    {
        { Kind: DiffLineKind.Deleted, OldLine: { } o } => oldLines.GetValueOrDefault(o),
        { Kind: DiffLineKind.Added or DiffLineKind.Context, NewLine: { } n } => newLines.GetValueOrDefault(n),
        _ => null,
    };

    /// <summary>The spans of line <paramref name="number"/> (1-based) of the old or the new file.</summary>
    public SyntaxSpan[]? Line(bool old, int number) => (old ? oldLines : newLines).GetValueOrDefault(number);
}

/// <summary>
/// Colours diff lines with the TextMate grammars and the Dark+ / Light+ themes the file viewer uses. Each version
/// of the file is tokenized from its first line, so strings and comments spanning several lines colour correctly.
/// </summary>
public static class SyntaxHighlighter
{
    private const int MaxLines = 20_000, MaxLineLength = 2_000;
    private static readonly TimeSpan LineTimeLimit = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan RetryTimeLimit = TimeSpan.FromMilliseconds(250);

    private static readonly Lock Gate = new();
    private static readonly RegistryOptions Options = new(ThemeName.DarkPlus);
    private static readonly Registry Registry = new(new WithEmbeddedGrammars(Options));
    private static readonly Theme DarkTheme = Theme.CreateFromRawTheme(Options.LoadTheme(ThemeName.DarkPlus), Options);
    private static readonly Theme LightTheme = Theme.CreateFromRawTheme(Options.LoadTheme(ThemeName.LightPlus), Options);
    private static readonly Dictionary<string, IGrammar?> Grammars = [];
    private static readonly Dictionary<string, (Color Dark, Color Light, FontStyle Style, FontWeight Weight)?> Styles = [];

    /// <summary>
    /// Colours both versions of a diffed file. This is the slow part of showing a diff (a large C# file takes most of a
    /// second), so callers show the diff first and add the colours when they arrive; <paramref name="ct"/> stops it.
    /// </summary>
    public static DiffSyntax Highlight(string path, FileDiff diff, CancellationToken ct = default)
    {
        if (diff.IsBinary || diff.AllRows.Count > MaxLines) return DiffSyntax.Empty;
        try
        {
            lock (Gate)
            {
                if (GrammarFor(path) is not { } grammar) return DiffSyntax.Empty;
                // AllRows holds every line of both versions in order; the text already has tabs expanded.
                var oldLines = diff.AllRows.Select(r => r.Left).OfType<DiffLine>().Where(l => l.OldLine != null).Select(l => (l.OldLine!.Value, l.Text));
                var newLines = diff.AllRows.Select(r => r.Right).OfType<DiffLine>().Where(l => l.NewLine != null).Select(l => (l.NewLine!.Value, l.Text));
                return new DiffSyntax(Cached(grammar, oldLines, ct), Cached(grammar, newLines, ct));
            }
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // Colours are a nicety: a grammar that fails leaves the diff plain.
            return DiffSyntax.Empty;
        }
    }

    // Recently coloured texts, so going back to a file (or a version shared by two diffs) is instant.
    private const int CacheSize = 24;
    private static readonly Dictionary<string, Dictionary<int, SyntaxSpan[]>> Cache = [];
    private static readonly LinkedList<string> CacheOrder = [];

    private static Dictionary<int, SyntaxSpan[]> Cached(IGrammar grammar, IEnumerable<(int Number, string Text)> lines, CancellationToken ct)
    {
        var list = lines.ToList();
        var hash = System.Security.Cryptography.SHA1.HashData(System.Text.Encoding.UTF8.GetBytes(string.Join('\n', list.Select(l => $"{l.Number}\t{l.Text}"))));
        var key = grammar.GetScopeName() + ":" + Convert.ToHexString(hash);
        if (Cache.TryGetValue(key, out var hit))
        {
            CacheOrder.Remove(key);
            CacheOrder.AddFirst(key);
            return hit;
        }
        var result = Tokenize(grammar, list, ct, out var complete);
        if (!complete) return result;
        Cache[key] = result;
        CacheOrder.AddFirst(key);
        if (CacheOrder.Count > CacheSize)
        {
            Cache.Remove(CacheOrder.Last!.Value);
            CacheOrder.RemoveLast();
        }
        return result;
    }

    /// <summary>Colours of a whole file's lines, by line number; empty for an unknown language. <paramref name="ct"/> stops it.</summary>
    public static IReadOnlyDictionary<int, SyntaxSpan[]> HighlightLines(string path, IEnumerable<(int Number, string Text)> lines, CancellationToken ct = default)
    {
        try
        {
            lock (Gate)
                return GrammarFor(path) is { } grammar ? Tokenize(grammar, lines.Take(MaxLines), ct, out _) : new Dictionary<int, SyntaxSpan[]>();
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return new Dictionary<int, SyntaxSpan[]>();
        }
    }

    private static IGrammar? GrammarFor(string path)
    {
        var filename = Path.GetFileName(path);
        // TextMate's extension lookup does not match its filename or filenamePatterns metadata.
        var languageId = filename switch
        {
            "Dockerfile" or "Containerfile" => "dockerfile",
            "Makefile" or "makefile" or "GNUmakefile" or "OCamlMakefile" => "makefile",
            _ when filename.StartsWith("Dockerfile.", StringComparison.Ordinal)
                || filename.StartsWith("Containerfile.", StringComparison.Ordinal) => "dockerfile",
            _ when filename.StartsWith("Makefile.", StringComparison.Ordinal) => "makefile",
            _ => Options.GetLanguageByExtension(Path.GetExtension(path))?.Id,
        };
        var scope = EmbeddedScopes.GetValueOrDefault(Path.GetExtension(path))
            ?? (languageId is null ? null : Options.GetScopeByLanguageId(languageId));
        if (scope is null) return null;
        if (Grammars.TryGetValue(scope, out var cached)) return cached;
        var grammar = Registry.LoadGrammar(scope);
        Grammars[scope] = grammar;
        return grammar;
    }

    // Embedded MIT grammars from ziglang/vscode-zig and vuejs/language-tools (Volar 3.3.14).
    // See Syntaxes/*.LICENSE.txt for their licenses.
    private static readonly Dictionary<string, string> EmbeddedScopes = new(StringComparer.OrdinalIgnoreCase)
    {
        [".zig"] = "source.zig",
        [".zon"] = "source.zig",
        [".vue"] = "text.html.vue",
    };
    private static readonly Dictionary<string, string> EmbeddedGrammars = new()
    {
        ["source.zig"] = "zig.tmLanguage.json",
        ["text.html.vue"] = "vue.tmLanguage.json",
    };

    /// <summary>TextMateSharp's grammars and themes, plus the embedded grammars.</summary>
    private sealed class WithEmbeddedGrammars(RegistryOptions inner) : IRegistryOptions
    {
        public IRawGrammar GetGrammar(string scopeName)
        {
            if (!EmbeddedGrammars.TryGetValue(scopeName, out var file)) return inner.GetGrammar(scopeName);
            using var stream = typeof(SyntaxHighlighter).Assembly.GetManifestResourceStream("GitGraph.App.Syntaxes." + file)
                ?? throw new InvalidOperationException($"Missing embedded grammar {file}");
            using var reader = new StreamReader(stream);
            return GrammarReader.ReadGrammarSync(reader);
        }

        public IRawTheme GetTheme(string scopeName) => inner.GetTheme(scopeName);
        public ICollection<string> GetInjections(string scopeName) => inner.GetInjections(scopeName);
        public IRawTheme GetDefaultTheme() => inner.GetDefaultTheme();
    }

    private static Dictionary<int, SyntaxSpan[]> Tokenize(IGrammar grammar, IEnumerable<(int Number, string Text)> lines, CancellationToken ct, out bool complete)
    {
        complete = true;
        var result = new Dictionary<int, SyntaxSpan[]>();
        IStateStack? state = null;
        var spans = new List<SyntaxSpan>();
        foreach (var (number, text) in lines)
        {
            ct.ThrowIfCancellationRequested();
            if (text.Length > MaxLineLength) continue;
            var tokens = grammar.TokenizeLine(text, state, LineTimeLimit);
            // A cold grammar can time out inside a string. Never carry a partial stack into the next line.
            if (tokens is TokenizeLineResult { StoppedEarly: true })
            {
                ct.ThrowIfCancellationRequested();
                tokens = grammar.TokenizeLine(text, state, RetryTimeLimit);
                if (tokens is TokenizeLineResult { StoppedEarly: true })
                {
                    complete = false;
                    continue;
                }
            }
            state = tokens.RuleStack;
            spans.Clear();
            foreach (var token in tokens.Tokens)
            {
                var end = Math.Min(token.EndIndex, text.Length);
                if (end <= token.StartIndex || StyleOf(token.Scopes) is not { } s) continue;
                spans.Add(new SyntaxSpan(token.StartIndex, end - token.StartIndex, s.Dark, s.Light, s.Style, s.Weight));
            }
            if (spans.Count > 0) result[number] = [.. spans];
        }
        return result;
    }

    /// <summary>The colours a scope stack gets; null where neither theme sets a colour, so the text keeps the app's own.</summary>
    private static (Color Dark, Color Light, FontStyle Style, FontWeight Weight)? StyleOf(List<string> scopes)
    {
        var key = string.Join(' ', scopes);
        if (Styles.TryGetValue(key, out var cached)) return cached;
        var dark = Rule(DarkTheme, scopes);
        var light = Rule(LightTheme, scopes);
        (Color, Color, FontStyle, FontWeight)? style = null;
        if (dark.Foreground is { } d && light.Foreground is { } l)
        {
            var fs = dark.FontStyle;
            style = (d, l, (fs & 1) != 0 ? FontStyle.Italic : FontStyle.Normal, (fs & 2) != 0 ? FontWeight.Bold : FontWeight.Normal);
        }
        Styles[key] = style;
        return style;
    }

    private static (Color? Foreground, int FontStyle) Rule(Theme theme, List<string> scopes)
    {
        Color? foreground = null;
        var fontStyle = -1;
        foreach (var rule in theme.Match(scopes))
        {
            if (foreground is null && rule.foreground > 0 && Color.TryParse(theme.GetColor(rule.foreground), out var c)) foreground = c;
            if (fontStyle < 0 && (int)rule.fontStyle >= 0) fontStyle = (int)rule.fontStyle;
        }
        return (foreground, Math.Max(0, fontStyle));
    }
}
