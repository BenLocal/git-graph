using System.Collections.Concurrent;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Styling;
using AvaloniaEdit;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;
using GitGraph.App.Services;

namespace GitGraph.App.Controls;

/// <summary>
/// Colours a read-only editor's lines with spans from <see cref="SyntaxHighlighter"/>, in the dark or light colours
/// of the editor's theme. One grammar registry serves the diffs, the blame and the code viewer this way.
/// </summary>
/// <param name="spansOf">The spans of a 1-based line number, or null to leave it plain.</param>
public sealed class SyntaxColours(TextEditor editor, Func<int, SyntaxSpan[]?> spansOf) : DocumentColorizingTransformer
{
    private static readonly ConcurrentDictionary<uint, IBrush> Brushes = new();
    private static readonly ConcurrentDictionary<(FontFamily Family, FontStyle Style, FontWeight Weight), Typeface> Typefaces = new();

    protected override void ColorizeLine(DocumentLine line)
    {
        if (spansOf(line.LineNumber) is not { } spans) return;
        var light = editor.ActualThemeVariant == ThemeVariant.Light;
        foreach (var span in spans)
        {
            var start = Math.Min(span.Start, line.Length);
            var end = Math.Min(span.Start + span.Length, line.Length);
            if (end <= start) continue;
            var color = light ? span.Light : span.Dark;
            var brush = Brushes.GetOrAdd(color.ToUInt32(), static (_, c) => new ImmutableSolidColorBrush(c), color);
            ChangeLinePart(line.Offset + start, line.Offset + end, e =>
            {
                e.TextRunProperties.SetForegroundBrush(brush);
                if (span.Style != FontStyle.Normal || span.Weight != FontWeight.Normal)
                {
                    var face = e.TextRunProperties.Typeface;
                    var typeface = Typefaces.GetOrAdd((face.FontFamily, span.Style, span.Weight),
                        static k => new Typeface(k.Family, k.Style, k.Weight));
                    e.TextRunProperties.SetTypeface(typeface);
                }
            });
        }
    }
}
