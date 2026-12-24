using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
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

    public void Attach(DiffPane left, DiffPane right)
    {
        _left = left;
        _right = right;
        foreach (var view in new[] { left.TextView, right.TextView })
        {
            view.ScrollOffsetChanged += (_, _) => InvalidateVisual();
            view.VisualLinesChanged += (_, _) => InvalidateVisual();
        }
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
    }

    public void Load(IReadOnlyList<DiffBlock> blocks)
    {
        _blocks = blocks;
        InvalidateVisual();
    }

    public override void Render(DrawingContext dc)
    {
        if (_left is null || _right is null) return;
        var width = Bounds.Width;
        dc.FillRectangle(this.Brush("CanvasBrush"), new Rect(Bounds.Size));
        // Each side's text area may sit lower than this strip's top (the editors' padding); measure from there.
        var leftTop = (_left.TextView.TranslatePoint(default, this)?.Y ?? 0) - _left.TextView.VerticalOffset;
        var rightTop = (_right.TextView.TranslatePoint(default, this)?.Y ?? 0) - _right.TextView.VerticalOffset;
        using var clip = dc.PushClip(new Rect(Bounds.Size));
        // A band may cross the viewport even when its two ends are off screen on opposite sides.
        var first = Math.Min(_left.FirstBlockAt(-leftTop), _right.FirstBlockAt(-rightTop));
        (IBrush Fill, Pen Edge) Style(string fill, string edge) => (this.Brush(fill), new Pen(this.Brush(edge), 1));
        (IBrush Fill, Pen Edge)? added = null, deleted = null, replaced = null;
        for (var i = first; i < _blocks.Count; i++)
        {
            var b = _blocks[i];
            if (!b.Changed) continue;
            var (l1, l2) = Edges(_left, _left.Span(b), leftTop);
            var (r1, r2) = Edges(_right, _right.Span(b), rightTop);
            if (Math.Max(l2, r2) < 0) continue;
            if (Math.Min(l1, r1) > Bounds.Height) break;

            var style = b.OldCount == 0 ? added ??= Style("AddBgBrush", "AddFgBrush")
                : b.NewCount == 0 ? deleted ??= Style("DelBgBrush", "DelFgBrush")
                : replaced ??= Style("HunkBgBrush", "HunkFgBrush");
            var pen = ReferenceEquals(b, _left.Current) ? new Pen(this.Brush("SignalBrush"), 1.5) : style.Edge;
            // Aligned replacements have straight edges and need no Bezier path.
            if (l1 == r1 && l2 == r2)
            {
                dc.DrawRectangle(style.Fill, pen, new Rect(0, l1, width, l2 - l1));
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
            dc.DrawGeometry(style.Fill, pen, band);
        }
    }

    // Top and bottom of a block's lines on one side, in this strip's coordinates.
    private static (double Top, double Bottom) Edges(DiffPane pane, (int Start, int Count) span, double origin)
    {
        return (pane.Top(span.Start) + origin, pane.Top(span.Start + span.Count) + origin);
    }
}
