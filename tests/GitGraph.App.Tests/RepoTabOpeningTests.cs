using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using GitGraph.App.Controls;
using GitGraph.App.ViewModels;
using GitGraph.App.Views;
using GitGraph.Core.Workspaces;

namespace GitGraph.App.Tests;

public sealed class RepoTabOpeningTests
{
    [Fact]
    public async Task Opening_a_repository_reveals_its_head_once_even_beyond_the_first_page()
    {
        using var repo = new TempRepo();
        using var other = new TempRepo();
        repo.Git("branch", "current");
        for (var i = 0; i < 410; i++) repo.Git("commit", "-q", "--allow-empty", "-m", $"newer {i}");
        repo.Git("checkout", "-q", "current");

        await TerminalTestApp.Ui.Dispatch<bool>(async () =>
        {
            var host = new FakeHost();
            using var workspace = new WorkspaceViewModel(new WorkspaceConfig { Name = "Opening test" }, host) { IsCurrent = true };
            var view = new RepoTabView();
            var window = new Window { Width = 900, Height = 650, Content = view };
            window.Show();
            try
            {
                workspace.OpenTab(repo.Path, pin: true);
                var tab = Assert.IsType<RepoTabViewModel>(workspace.SelectedTab);
                view.DataContext = tab;
                await tab.Loads.WhenIdleAsync();
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();

                var head = Assert.Single(tab.Rows, row => row.IsHead);
                Assert.Equal("current", tab.HeadBranch);
                Assert.Same(head, tab.SelectedRow);
                var list = view.FindControl<ListBox>("CommitList")!;
                var scroll = Assert.IsType<ScrollViewer>(list.Scroll);
                Assert.True(scroll.Offset.Y > 0);
                Assert.NotNull(list.ContainerFromItem(head));

                scroll.Offset = scroll.Offset.WithY(700);
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                var readingPosition = scroll.Offset.Y;
                Assert.Equal(700, readingPosition);
                window.UpdateLayout();
                var visible = list.GetVisualDescendants().OfType<GraphCell>().Where(c => c.IsEffectivelyVisible).ToList();
                Assert.NotEmpty(visible);
                foreach (var cell in visible)
                {
                    var row = Assert.IsType<CommitRowViewModel>(cell.DataContext);
                    Assert.Same(row.Graph, cell.Row);
                    Assert.Equal(tab.GraphWidth, cell.Width);
                    var container = Assert.IsType<ListBoxItem>(list.ContainerFromItem(row));
                    var subject = Assert.Single(container.GetVisualDescendants().OfType<RowText>(), t => t.Classes.Contains("subject"));
                    Assert.Equal(row.Subject, subject.Text);
                }

                workspace.OpenTab(other.Path, pin: true);
                var otherTab = Assert.IsType<RepoTabViewModel>(workspace.SelectedTab);
                view.DataContext = otherTab;
                await otherTab.Loads.WhenIdleAsync();
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();

                workspace.OpenTab(repo.Path, pin: true);
                Assert.Same(tab, workspace.SelectedTab);
                view.DataContext = tab;
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(readingPosition, scroll.Offset.Y);

                var chosen = tab.Rows[0];
                tab.SelectedRow = chosen;
                repo.Write("untracked.txt", "change\n");
                await tab.RefreshAsync();
                Assert.Equal(chosen.Hash, tab.SelectedRow?.Hash);
                Assert.Empty(host.Errors);
            }
            finally { window.Close(); }
            return true;
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(60));
    }

    [Fact]
    public async Task The_head_is_visible_if_the_tab_loads_before_the_view_is_shown()
    {
        using var repo = new TempRepo();
        repo.Git("branch", "current");
        for (var i = 0; i < 35; i++) repo.Git("commit", "-q", "--allow-empty", "-m", $"newer {i}");
        repo.Git("checkout", "-q", "current");

        await TerminalTestApp.Ui.Dispatch<bool>(async () =>
        {
            var host = new FakeHost();
            using var workspace = new WorkspaceViewModel(new WorkspaceConfig { Name = "Opening test" }, host) { IsCurrent = true };
            workspace.OpenTab(repo.Path);
            var tab = Assert.IsType<RepoTabViewModel>(workspace.SelectedTab);
            await tab.Loads.WhenIdleAsync();

            var view = new RepoTabView { DataContext = tab };
            var window = new Window { Width = 900, Height = 650, Content = view };
            window.Show();
            try
            {
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                var head = Assert.Single(tab.Rows, row => row.IsHead);
                Assert.Same(head, tab.SelectedRow);
                var list = view.FindControl<ListBox>("CommitList")!;
                Assert.NotNull(list.ContainerFromItem(head));
            }
            finally { window.Close(); }
            return true;
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(60));
    }

    [Fact]
    public async Task Legacy_folder_tabs_in_saved_config_are_skipped_on_restore()
    {
        using var repo = new TempRepo();
        var host = new FakeHost();
        var config = new WorkspaceConfig
        {
            Name = "Legacy",
            Folders = [repo.Path],
            OpenTabs = ["folder:" + repo.Path, repo.Path],
            ActiveTab = "folder:" + repo.Path,
        };
        using var workspace = new WorkspaceViewModel(config, host) { IsCurrent = true };
        await workspace.EnsureScannedAsync();

        var tab = Assert.IsType<RepoTabViewModel>(Assert.Single(workspace.Tabs));
        Assert.Equal(repo.Path, tab.Path);
        Assert.Same(tab, workspace.SelectedTab);
        Assert.Empty(host.Errors);
    }
}
