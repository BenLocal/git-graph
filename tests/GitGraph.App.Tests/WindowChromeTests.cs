using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using GitGraph.App.Views;

namespace GitGraph.App.Tests;

/// <summary>Secondary windows share the main window's chrome: no duplicate title bar on Diff/History, FrameBrush on titled windows.</summary>
public sealed class WindowChromeTests
{
    [Fact]
    public Task Diff_and_history_windows_hide_the_duplicate_title_bar() => TerminalTestApp.Ui.Dispatch<bool>(() =>
    {
        var diff = new DiffWindow();
        var history = new FileHistoryWindow();
        try
        {
            Assert.False(diff.IsTitleBarVisible);
            Assert.False(history.IsTitleBarVisible);
            return Task.FromResult(true);
        }
        finally
        {
            diff.Close();
            history.Close();
        }
    }, CancellationToken.None);

    [Theory]
    [InlineData("Dark")]
    [InlineData("Light")]
    public Task Secondary_titled_windows_use_frame_color_for_the_title_bar(string themeName) => TerminalTestApp.Ui.Dispatch<bool>(() =>
    {
        var app = Application.Current!;
        var prev = app.RequestedThemeVariant;
        app.RequestedThemeVariant = themeName == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;
        var win = new KeyboardShortcutsWindow();
        try
        {
            win.Show();
            win.UpdateLayout();

            var frame = ((ISolidColorBrush)app.FindResource("FrameBrush")!).Color;
            var titleBar = Assert.Single(win.GetVisualDescendants().OfType<Border>(), b => b.Name == "PART_TitleBarBackground");
            var actual = Assert.IsAssignableFrom<ISolidColorBrush>(titleBar.Background).Color;
            Assert.Equal(frame, actual);
            return Task.FromResult(true);
        }
        finally
        {
            win.Close();
            app.RequestedThemeVariant = prev;
        }
    }, CancellationToken.None);
}
