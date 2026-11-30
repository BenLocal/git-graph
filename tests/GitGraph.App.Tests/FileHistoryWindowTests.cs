using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AvaloniaEdit;
using GitGraph.App.ViewModels;
using GitGraph.App.Views;
using GitGraph.Core.Git;

namespace GitGraph.App.Tests;

/// <summary>Keys in the file history and blame window.</summary>
public sealed class FileHistoryWindowTests
{
    [Fact]
    public async Task Escape_closes_the_blame_window_with_text_selected()
    {
        using var temp = new TempRepo();
        var closed = await TerminalTestApp.Ui.Dispatch(async () =>
        {
            var vm = new FileHistoryViewModel(new GitRepository(temp.Path), "a.txt", null, new FakeHost(), blame: true);
            var window = new FileHistoryWindow { DataContext = vm };
            var closed = false;
            window.Closed += (_, _) => closed = true;
            window.Show();
            await vm.Loads.WhenIdleAsync();
            Dispatcher.UIThread.RunJobs();
            var editor = window.FindControl<TextEditor>("BlameEditor")!;

            // Drag across the text, as a user selects it. The window opens with a 5 px slide that the headless
            // compositor doesn't finish, so the points sit a little inside the lines.
            var root = window.GetSelfAndVisualAncestors().Last();
            var from = editor.TextArea.TextView.TranslatePoint(new Point(5, 12), root)!.Value;
            var to = editor.TextArea.TextView.TranslatePoint(new Point(60, 26), root)!.Value;
            window.MouseMove(from);
            window.MouseDown(from, MouseButton.Left);
            window.MouseMove(to, RawInputModifiers.LeftMouseButton);
            window.MouseUp(to, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Assert.False(editor.TextArea.Selection.IsEmpty);

            // The editor marks Escape handled itself, so a bubbling handler on the window never sees it.
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Dispatcher.UIThread.RunJobs();
            var closedByEscape = closed;
            if (!closed) window.Close();
            return closedByEscape;
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30));
        Assert.True(closed);
    }
}
