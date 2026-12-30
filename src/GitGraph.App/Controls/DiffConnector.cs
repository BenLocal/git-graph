using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using GitGraph.Core.Diff;

namespace GitGraph.App.Controls;

/// <summary>
/// The strip between the two sides of a diff: each change is a band from its lines on the left to its lines on the
/// right, as in Meld and WinMerge, so a change can be followed across even where the sides have scrolled apart.
/// </summary>
public sealed class DiffConnector : Control
{
    private DiffPane? _left, _right;
    private IReadOnlyList<DiffBlock> _blocks = [];
    private ThemeVariant? _theme;
    private IBrush? _canvas, _addBg, _delBg, _hunkBg;
    private IPen? _addEdge, _delEdge, _hunkEdge, _signalPen;

    public void Attach(DiffPane left, DiffPane right)
    {
        _left = left;
        _right = right;
        foreach (var view in new[] { left.TextView, right.TextView })
        {
            view.ScrollOffsetChanged += (_, _) => InvalidateVisual();
            view.VisualLinesChanged += (_, _) => InvalidateVisual();
        }
        ActualThemeVariantChanged += (_, _) =>
        {
            _theme = null;
            InvalidateVisual();
        };
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _theme = null;
    }

    private void EnsureThemeResources()
    {
        var theme = ActualThemeVariant;
        if (_theme == theme && _canvas != null) return;
        _theme = theme;
        _canvas = this.Brush("CanvasBrush");
        _addBg = this.Brush("AddBgBrush");
        _delBg = this.Brush("DelBgBrush");
        _hunkBg = this.Brush("HunkBgBrush");
        _addEdge = new Pen(this.Brush("AddFgBrush"), 1);
        _delEdge = new Pen(this.Brush("DelFgBrush"), 1);
        _hunkEdge = new Pen(this.Brush("HunkFgBrush"), 1);
        _signalPen = new Pen(this.Brush("SignalBrush"), 1.5);
    }

    public void Load(IReadOnlyList<DiffBlock> blocks)
    {
        _blocks = blocks;
        InvalidateVisual();
    }

    public override void Render(DrawingContext dc)
    {
        if (_left is null || _right is null) return;
        EnsureThemeResources();
        var width = Bounds.Width;
        dc.FillRectangle(_canvas!, new Rect(Bounds.Size));
        // Each side's text area may sit lower than this strip's top (the editors' padding); measure from there.
        var leftTop = (_left.TextView.TranslatePoint(default, this)?.Y ?? 0) - _left.TextView.VerticalOffset;
        var rightTop = (_right.TextView.TranslatePoint(default, this)?.Y ?? 0) - _right.TextView.VerticalOffset;
        using var clip = dc.PushClip(new Rect(Bounds.Size));
        // A band may cross the viewport even when its two ends are off screen on opposite sides.
        var first = Math.Min(_left.FirstBlockAt(-leftTop), _right.FirstBlockAt(-rightTop));
        for (var i = first; i < _blocks.Count; i++)
        {
            var b = _blocks[i];
            if (!b.Changed) continue;
            var (l1, l2) = Edges(_left, _left.Span(b), leftTop);
            var (r1, r2) = Edges(_right, _right.Span(b), rightTop);
            if (Math.Max(l2, r2) < 0) continue;
            if (Math.Min(l1, r1) > Bounds.Height) break;

            var (fill, edge) = b.OldCount == 0 ? (_addBg!, _addEdge!)
                : b.NewCount == 0 ? (_delBg!, _delEdge!)
                : (_hunkBg!, _hunkEdge!);
            var pen = ReferenceEquals(b, _left.Current) ? _signalPen! : edge;
            // Aligned replacements have straight edges and need no Bezier path.
            if (l1 == r1 && l2 == r2)
            {
                dc.DrawRectangle(fill, pen, new Rect(0, l1, width, l2 - l1));
                continue;
            }
            var mid = width / 2;
            var band = new StreamGeometry();
            using (var g = band.Open())
            {
                g.BeginFigure(new Point(0, l1), true);
                g.CubicBezierTo(new Point(mid, l1), new Point(mid, r1), new Point(width, r1));
                g.LineTo(new Point(width, r2));
                g.CubicBezierTo(new Point(mid, r2), new Point(mid, l2), new Point(0, l2));
                g.EndFigure(true);
            }
            dc.DrawGeometry(fill, pen, band);
        }
    }

    // Top and bottom of a block's lines on one side, in this strip's coordinates.
    private static (double Top, double Bottom) Edges(DiffPane pane, (int Start, int Count) span, double origin)
    {
        return (pane.Top(span.Start) + origin, pane.Top(span.Start + span.Count) + origin);
    }
}
