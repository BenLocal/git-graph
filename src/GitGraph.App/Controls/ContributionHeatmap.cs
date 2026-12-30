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
/// Commits per day as a calendar of rounded squares, one column per week, like Claude Code's /stats and
/// GitHub's contribution graph. Shades of the signal colour show how busy a day was; hovering a day names it.
/// </summary>
public sealed class ContributionHeatmap : Control
{
    public static readonly StyledProperty<IReadOnlyDictionary<DateOnly, int>?> DaysProperty =
        AvaloniaProperty.Register<ContributionHeatmap, IReadOnlyDictionary<DateOnly, int>?>(nameof(Days));

    /// <summary>The first day to show; at most the last 53 weeks are drawn.</summary>
    public static readonly StyledProperty<DateTimeOffset?> FromProperty =
        AvaloniaProperty.Register<ContributionHeatmap, DateTimeOffset?>(nameof(From));

    private const double Cell = 12, Gap = 3, Left = 30, Top = 18, LegendHeight = 24;
    private const int MaxWeeks = 53;
    private static readonly Typeface LabelTypeface = new(FontFamily.Default);
    private readonly TimeProvider _clock;
    private (int Week, int Day) _hover = (-1, -1);
    private IReadOnlyDictionary<DateOnly, int>? _stepsDays;
    private int[] _steps = [1, 1, 1];
    private ThemeVariant? _theme;
    private IBrush[]? _shades;
    private IPen? _hoverPen;
    private ThemeVariant? _textTheme;
    private double _textFontScale = -1;
    private FormattedText? _mon, _wed, _fri, _less, _more;
    private double _legendWidth;
    private (DateOnly Start, int Weeks, ThemeVariant? Theme, double Scale) _monthsKey;
    private List<(double X, FormattedText Text)> _monthLabels = [];

    static ContributionHeatmap()
    {
        AffectsRender<ContributionHeatmap>(DaysProperty, FromProperty);
        AffectsMeasure<ContributionHeatmap>(DaysProperty, FromProperty);
    }

    public ContributionHeatmap() : this(TimeProvider.System) { }

    public ContributionHeatmap(TimeProvider clock)
    {
        _clock = clock;
        ActualThemeVariantChanged += (_, _) =>
        {
            _theme = null;
            _textTheme = null;
            InvalidateVisual();
        };
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _theme = null;
        _textTheme = null;
        FontScale.Changed += OnFontScaleChanged;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        FontScale.Changed -= OnFontScaleChanged;
    }

    private void OnFontScaleChanged()
    {
        InvalidateMeasure();
        InvalidateVisual();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == DaysProperty) _stepsDays = null;
    }

    private DateOnly Today => DateOnly.FromDateTime(_clock.GetLocalNow().DateTime);

    public IReadOnlyDictionary<DateOnly, int>? Days { get => GetValue(DaysProperty); set => SetValue(DaysProperty, value); }
    public DateTimeOffset? From { get => GetValue(FromProperty); set => SetValue(FromProperty, value); }

    /// <summary>The Sunday the first column starts on, and how many columns end at this week.</summary>
    private (DateOnly Start, int Weeks) Range()
    {
        var today = Today;
        var thisWeek = today.AddDays(-(int)today.DayOfWeek);
        var from = From is { } f ? DateOnly.FromDateTime(f.DateTime)
            : Days is { Count: > 0 } d ? d.Keys.Min() : thisWeek;
        var weeks = Math.Clamp((thisWeek.DayNumber - from.AddDays(-(int)from.DayOfWeek).DayNumber) / 7 + 1, 1, MaxWeeks);
        return (thisWeek.AddDays(-7 * (weeks - 1)), weeks);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var (start, weeks) = Range();
        EnsureStaticText();
        var width = Left + Math.Max(weeks * (Cell + Gap), _legendWidth + Gap);
        var labelRight = GetMonthLabels(start, weeks).Max(label => label.X + label.Text.Width);
        return new Size(Math.Max(width, labelRight), Top + 7 * (Cell + Gap) + LegendHeight);
    }

    private FormattedText BuildText(string text, IBrush muted) => new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
        LabelTypeface, FontScale.Of(10.5), muted);

    private void EnsureStaticText()
    {
        var theme = ActualThemeVariant;
        var scale = FontScale.Current;
        if (_textTheme == theme && Math.Abs(_textFontScale - scale) < 0.001 && _less != null) return;
        _textTheme = theme;
        _textFontScale = scale;
        var muted = this.Brush("MutedBrush", Brushes.Gray);
        _mon = BuildText("Mon", muted);
        _wed = BuildText("Wed", muted);
        _fri = BuildText("Fri", muted);
        _less = BuildText("Less", muted);
        _more = BuildText("More", muted);
        _legendWidth = _less.Width + 6 + 5 * (Cell + Gap) - Gap + 6 + _more.Width;
    }

    private List<(double X, FormattedText Text)> GetMonthLabels(DateOnly start, int weeks)
    {
        var theme = ActualThemeVariant;
        var scale = FontScale.Current;
        var key = (start, weeks, theme, scale);
        if (_monthsKey == key) return _monthLabels;
        _monthsKey = key;
        var muted = this.Brush("MutedBrush", Brushes.Gray);
        var list = new List<(double X, FormattedText Text)>();
        var lastLabelRight = double.NegativeInfinity;
        for (var w = 0; w < weeks; w++)
        {
            var weekStart = start.AddDays(7 * w);
            if (w != 0 && weekStart.Month == weekStart.AddDays(-7).Month) continue;
            var x = Left + w * (Cell + Gap);
            if (x < lastLabelRight + 6) continue;
            var label = BuildText(weekStart.ToString(weekStart.Month == 1 ? "MMM yyyy" : "MMM", CultureInfo.InvariantCulture), muted);
            lastLabelRight = x + label.Width;
            list.Add((x, label));
        }
        _monthLabels = list;
        return list;
    }

    private void EnsureSteps()
    {
        if (ReferenceEquals(_stepsDays, Days)) return;
        _stepsDays = Days;
        var counts = (Days?.Values ?? []).Where(c => c > 0).OrderBy(c => c).ToList();
        int Q(double p) => counts.Count == 0 ? 1 : counts[(int)Math.Min(counts.Count - 1, p * counts.Count)];
        _steps = [Q(0.25), Q(0.5), Q(0.75)];
    }

    /// <summary>Five shades: none, then four steps up to the busiest days (quartiles of the days with commits).</summary>
    private void EnsureThemeResources()
    {
        var theme = ActualThemeVariant;
        if (_theme == theme && _shades != null) return;
        _theme = theme;
        // Green, as on a GitHub profile.
        var signal = (this.Brush("PrimaryBrush", Brushes.Gray) as ISolidColorBrush)?.Color ?? Colors.Green;
        _shades =
        [
            this.Brush("RaisedBrush", Brushes.Gray),
            new ImmutableSolidColorBrush(signal, 0.3), new ImmutableSolidColorBrush(signal, 0.5),
            new ImmutableSolidColorBrush(signal, 0.75), new ImmutableSolidColorBrush(signal, 1),
        ];
        _hoverPen = new Pen(this.Brush("TextBrush", Brushes.Gray), 1.2);
    }

    private static int Level(int count, int[] steps) =>
        count <= 0 ? 0 : count <= steps[0] ? 1 : count <= steps[1] ? 2 : count <= steps[2] ? 3 : 4;

    public override void Render(DrawingContext ctx)
    {
        var (start, weeks) = Range();
        EnsureSteps();
        EnsureThemeResources();
        EnsureStaticText();
        var shades = _shades!;
        var steps = _steps;
        var today = Today;

        ctx.DrawText(_mon!, new Point(0, Top + 1 * (Cell + Gap) - 1));
        ctx.DrawText(_wed!, new Point(0, Top + 3 * (Cell + Gap) - 1));
        ctx.DrawText(_fri!, new Point(0, Top + 5 * (Cell + Gap) - 1));

        foreach (var label in GetMonthLabels(start, weeks))
            ctx.DrawText(label.Text, new Point(label.X, 0));

        for (var w = 0; w < weeks; w++)
        {
            var weekStart = start.AddDays(7 * w);
            var x = Left + w * (Cell + Gap);
            for (var d = 0; d < 7; d++)
            {
                var day = weekStart.AddDays(d);
                if (day > today) break;
                var count = Days != null && Days.TryGetValue(day, out var c) ? c : 0;
                var rect = new Rect(x, Top + d * (Cell + Gap), Cell, Cell);
                ctx.DrawRectangle(shades[Level(count, steps)], null, new RoundedRect(rect, 2.5));
                if (_hover == (w, d))
                    ctx.DrawRectangle(null, _hoverPen, new RoundedRect(rect.Deflate(0.6), 2.5));
            }
        }

        // Short histories need more room for the legend than for the calendar columns.
        var more = _more!;
        var y = Top + 7 * (Cell + Gap) + 6;
        var right = Left + Math.Max(weeks * (Cell + Gap) - Gap, _legendWidth);
        var xEnd = right - more.Width;
        ctx.DrawText(more, new Point(xEnd, y - 1));
        var sx = xEnd - 6 - 5 * (Cell + Gap) + Gap;
        for (var i = 0; i < 5; i++)
            ctx.DrawRectangle(shades[i], null, new RoundedRect(new Rect(sx + i * (Cell + Gap), y, Cell, Cell), 2.5));
        var less = _less!;
        ctx.DrawText(less, new Point(sx - 6 - less.Width, y - 1));
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var p = e.GetPosition(this);
        var (start, weeks) = Range();
        var w = (int)Math.Floor((p.X - Left) / (Cell + Gap));
        var d = (int)Math.Floor((p.Y - Top) / (Cell + Gap));
        var hit = w >= 0 && w < weeks && d >= 0 && d < 7 && p.X >= Left && p.Y >= Top ? (w, d) : (-1, -1);
        var day = hit.Item1 < 0 ? default : start.AddDays(7 * w + d);
        if (hit.Item1 >= 0 && day > Today) hit = (-1, -1);
        if (hit == _hover) return;
        _hover = hit;
        InvalidateVisual();
        if (hit.Item1 < 0)
        {
            ToolTip.SetIsOpen(this, false);
            return;
        }
        var count = Days != null && Days.TryGetValue(day, out var c) ? c : 0;
        var what = count == 0 ? "No commits" : count == 1 ? "1 commit" : $"{count:N0} commits";
        ToolTip.SetTip(this, $"{what} on {day.ToString("ddd d MMM yyyy", CultureInfo.InvariantCulture)}");
        ToolTip.SetIsOpen(this, true);
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _hover = (-1, -1);
        ToolTip.SetIsOpen(this, false);
        InvalidateVisual();
    }
}
