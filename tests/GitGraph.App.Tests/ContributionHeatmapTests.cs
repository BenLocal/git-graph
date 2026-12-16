using Avalonia;
using Avalonia.Headless;
using Avalonia.Media;
using GitGraph.App.Controls;
using GitGraph.App.Services;

namespace GitGraph.App.Tests;

public sealed class ContributionHeatmapTests
{
    private static HeadlessUnitTestSession Ui => TerminalTestApp.Ui;

    public static IEnumerable<object[]> CalendarCases()
    {
        foreach (var date in new[] { "2026-11-01", "2027-01-03", "2028-02-29", "2028-12-31" })
            foreach (var age in new[] { 0, 1, 6, 7, 14, 31, 365 })
                foreach (var scale in new[] { 1.0, 1.6 })
                    yield return [date, age, scale];
    }

    [Theory]
    [MemberData(nameof(CalendarCases))]
    public Task Labels_fit_inside_the_measured_control_at_month_and_year_boundaries(string today, int ageDays, double fontScale) => Ui.Dispatch<bool>(() =>
    {
        var previousScale = FontScale.Current;
        try
        {
            FontScale.Apply(fontScale);
            var clock = new FixedTimeProvider(DateOnly.ParseExact(today, "yyyy-MM-dd"));
            var first = clock.GetUtcNow().AddDays(-ageDays);
            var heatmap = new ContributionHeatmap(clock)
            {
                From = first,
                Days = new Dictionary<DateOnly, int> { [DateOnly.FromDateTime(first.DateTime)] = 3 },
            };
            heatmap.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            heatmap.Arrange(new Rect(heatmap.DesiredSize));
            var drawing = new DrawingGroup();
            using (var context = drawing.Open()) heatmap.Render(context);

            var bounds = drawing.GetBounds();
            Assert.True(bounds.Left >= 0, $"Drawing starts at {bounds.Left}; the legend extends outside the control.");
            Assert.True(bounds.Right <= heatmap.Bounds.Width, $"Drawing ends at {bounds.Right}, beyond width {heatmap.Bounds.Width}.");
            return true;
        }
        finally { FontScale.Apply(previousScale); }
    }, CancellationToken.None);

    private sealed class FixedTimeProvider(DateOnly today) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(today.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }
}
