using GitGraph.App.ViewModels;
using GitGraph.Core.Git;
using GitGraph.Core.Workspaces;

namespace GitGraph.App.Tests;

/// <summary>What the window's status bar shows about the open repository.</summary>
public sealed class StatusBarTests
{
    [Fact]
    public async Task The_status_bar_shows_head_upstream_changes_and_stashes()
    {
        using var remote = new TempRepo();
        using var temp = new TempRepo();
        remote.Git("commit", "-q", "--allow-empty", "-m", "remote");
        temp.Git("remote", "add", "origin", remote.Path);
        temp.Git("fetch", "-q", "origin");
        // Independent initial commits can have different timestamps. Fork from the actual remote parent.
        temp.Git("switch", "-q", "-c", "local", "origin/main~1");
        temp.Git("branch", "-q", "--set-upstream-to", "origin/main");
        temp.Git("commit", "-q", "--allow-empty", "-m", "local");
        temp.Write("a.txt", "stashed\n");
        temp.Git("stash", "-q");
        temp.Write("a.txt", "changed\n");
        temp.Write("new.txt", "new\n");
        var head = temp.Git("rev-parse", "--short=7", "HEAD").Trim();

        await TerminalTestApp.Ui.Dispatch<bool>(async () =>
        {
            var host = new FakeHost();
            using var workspace = new WorkspaceViewModel(new WorkspaceConfig { Name = "Status bar test" }, host);
            var tab = new RepoTabViewModel(temp.Path, workspace, host);
            await tab.RefreshAsync();

            Assert.Equal("local", tab.BranchLabel);
            Assert.Equal(head, tab.HeadShortHash);
            Assert.Equal("origin/main  ↓1 ↑1", tab.UpstreamText);
            Assert.Equal("2 changes", tab.UncommittedText);
            Assert.Equal("1 stash", tab.StashText);
            Assert.False(tab.HasOperation);

            await GitRunner.RunAsync(temp.Path, ["branch", "-q", "--unset-upstream"]);
            await tab.RefreshAsync();
            Assert.Equal("Not published", tab.UpstreamText);
            return true;
        }, CancellationToken.None);
    }
}
