using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Styling;
using GitGraph.App.Services;

namespace GitGraph.App.Controls;

/// <summary>
/// Weekly commit counts as rounded bars. The bar under the pointer brightens and its week shows in a tooltip.
/// With <see cref="ShowGrid"/>, faint gridlines carry value labels; with <see cref="Weeks"/>, months label the
/// bottom. Several charts can share <see cref="Maximum"/> so their heights compare.
/// </summary>
public sealed class ActivityChart : Control
{
    public static readonly StyledProperty<IReadOnlyList<int>?> ValuesProperty =
        AvaloniaProperty.Register<ActivityChart, IReadOnlyList<int>?>(nameof(Values));

    public static readonly StyledProperty<double> MaximumProperty =
        AvaloniaProperty.Register<ActivityChart, double>(nameof(Maximum));

    public static readonly StyledProperty<IBrush?> StrokeProperty =
        AvaloniaProperty.Register<ActivityChart, IBrush?>(nameof(Stroke));

    public static readonly StyledProperty<IReadOnlyList<DateTimeOffset>?> WeeksProperty =
        AvaloniaProperty.Register<ActivityChart, IReadOnlyList<DateTimeOffset>?>(nameof(Weeks));

    public static readonly StyledProperty<bool> ShowGridProperty =
        AvaloniaProperty.Register<ActivityChart, bool>(nameof(ShowGrid));

    private static readonly ImmutableDashStyle GridDash = new([3, 3], 0);
    private static readonly Typeface LabelTypeface = new(FontFamily.Default);

    private int _hover = -1;
    private ThemeVariant? _theme;
    private IBrush? _strokeSource;
    private IBrush? _mutedBrush;
    private IPen? _zeroGridPen, _dashedGridPen;
    private IBrush? _restDefault, _restDimmed, _hot;
    private (double Max, ThemeVariant? Theme, double Scale) _gridKey;
    private FormattedText[]? _gridLabels;
    private (IReadOnlyList<DateTimeOffset>? Weeks, double Left, double Slot, double Width, ThemeVariant? Theme, double Scale) _monthsKey;
    private List<(double X, FormattedText Text)> _monthLabels = [];

    static ActivityChart()
    {
        AffectsRender<ActivityChart>(ValuesProperty, MaximumProperty, StrokeProperty, WeeksProperty, ShowGridProperty);
    }

    public ActivityChart()
    {
        ActualThemeVariantChanged += (_, _) =>
        {
            _theme = null;
            InvalidateVisual();
        };
        Background = Brushes.Transparent;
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

    private void OnFontScaleChanged() => InvalidateVisual();

    public IReadOnlyList<int>? Values { get => GetValue(ValuesProperty); set => SetValue(ValuesProperty, value); }
    public double Maximum { get => GetValue(MaximumProperty); set => SetValue(MaximumProperty, value); }
    public IBrush? Stroke { get => GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }
    public IReadOnlyList<DateTimeOffset>? Weeks { get => GetValue(WeeksProperty); set => SetValue(WeeksProperty, value); }
    public bool ShowGrid { get => GetValue(ShowGridProperty); set => SetValue(ShowGridProperty, value); }

    /// <summary>Hit-testing needs a background even where no bar is drawn.</summary>
    public IBrush? Background { get; set; }

    private const double AxisHeight = 18;
    private double GutterWidth => ShowGrid ? 30 : 0;

    private (double Left, double Width, double Height, double Slot, double Max) Layout()
    {
        var values = Values ?? [];
        var left = GutterWidth;
        var width = Math.Max(0, Bounds.Width - left);
        var height = Math.Max(0, Bounds.Height - (Weeks is { Count: > 0 } ? AxisHeight : 0));
        var slot = values.Count == 0 ? 0 : width / values.Count;
        var max = Maximum > 0 ? Maximum : Math.Max(1, values.Count == 0 ? 1 : values.Max());
        return (left, width, height, slot, NiceCeiling(max));
    }

    /// <summary>Rounds the top of the scale up to 1, 2 or 5 × 10ⁿ, so gridline labels are round numbers.</summary>
    private static double NiceCeiling(double v)
    {
        if (v <= 4) return Math.Max(1, Math.Ceiling(v));
        var p = Math.Pow(10, Math.Floor(Math.Log10(v)));
        foreach (var m in new[] { 1.0, 2, 2.5, 5, 10 })
            if (m * p >= v) return m * p;
        return 10 * p;
    }

    private void EnsureThemeResources()
    {
        var theme = ActualThemeVariant;
        if (_theme == theme && ReferenceEquals(_strokeSource, Stroke) && _hot != null) return;
        _theme = theme;
        _strokeSource = Stroke;
        var rule = this.Brush("RuleBrush", Brushes.Gray);
        _mutedBrush = this.Brush("MutedBrush", Brushes.Gray);
        _zeroGridPen = new Pen(rule, 1);
        _dashedGridPen = new Pen(rule, 1, GridDash);
        var color = (Stroke as ISolidColorBrush)?.Color ?? ((this.Brush("SignalBrush", Brushes.Gray) as ISolidColorBrush)?.Color ?? Colors.Orange);
        _restDefault = new ImmutableSolidColorBrush(color, 0.85);
        _restDimmed = new ImmutableSolidColorBrush(color, 0.55);
        _hot = new ImmutableSolidColorBrush(color);
        _gridLabels = null;
        _monthsKey = default;
    }

    private FormattedText[] GetGridLabels(double max)
    {
        var key = (max, ActualThemeVariant, FontScale.Current);
        if (_gridLabels != null && _gridKey == key) return _gridLabels;
        _gridKey = key;
        var size = FontScale.Of(10.5);
        var muted = _mutedBrush!;
        _gridLabels =
        [
            new FormattedText("0", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, LabelTypeface, size, muted),
            new FormattedText((0.5 * max).ToString("0.#", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, LabelTypeface, size, muted),
            new FormattedText(max.ToString("0.#", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, LabelTypeface, size, muted),
        ];
        return _gridLabels;
    }

    private List<(double X, FormattedText Text)> GetMonthLabels(IReadOnlyList<DateTimeOffset> weeks, double left, double slot)
    {
        var key = (weeks, left, slot, Bounds.Width, ActualThemeVariant, FontScale.Current);
        if (_monthsKey == key) return _monthLabels;
        _monthsKey = key;
        var size = FontScale.Of(10.5);
        var muted = _mutedBrush!;
        var list = new List<(double X, FormattedText Text)>();
        var lastRight = double.NegativeInfinity;
        for (var i = 0; i < weeks.Count; i++)
        {
            if (i > 0 && weeks[i].Month == weeks[i - 1].Month) continue;
            var format = weeks[i].Month == 1 || i == 0 ? "MMM yyyy" : "MMM";
            var text = new FormattedText(weeks[i].ToString(format, CultureInfo.InvariantCulture), CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight, LabelTypeface, size, muted);
            var x = Math.Min(left + i * slot, Bounds.Width - text.Width);
            if (x < lastRight + 12) continue;
            list.Add((x, text));
            lastRight = x + text.Width;
        }
        _monthLabels = list;
        return list;
    }

    public override void Render(DrawingContext ctx)
    {
        var values = Values;
        if (values is null || values.Count == 0) return;
        var (left, width, height, slot, max) = Layout();
        if (width <= 0 || height <= 4) return;
        EnsureThemeResources();
        ctx.FillRectangle(Background ?? Brushes.Transparent, new Rect(Bounds.Size));

        if (ShowGrid)
        {
            var labels = GetGridLabels(max);
            // Gridlines at 0, half and the top, with their values in the gutter.
            for (var i = 0; i < 3; i++)
            {
                var f = i * 0.5;
                var y = Math.Round(height - f * (height - 4)) - 0.5;
                ctx.DrawLine(i == 0 ? _zeroGridPen! : _dashedGridPen!, new Point(left, y), new Point(left + width, y));
                var label = labels[i];
                ctx.DrawText(label, new Point(left - 6 - label.Width, y - label.Height / 2));
            }
        }

        var rest = _hover >= 0 ? _restDimmed! : _restDefault!;
        var hot = _hot!;
        var barWidth = Math.Max(1, slot * (slot > 6 ? 0.68 : 0.8));
        var radius = Math.Min(3, barWidth / 2);
        for (var i = 0; i < values.Count; i++)
        {
            if (values[i] <= 0) continue;
            var h = Math.Max(2, values[i] / max * (height - 4));
            var x = left + i * slot + (slot - barWidth) / 2;
            var bar = new Rect(x, height - h, barWidth, h);
            // Rounded top, square bottom: a rounded rectangle with its lower corners covered.
            ctx.DrawRectangle(i == _hover ? hot : rest, null, new RoundedRect(bar, radius, radius, 0, 0));
        }

        if (Weeks is { Count: > 0 } weeks)
            foreach (var (x, text) in GetMonthLabels(weeks, left, slot))
                ctx.DrawText(text, new Point(x, height + 4));
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var values = Values;
        if (values is null || values.Count == 0) return;
        var (left, _, _, slot, _) = Layout();
        var i = slot <= 0 ? -1 : (int)((e.GetPosition(this).X - left) / slot);
        if (i < 0 || i >= values.Count) i = -1;
        if (i == _hover) return;
        _hover = i;
        InvalidateVisual();
        ToolTip.SetTip(this, i < 0 ? null : Describe(i, values[i]));
        ToolTip.SetIsOpen(this, i >= 0);
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _hover = -1;
        ToolTip.SetIsOpen(this, false);
        InvalidateVisual();
    }

    private string Describe(int i, int count)
    {
        var commits = count == 1 ? "1 commit" : $"{count:N0} commits";
        return Weeks is { } weeks && i < weeks.Count
            ? $"{commits} in the week of {weeks[i].ToString("d MMM yyyy", CultureInfo.InvariantCulture)}"
            : commits;
    }
}
