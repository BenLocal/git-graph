using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using GitGraph.App.Views;

namespace GitGraph.App.Tests;

/// <summary>Context menu surfaces and text stay legible in Dark (Night) theme, including on ref badges.</summary>
public sealed class MenuThemeTests
{
    [Theory]
    [InlineData("tag")]
    [InlineData("local")]
    [InlineData("remote")]
    public Task Ref_menu_on_badge_keeps_legible_surface_and_text_in_dark_theme(string kind) => TerminalTestApp.Ui.Dispatch<bool>(async () =>
    {
        var app = Application.Current!;
        var prevTheme = app.RequestedThemeVariant;
        app.RequestedThemeVariant = ThemeVariant.Dark;

        var view = new RepoTabView();
        var flyout = Assert.IsType<MenuFlyout>(view.Resources["RefMenu"]);
        var badge = new Border { Classes = { "badge", kind }, ContextFlyout = flyout };
        var host = new StackPanel { Children = { view, badge } };
        var window = new Window { Width = 600, Height = 400, Content = host };
        try
        {
            window.Show();
            window.UpdateLayout();

            var canvas = ((ISolidColorBrush)app.FindResource("CanvasBrush")!).Color;
            var overlay = ((ISolidColorBrush)app.FindResource("OverlayBrush")!).Color;
            var edge = ((ISolidColorBrush)app.FindResource("ControlEdgeBrush")!).Color;
            var text = ((ISolidColorBrush)app.FindResource("TextBrush")!).Color;
            var delFg = ((ISolidColorBrush)app.FindResource("DelFgBrush")!).Color;
            var hoverWash = ((ISolidColorBrush)app.FindResource("HoverWashBrush")!).Color;
            var delBg = ((ISolidColorBrush)app.FindResource("DelBgBrush")!).Color;

            // Menu surface in Night mode must be clearly lifted above the commit-list canvas.
            Assert.True(overlay.R - canvas.R >= 10 && overlay.G - canvas.G >= 10 && overlay.B - canvas.B >= 10,
                $"Expected Dark OverlayColor ({overlay}) to stand out from CanvasColor ({canvas}).");

            flyout.ShowAt(badge);
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);

            var items = flyout.Items.OfType<MenuItem>().ToList();
            var presenter = items[0].GetVisualAncestors().OfType<MenuFlyoutPresenter>().FirstOrDefault();
            Assert.NotNull(presenter);

            var layoutRoot = Assert.Single(presenter.GetVisualDescendants().OfType<Border>(), b => b.Name == "LayoutRoot");
            Assert.Equal(overlay, Assert.IsAssignableFrom<ISolidColorBrush>(layoutRoot.Background).Color);
            Assert.Equal(edge, Assert.IsAssignableFrom<ISolidColorBrush>(layoutRoot.BorderBrush).Color);

            // Badge dark-on-lane text styles must not leak into the flyout's menu item text.
            var copyItem = Assert.Single(items, i => (string?)i.Header == "Copy name");
            var normalText = Assert.Single(copyItem.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Copy name");
            Assert.Equal(text, Assert.IsAssignableFrom<ISolidColorBrush>(normalText.Foreground).Color);

            var normalHover = Assert.Single(copyItem.GetVisualDescendants().OfType<Border>(), b => b.Name == "HoverBackground");
            Assert.Equal(hoverWash, Assert.IsAssignableFrom<ISolidColorBrush>(normalHover.Background).Color);

            var dangerItem = Assert.Single(items, i => i.Classes.Contains("danger") && (string?)i.Header == "Delete…");
            dangerItem.IsVisible = true;
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
            var dangerText = Assert.Single(dangerItem.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Delete…");
            Assert.Equal(delFg, Assert.IsAssignableFrom<ISolidColorBrush>(dangerText.Foreground).Color);

            var dangerHover = Assert.Single(dangerItem.GetVisualDescendants().OfType<Border>(), b => b.Name == "HoverBackground");
            Assert.Equal(delBg, Assert.IsAssignableFrom<ISolidColorBrush>(dangerHover.Background).Color);

            flyout.Hide();

            var ctx = new ContextMenu { Items = { new MenuItem { Header = "Copy" } } };
            ctx.Open(view);
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
            Assert.Equal(overlay, Assert.IsAssignableFrom<ISolidColorBrush>(ctx.Background).Color);
            Assert.Equal(edge, Assert.IsAssignableFrom<ISolidColorBrush>(ctx.BorderBrush).Color);
            ctx.Close();

            return true;
        }
        finally
        {
            window.Close();
            app.RequestedThemeVariant = prevTheme;
        }
    }, CancellationToken.None);
}
