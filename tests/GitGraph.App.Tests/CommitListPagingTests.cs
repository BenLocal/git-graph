using GitGraph.App.ViewModels;
using GitGraph.Core.Workspaces;

namespace GitGraph.App.Tests;

/// <summary>Loading the next page of the commit list.</summary>
public sealed class CommitListPagingTests
{
    [Fact]
    public async Task The_next_page_is_added_to_the_rows_shown_and_a_change_rebuilds_them()
    {
        using var temp = new TempRepo();
        // More than one page (400 commits), with a merge so the graph has more than one lane.
        temp.Git("checkout", "-q", "-b", "topic");
        temp.Git("commit", "-q", "--allow-empty", "-m", "topic work");
        temp.Git("checkout", "-q", "main");
        temp.Git("merge", "-q", "--no-ff", "-m", "merge topic", "topic");
        for (var i = 0; i < 420; i++) temp.Git("commit", "-q", "--allow-empty", "-m", $"commit {i}");

        await TerminalTestApp.Ui.Dispatch<bool>(async () =>
        {
            var host = new FakeHost();
            using var workspace = new WorkspaceViewModel(new WorkspaceConfig { Name = "Paging test" }, host);
            var tab = new RepoTabViewModel(temp.Path, workspace, host);
            await tab.RefreshAsync();
            Assert.Equal(400, tab.Rows.Count);
            var shown = tab.Rows;
            var rows = tab.Rows.ToList();
            tab.SelectedRow = tab.Rows[5];

            tab.FindText = "topic work";
            var additions = new List<int>();
            shown.CollectionChanged += (_, e) => additions.Add(e.NewItems?.Count ?? 0);
            await tab.LoadMoreCommand.ExecuteAsync(null);
            Assert.Equal([23], additions);
            Assert.Same(shown, tab.Rows);
            Assert.Equal(423, tab.Rows.Count);
            Assert.Equal(rows, tab.Rows.Take(400));
            Assert.Same(rows[5], tab.SelectedRow);
            Assert.Equal("first", tab.Rows[^1].Subject);

            Assert.Equal("1 match", tab.FindStatus);
            tab.FindNext();
            Assert.Equal("topic work", tab.SelectedRow?.Subject);
            tab.FindText = "commit 41";
            tab.FindPrevious();
            Assert.Equal("commit 41", tab.SelectedRow?.Subject);
            tab.FindNext();
            Assert.Equal("commit 419", tab.SelectedRow?.Subject);
            tab.FindText = "";
            Assert.DoesNotContain(tab.Rows, row => row.IsMatch);
            tab.SelectedRow = rows[5];

            // Anything else that changes the rows replaces them.
            temp.Write("new.txt", "new\n");
            await tab.RefreshAsync();
            Assert.NotSame(shown, tab.Rows);
            Assert.True(tab.Rows[0].IsUncommitted);
            Assert.Equal(rows[5].Hash, tab.SelectedRow?.Hash);
            Assert.Empty(host.Errors);
            return true;
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(120));
    }
}
