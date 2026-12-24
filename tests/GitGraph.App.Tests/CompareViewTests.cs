using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AvaloniaEdit;
using GitGraph.App.Services;
using GitGraph.App.ViewModels;
using GitGraph.App.Views;
using GitGraph.Core.Diff;
using GitGraph.Core.Git;

namespace GitGraph.App.Tests;

/// <summary>The side-by-side diff view as it moves from one file's diff to the next.</summary>
public sealed class CompareViewTests
{
    private static HeadlessUnitTestSession Ui => TerminalTestApp.Ui;

    private static FullDiffViewModel Build(int lines, string changed)
    {
        var old = Enumerable.Range(1, lines).Select(i => $"line {i}").ToList();
        var @new = old.ToList();
        @new[lines / 2] = changed;
        var diff = TextDiff.Build(string.Join('\n', old) + "\n", string.Join('\n', @new) + "\n");
        return new FullDiffViewModel(new FileChange(ChangeKind.Modified, "a.txt", null, 1, 1), "a → b", diff, DiffSyntax.Empty, null, new FakeHost(), "/a.txt");
    }

    [Fact]
    public Task Late_syntax_colours_keep_the_document_selection_scroll_and_expanded_folds() => Ui.Dispatch(() =>
    {
        var vm = Build(300, "changed");
        vm.ExpandAllCommand.Execute(null);
        var view = new CompareView { DataContext = vm };
        var window = new Window { Width = 900, Height = 400, Content = view };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var editor = view.FindControl<TextEditor>("NewEditor")!;
            var document = editor.Document;
            editor.Select(document.GetLineByNumber(151).Offset, 3);
            editor.ScrollToLine(151);
            Dispatcher.UIThread.RunJobs();
            var offset = editor.TextArea.TextView.VerticalOffset;
            Assert.True(offset > 0);
            SyntaxSpan[] spans = [new(0, 3, Colors.Blue, Colors.Blue, FontStyle.Normal, FontWeight.Normal)];
            vm.Syntax = new DiffSyntax(new Dictionary<int, SyntaxSpan[]>(), new Dictionary<int, SyntaxSpan[]> { [151] = spans });
            Dispatcher.UIThread.RunJobs();
            Assert.Same(document, editor.Document);
            Assert.Equal("cha", editor.SelectedText);
            Assert.Equal(offset, editor.TextArea.TextView.VerticalOffset, 1);
            Assert.All(vm.Folds, fold => Assert.True(fold.IsExpanded));
        }
        finally { window.Close(); }
        return true;
    }, CancellationToken.None);

    /// <summary>
    /// Swapping an editor's document resets its scroll offset before the editor can measure lines, and the scroll
    /// sync used to measure it then ("Document is null"): picking another file after scrolling a diff crashed the app.
    /// </summary>
    [Theory]
    [InlineData(300, 200)]
    [InlineData(100, 1)]
    [InlineData(100, 500)]
    public Task Another_diff_loads_after_scrolling_the_current_one(int before, int after) => Ui.Dispatch(() =>
    {
        var first = Build(before, "first");
        first.ExpandAllCommand.Execute(null);
        var view = new CompareView { DataContext = first };
        var window = new Window { Width = 900, Height = 400, Content = view };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        try
        {
            var oldEditor = view.FindControl<TextEditor>("OldEditor")!;
            var newEditor = view.FindControl<TextEditor>("NewEditor")!;
            var scroll = newEditor.GetVisualDescendants().OfType<ScrollViewer>().First();
            scroll.Offset = scroll.Offset.WithY(2000);
            Dispatcher.UIThread.RunJobs();
            Assert.True(oldEditor.TextArea.TextView.VerticalOffset > 0);

            view.DataContext = Build(after, "second");
            Dispatcher.UIThread.RunJobs();

            Assert.Contains("second", newEditor.Document.Text);
            Assert.Equal(after, oldEditor.Document.LineCount);
        }
        finally { window.Close(); }
        return true;
    }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(60));

    /// <summary>Closing the diff window lets go of its view (see WindowSetup), which also loaded the diff again and crashed.</summary>
    [Fact]
    public Task The_diff_window_closes_after_scrolling() => Ui.Dispatch(() =>
    {
        var vm = Build(300, "changed");
        vm.ExpandAllCommand.Execute(null);
        var window = new DiffWindow { DataContext = vm };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var newEditor = window.GetVisualDescendants().OfType<TextEditor>().Single(e => e.Name == "NewEditor");
        var scroll = newEditor.GetVisualDescendants().OfType<ScrollViewer>().First();
        scroll.Offset = scroll.Offset.WithY(2000);
        Dispatcher.UIThread.RunJobs();

        window.Close();
        Dispatcher.UIThread.RunJobs();

        Assert.Null(window.Content);
        return true;
    }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(60));
}
