using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Styling;
using AvaloniaEdit.Editing;
using AvaloniaEdit.Rendering;
using GitGraph.App.Services;
using GitGraph.App.ViewModels;

namespace GitGraph.App.Controls;

/// <summary>
/// Left margin for the blame editor: draws commit summary and author/date at the start of each run with
/// clean hairline dividers (no alternating row shading) and opens the commit in history when clicked.
/// </summary>
public sealed class BlameMargin : AbstractMargin
{
    private const double MarginWidth = 280;
    private readonly Action<BlameRowViewModel> _onClick;
    private readonly Dictionary<int, (FormattedText? Meta, FormattedText Summary)> _textCache = [];
    private IReadOnlyList<BlameRowViewModel> _rows = [];
    private BlameRowViewModel? _hovered;
    private ThemeVariant? _theme;
    private IPen? _rulePen;
    private IBrush? _textBrush, _mutedBrush;
    private Typeface _typeface;
    private double _cachedWidth = -1;
    private double _cachedFontScale = -1;

    public BlameMargin(Action<BlameRowViewModel> onClick)
    {
        _onClick = onClick;
        Width = MarginWidth;
        Cursor = new Cursor(StandardCursorType.Hand);
        ActualThemeVariantChanged += (_, _) =>
        {
            _theme = null;
            _textCache.Clear();
            InvalidateVisual();
        };
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _theme = null;
        FontScale.Changed += OnFontScaleChanged;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        FontScale.Changed -= OnFontScaleChanged;
    }

    private void OnFontScaleChanged()
    {
        _textCache.Clear();
        InvalidateVisual();
    }

    public void SetRows(IReadOnlyList<BlameRowViewModel> rows)
    {
        _rows = rows;
        _textCache.Clear();
        InvalidateVisual();
    }

    protected override Size MeasureOverride(Size availableSize) => new(MarginWidth, 0);

    private void EnsureResources()
    {
        var theme = ActualThemeVariant;
        if (_theme != theme || _rulePen is null)
        {
            _theme = theme;
            _rulePen = new Pen(BrushOf("RuleBrush", Brushes.Gray), 1);
            _textBrush = BrushOf("TextBrush", Brushes.White);
            _mutedBrush = BrushOf("MutedBrush", Brushes.Gray);
            _typeface = new Typeface(FontFamilyOf());
            _textCache.Clear();
        }
        if (Math.Abs(_cachedWidth - Bounds.Width) > 0.1 || Math.Abs(_cachedFontScale - FontScale.Current) > 0.001)
        {
            _cachedWidth = Bounds.Width;
            _cachedFontScale = FontScale.Current;
            _textCache.Clear();
        }
    }

    public override void Render(DrawingContext context)
    {
        if (TextView is not { VisualLinesValid: true } view || _rows.Count == 0) return;
        EnsureResources();

        var rulePen = _rulePen!;
        var textBrush = _textBrush!;
        var mutedBrush = _mutedBrush!;

        foreach (var line in view.VisualLines)
        {
            var index = line.FirstDocumentLine.LineNumber - 1;
            if ((uint)index >= (uint)_rows.Count) continue;
            var row = _rows[index];
            var y = line.VisualTop - view.VerticalOffset;
            var h = line.Height;

            if (row.IsBlockStart && row.Number > 1)
                context.DrawLine(rulePen, new Point(0, y + 0.5), new Point(Bounds.Width, y + 0.5));

            if (!row.IsBlockStart) continue;

            if (!_textCache.TryGetValue(index, out var entry))
            {
                var meta = row.Meta.Length > 0
                    ? new FormattedText(row.Meta, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, _typeface, 11.5, mutedBrush)
                    : null;
                var metaWidth = meta != null ? meta.Width + 10 : 0;
                var summaryMax = Math.Max(40, Bounds.Width - 22 - metaWidth);
                var summary = new FormattedText(row.Summary, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, _typeface, 12, textBrush)
                {
                    MaxTextWidth = summaryMax,
                    MaxLineCount = 1,
                    Trimming = TextTrimming.CharacterEllipsis,
                };
                entry = (meta, summary);
                _textCache[index] = entry;
            }

            var ty = y + (h - entry.Summary.Height) / 2;
            context.DrawText(entry.Summary, new Point(12, ty));
            if (entry.Meta is { } m)
                context.DrawText(m, new Point(Bounds.Width - 10 - m.Width, y + (h - m.Height) / 2));
        }

        context.DrawLine(rulePen, new Point(Bounds.Width - 0.5, 0), new Point(Bounds.Width - 0.5, Bounds.Height));
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var row = RowAt(e.GetPosition(this).Y);
        if (ReferenceEquals(row, _hovered)) return;
        _hovered = row;
        ToolTip.SetTip(this, row?.Tooltip);
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _hovered = null;
        ToolTip.SetTip(this, null);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (RowAt(e.GetPosition(this).Y) is { } row)
        {
            _onClick(row);
            e.Handled = true;
        }
    }

    private BlameRowViewModel? RowAt(double y)
    {
        if (TextView is not { VisualLinesValid: true } view || _rows.Count == 0) return null;
        var docY = y + view.VerticalOffset;
        var line = view.VisualLines.FirstOrDefault(v => docY >= v.VisualTop && docY < v.VisualTop + v.Height);
        if (line is null) return null;
        var index = line.FirstDocumentLine.LineNumber - 1;
        return (uint)index < (uint)_rows.Count ? _rows[index] : null;
    }

    private IBrush BrushOf(string key, IBrush fallback) =>
        Application.Current?.TryFindResource(key, ActualThemeVariant, out var r) == true && r is IBrush b ? b : fallback;

    private static FontFamily FontFamilyOf() =>
        Application.Current?.TryFindResource("UiFont", out var r) == true && r is FontFamily f ? f : FontFamily.Default;
}
