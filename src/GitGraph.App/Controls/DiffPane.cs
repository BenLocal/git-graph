using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.Styling;
using AvaloniaEdit;
using AvaloniaEdit.Document;
using AvaloniaEdit.Folding;
using AvaloniaEdit.Rendering;
using GitGraph.App.Services;
using GitGraph.Core.Diff;

namespace GitGraph.App.Controls;

/// <summary>
/// One side of a side-by-side diff in a read-only <see cref="TextEditor"/>: changed lines and words get the added or
/// deleted backgrounds, a change with no lines on this side is a line between its neighbours, the current change is
/// outlined, the code takes its syntax colours, and folded unchanged lines show as GitHub's expander rows.
/// </summary>
public sealed class DiffPane
{
    private readonly TextEditor _editor;
    private readonly bool _old;
    private IReadOnlyList<DiffLine> _lines = [];
    private bool[] _validSegments = [];
    private IReadOnlyList<DiffBlock> _blocks = [];
    private DiffSyntax _syntax = DiffSyntax.Empty;
    private DiffBlock? _current;
    private ThemeVariant? _theme;
    private IBrush? _hunkBg, _lineBg, _wordBg, _signal;
    private IPen? _markerPen, _currentPen;

    public DiffPane(TextEditor editor, bool old)
    {
        _editor = editor;
        _old = old;
        TextView = editor.TextArea.TextView;
        TextView.BackgroundRenderers.Add(new Backgrounds(this));
        _note = new LineNoteRenderer(editor);
        TextView.LineTransformers.Add(new SyntaxColours(editor, number =>
            number <= _lines.Count && (_old ? _lines[number - 1].OldLine : _lines[number - 1].NewLine) is { } n ? _syntax.Line(_old, n) : null));
        editor.ActualThemeVariantChanged += (_, _) => ApplyTheme();
        editor.AttachedToVisualTree += (_, _) => _theme = null;
        ApplyTheme();
    }

    public TextView TextView { get; }

    /// <summary>Shows one side's lines; <paramref name="blocks"/> come from <see cref="TextDiff.Blocks"/>.</summary>
    public void Load(IReadOnlyList<DiffLine> lines, IReadOnlyList<DiffBlock> blocks, DiffSyntax syntax)
    {
        _lines = lines;
        var valid = new bool[lines.Count];
        for (var i = 0; i < lines.Count; i++)
        {
            if (lines[i] is not { Kind: DiffLineKind.Added or DiffLineKind.Deleted, Segments: { } segments }) continue;
            var total = 0;
            for (var j = 0; j < segments.Count; j++) total += segments[j].Text.Length;
            valid[i] = total == lines[i].Text.Length;
        }
        _validSegments = valid;
        _blocks = blocks;
        _syntax = syntax;
        _current = null;
        _editor.Document = new TextDocument(string.Join('\n', lines.Select(l => l.Text)));
    }

    // Colouring finishes after the first layout. Keep the document, caret and folds in place.
    internal void ApplySyntax(DiffSyntax syntax)
    {
        if (_syntax == syntax) return;
        _syntax = syntax;
        TextView.Redraw();
    }

    public DiffBlock? Current
    {
        get => _current;
        set
        {
            _current = value;
            TextView.InvalidateLayer(KnownLayer.Background);
        }
    }

    private IReadOnlySet<int> _commentLines = new HashSet<int>();

    /// <summary>The 0-based lines with review comments, marked with a bar at the left edge.</summary>
    public IReadOnlySet<int> CommentLines
    {
        get => _commentLines;
        set
        {
            _commentLines = value;
            TextView.InvalidateLayer(KnownLayer.Background);
        }
    }

    private readonly LineNoteRenderer _note;

    /// <summary>Faint text after the end of a 0-based line, like GitLens's blame of the caret's line.</summary>
    public (int Line, string Text)? Note
    {
        get => _note.Note;
        set => _note.Note = value;
    }

    /// <summary>Where a block starts and ends on this side, in lines.</summary>
    public (int Start, int Count) Span(DiffBlock b) => _old ? (b.OldStart, b.OldCount) : (b.NewStart, b.NewCount);

    /// <summary>The top of 0-based line <paramref name="line"/> in document coordinates; past the end, the bottom.</summary>
    public double Top(int line)
    {
        // Reuse measured positions for visible lines. A fold may break the one-to-one mapping.
        if (TextView.VisualLinesValid && TextView.VisualLines is { Count: > 0 } visible)
        {
            var index = line + 1 - visible[0].FirstDocumentLine.LineNumber;
            if ((uint)index < (uint)visible.Count && visible[index].FirstDocumentLine.LineNumber == line + 1)
                return visible[index].VisualTop;
        }
        return line < TextView.Document.LineCount ? TextView.GetVisualTopByDocumentLine(line + 1) : TextView.DocumentHeight;
    }

    // Block bottoms are ordered even with wrapping and folding. Keep zero-height changes on the boundary.
    internal int FirstBlockAt(double y)
    {
        if (y <= 0 || _blocks.Count == 0 || TextView.DocumentHeight <= 0) return 0;
        // Convert pixels to a document line once, then search entirely in line numbers.
        var line = TextView.GetDocumentLineByVisualTop(Math.Min(y, Math.Max(0, TextView.DocumentHeight - 1))).LineNumber - 1;
        var lo = 0;
        var hi = _blocks.Count;
        while (lo < hi)
        {
            var mid = lo + (hi - lo) / 2;
            var (start, count) = Span(_blocks[mid]);
            if (start + count < line) lo = mid + 1;
            else hi = mid;
        }
        return lo;
    }

    internal IBrush Brush(string key) => _editor.Brush(key);

    private FoldingManager? _folds;

    /// <summary>
    /// Installs folding on the editor, with GitHub's expander rows in place of AvaloniaEdit's boxed placeholder: a
    /// folded stretch is a row on the hunk background with its title, and clicking the row opens it.
    /// </summary>
    public FoldingManager InstallFolds()
    {
        _folds = FoldingManager.Install(_editor.TextArea);
        // Ahead of AvaloniaEdit's generator, which stays: it connects the manager to the view, which collapses the lines.
        var generators = TextView.ElementGenerators;
        generators.Insert(generators.IndexOf(generators.OfType<FoldingElementGenerator>().First()), new FoldRows(this, _folds));
        return _folds;
    }

    public void UninstallFolds()
    {
        if (_folds is null) return;
        foreach (var rows in TextView.ElementGenerators.OfType<FoldRows>().ToList()) TextView.ElementGenerators.Remove(rows);
        FoldingManager.Uninstall(_folds);
        _folds = null;
    }

    private sealed class FoldRows(DiffPane pane, FoldingManager manager) : VisualLineElementGenerator
    {
        public override int GetFirstInterestedOffset(int startOffset) => manager.GetNextFoldedFoldingStart(startOffset);

        public override VisualLineElement? ConstructElement(int offset)
        {
            if (manager.GetFoldingsAt(offset).FirstOrDefault(f => f.IsFolded) is not { } fold) return null;
            var properties = new VisualLineElementTextRunProperties(CurrentContext.GlobalTextRunProperties);
            properties.SetForegroundBrush(pane.Brush("HunkFgBrush"));
            var text = FormattedTextElement.PrepareText(TextFormatter.Current, fold.Title, properties);
            return new FoldRow(fold, text, fold.EndOffset - offset);
        }
    }

    private sealed class FoldRow(FoldingSection fold, TextLine text, int length) : FormattedTextElement(text, length)
    {
        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            if (!e.GetCurrentPoint(null).Properties.IsLeftButtonPressed) return;
            fold.IsFolded = false;
            e.Handled = true;
        }
    }

    private void ApplyTheme()
    {
        _theme = null;
        ResourceBrushes.ApplyEditorTheme(_editor);
        TextView.Redraw();
    }

    private void EnsureThemeResources()
    {
        var theme = _editor.ActualThemeVariant;
        if (_theme == theme && _lineBg != null) return;
        _theme = theme;
        _hunkBg = _editor.Brush("HunkBgBrush");
        _lineBg = _editor.Brush(_old ? "DelBgBrush" : "AddBgBrush");
        _wordBg = _editor.Brush(_old ? "DelWordBgBrush" : "AddWordBgBrush");
        _signal = _editor.Brush("SignalBrush");
        _markerPen = new Pen(_editor.Brush(_old ? "AddFgBrush" : "DelFgBrush"), 2);
        _currentPen = new Pen(_signal, 1.5);
    }

    private sealed class Backgrounds(DiffPane pane) : IBackgroundRenderer
    {
        private readonly TextSegment _segment = new();

        public KnownLayer Layer => KnownLayer.Background;

        private static bool HasFoldedSection(FoldingManager folds, int offset)
        {
            foreach (var f in folds.GetFoldingsAt(offset))
                if (f.IsFolded) return true;
            return false;
        }

        public void Draw(TextView textView, DrawingContext dc)
        {
            if (!textView.VisualLinesValid) return;
            pane.EnsureThemeResources();
            var width = textView.Bounds.Width;
            var scrollTop = textView.VerticalOffset;
            // Folded stretches: GitHub's expander rows, across the whole width.
            if (pane._folds is { } folds)
            {
                var hunk = pane._hunkBg!;
                foreach (var visual in textView.VisualLines)
                    if (HasFoldedSection(folds, visual.FirstDocumentLine.Offset))
                        dc.FillRectangle(hunk, new Rect(0, visual.VisualTop - scrollTop, width, visual.Height));
            }

            var lineBrush = pane._lineBg!;
            var wordBrush = pane._wordBg!;
            foreach (var visual in textView.VisualLines)
            {
                var index = visual.FirstDocumentLine.LineNumber - 1;
                if (index >= pane._lines.Count || pane._lines[index] is not { Kind: DiffLineKind.Added or DiffLineKind.Deleted } line) continue;
                dc.FillRectangle(lineBrush, new Rect(0, visual.VisualTop - scrollTop, width, visual.Height));
                if (!pane._validSegments[index] || line.Segments is not { } segments) continue;
                var offset = visual.FirstDocumentLine.Offset;
                for (var i = 0; i < segments.Count; i++)
                {
                    var s = segments[i];
                    if (s.Changed)
                    {
                        _segment.StartOffset = offset;
                        _segment.Length = s.Text.Length;
                        foreach (var r in BackgroundGeometryBuilder.GetRectsForSegment(textView, _segment))
                            dc.FillRectangle(wordBrush, r);
                    }
                    offset += s.Text.Length;
                }
            }

            // A change with nothing on this side: a line where the other side's lines would be.
            var marker = pane._markerPen!;
            for (var i = pane.FirstBlockAt(scrollTop - 1); i < pane._blocks.Count; i++)
            {
                var b = pane._blocks[i];
                var (start, count) = pane.Span(b);
                var y = pane.Top(start) - scrollTop;
                if (y > textView.Bounds.Height + 1) break;
                if (!b.Changed || count > 0) continue;
                dc.DrawLine(marker, new Point(0, y), new Point(width, y));
            }

            if (pane._commentLines.Count > 0)
            {
                var brush = pane._signal!;
                foreach (var visual in textView.VisualLines)
                    if (pane._commentLines.Contains(visual.FirstDocumentLine.LineNumber - 1))
                        dc.FillRectangle(brush, new Rect(0, visual.VisualTop - scrollTop, 3, visual.Height));
            }

            if (pane._current is { } current)
            {
                var (start, count) = pane.Span(current);
                var top = pane.Top(start) - scrollTop;
                var bottom = pane.Top(start + count) - scrollTop;
                var pen = pane._currentPen!;
                dc.DrawLine(pen, new Point(0, top), new Point(width, top));
                if (count > 0) dc.DrawLine(pen, new Point(0, bottom), new Point(width, bottom));
            }
        }
    }
}
