using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using GitGraph.App.Controls;
using GitGraph.App.Services;
using GitGraph.App.ViewModels;
using GitGraph.App.Views;
using GitGraph.Core.Git;
using GitGraph.Core.Graph;
using GitGraph.Core.Workspaces;
using Lucide.Avalonia;

namespace GitGraph.App.Tests;

public sealed class RenderCacheTests
{
    [Theory]
    [InlineData(BadgeKind.Local, LucideIconKind.GitBranch)]
    [InlineData(BadgeKind.Remote, LucideIconKind.Cloud)]
    [InlineData(BadgeKind.Tag, LucideIconKind.Tag)]
    [InlineData(BadgeKind.Worktree, LucideIconKind.FolderTree)]
    [InlineData(BadgeKind.Stash, LucideIconKind.Archive)]
    public void Ref_badge_maps_each_kind_to_its_icon(BadgeKind kind, LucideIconKind expected)
    {
        using var repo = new TempRepo();
        var host = new FakeHost();
        using var workspace = new WorkspaceViewModel(new WorkspaceConfig { Name = "Badge test" }, host);
        using var tab = new RepoTabViewModel(repo.Path, workspace, host);
        var badge = new RefBadgeViewModel(tab, kind, "main", 0, null, isCurrent: false);
        Assert.Equal(expected, badge.IconKind);
    }

    [Fact]
    public Task GraphCell_and_Avatar_render_across_repeated_passes_and_theme_changes() => TerminalTestApp.Ui.Dispatch<bool>(() =>
    {
        var app = Application.Current!;
        var prevTheme = app.RequestedThemeVariant;
        var prevStyle = AvatarService.Style;
        try
        {
            var rows = new[]
            {
                new GraphRow
                {
                    NodeLane = 0,
                    NodeColor = 0,
                    LaneCount = 2,
                    NodeDashed = true,
                    Segments = [new GraphSegment(SegmentKind.Out, 0, 1, 1, true)],
                },
                new GraphRow
                {
                    NodeLane = 1,
                    NodeColor = 1,
                    LaneCount = 2,
                    IsMerge = true,
                    Segments =
                    [
                        new GraphSegment(SegmentKind.Pass, 0, 0, 0, false),
                        new GraphSegment(SegmentKind.In, 0, 1, 1, false),
                        new GraphSegment(SegmentKind.Out, 1, 0, 1, false),
                    ],
                },
            };

            var cell = new GraphCell { Row = rows[1], IsHead = true, Width = 64, Height = 26 };
            var avatar = new Avatar { Email = "ada@example.com", AuthorName = "Ada Lovelace", Width = 32, Height = 32 };
            var panel = new StackPanel { Children = { cell, avatar } };
            var window = new Window { Width = 200, Height = 200, Content = panel };
            window.Show();
            try
            {
                foreach (var theme in new[] { ThemeVariant.Light, ThemeVariant.Dark })
                {
                    app.RequestedThemeVariant = theme;
                    window.UpdateLayout();
                    foreach (var row in rows)
                    {
                        cell.Row = row;
                        cell.IsHead = !row.NodeDashed;
                        cell.Arrange(new Rect(0, 0, 64, 26));
                        Draw(cell);
                    }

                    foreach (var style in new[] { AvatarService.Initials, AvatarService.Identicons })
                    {
                        AvatarService.Style = style;
                        avatar.Measure(new Size(32, 32));
                        avatar.Arrange(new Rect(0, 0, 32, 32));
                        Draw(avatar);
                        avatar.Arrange(new Rect(0, 0, 40, 40));
                        Draw(avatar);
                    }
                }
            }
            finally { window.Close(); }
            return true;
        }
        finally
        {
            AvatarService.Style = prevStyle;
            app.RequestedThemeVariant = prevTheme;
        }
    }, CancellationToken.None);

    [Fact]
    public async Task BlameMargin_renders_across_theme_and_font_scale_changes()
    {
        using var repo = new TempRepo();
        await TerminalTestApp.Ui.Dispatch<bool>(async () =>
        {
            var app = Application.Current!;
            var prevTheme = app.RequestedThemeVariant;
            var prevScale = FontScale.Current;
            var vm = new FileHistoryViewModel(new GitRepository(repo.Path), "a.txt", null, new FakeHost(), blame: true);
            var window = new FileHistoryWindow { DataContext = vm };
            try
            {
                window.Show();
                await vm.Loads.WhenIdleAsync();
                Dispatcher.UIThread.RunJobs();
                var margin = window.GetVisualDescendants().OfType<BlameMargin>().Single();

                Draw(margin);
                app.RequestedThemeVariant = ThemeVariant.Dark;
                FontScale.Apply(1.3);
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                Draw(margin);
                return true;
            }
            finally
            {
                window.Close();
                FontScale.Apply(prevScale);
                app.RequestedThemeVariant = prevTheme;
            }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30));
    }

    [Fact]
    public Task Charts_render_across_repeated_passes_themes_and_font_scales() => TerminalTestApp.Ui.Dispatch<bool>(() =>
    {
        var app = Application.Current!;
        var prevTheme = app.RequestedThemeVariant;
        var prevScale = FontScale.Current;
        try
        {
            var start = new DateTimeOffset(2026, 1, 4, 0, 0, 0, TimeSpan.Zero);
            var days = new Dictionary<DateOnly, int>
            {
                [DateOnly.FromDateTime(start.DateTime)] = 2,
                [DateOnly.FromDateTime(start.AddDays(8).DateTime)] = 5,
            };
            var weeks = Enumerable.Range(0, 6).Select(i => start.AddDays(7 * i)).ToArray();
            var values = new[] { 1, 4, 2, 7, 0, 3 };

            var heatmap = new ContributionHeatmap { From = start, Days = days };
            var chart = new ActivityChart { Width = 360, Height = 140, ShowGrid = true, Values = values, Weeks = weeks };

            foreach (var theme in new[] { ThemeVariant.Light, ThemeVariant.Dark })
            {
                app.RequestedThemeVariant = theme;
                foreach (var scale in new[] { 1.0, 1.4 })
                {
                    FontScale.Apply(scale);
                    heatmap.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                    heatmap.Arrange(new Rect(heatmap.DesiredSize));
                    Draw(heatmap);
                    Draw(heatmap);

                    chart.Measure(new Size(360, 140));
                    chart.Arrange(new Rect(0, 0, 360, 140));
                    Draw(chart);
                    Draw(chart);
                }
            }
            return true;
        }
        finally
        {
            FontScale.Apply(prevScale);
            app.RequestedThemeVariant = prevTheme;
        }
    }, CancellationToken.None);

    private static void Draw(Avalonia.Controls.Control control)
    {
        var drawing = new DrawingGroup();
        using var context = drawing.Open();
        control.Render(context);
    }
}
