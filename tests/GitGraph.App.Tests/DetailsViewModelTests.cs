using GitGraph.App.ViewModels;
using GitGraph.Core.Diff;
using GitGraph.Core.Git;

namespace GitGraph.App.Tests;

/// <summary>The uncommitted changes view: grouping, selection, staging and committing, against a real repository.</summary>
public sealed class DetailsViewModelTests : IDisposable
{
    private readonly TempRepo _repo = new();
    private readonly FakeHost _host = new();
    private readonly DetailsViewModel _vm;

    public DetailsViewModelTests()
    {
        _vm = new DetailsViewModel(new GitRepository(_repo.Path), _host);
        // As the repository tab does after every change: reload the uncommitted changes.
        _vm.RepoChanged = () =>
        {
            _vm.ShowUncommitted("HEAD");
            return Task.CompletedTask;
        };
    }

    public void Dispose() => _repo.Dispose();

    // The loads the last action started, with a limit so a stuck one fails the test instead of hanging it.
    private Task Settled() => _vm.Loads.WhenIdleAsync().WaitAsync(TimeSpan.FromSeconds(10));

    private static string[] Paths(DetailsViewModel vm, FileGroup group) =>
        vm.Files.Where(f => f.Group == group).Select(f => f.Change.Path).Order().ToArray();

    [Fact]
    public async Task Revisiting_a_commit_reuses_file_metadata_and_rapid_selection_shows_the_last_file()
    {
        _repo.Write("a.txt", "first edit\n");
        _repo.Write("b.txt", "second edit\n");
        _repo.Git("commit", "-qam", "two edits");
        var commits = await new GitRepository(_repo.Path).GetCommitsAsync(2, null, false);
        await TerminalTestApp.Ui.Dispatch<bool>(async () =>
        {
            _vm.ShowCommit(commits[0]);
            await Settled();
            var first = _vm.Files[0];
            _vm.ShowCommit(commits[1]);
            await Settled();
            Assert.Equal(ChangeKind.Added, _vm.Files[0].Change.Kind);
            _vm.ShowCommit(commits[0]);
            await Settled();
            Assert.NotSame(first, _vm.Files[0]);
            Assert.Same(first.Change, _vm.Files[0].Change);
            _vm.SelectedFile = _vm.Files[1];
            _vm.SelectedFile = _vm.Files[0];
            _vm.SelectedFile = _vm.Files[1];
            await Settled();
            Assert.Equal("b.txt", _vm.InlineDiff?.Path);
            Assert.Equal("second edit", Assert.Single(_vm.InlineDiff!.NewLines).Text);
            Assert.Empty(_host.Errors);
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task Switching_commits_adds_the_file_list_in_one_batch_and_colours_the_same_preview()
    {
        _repo.Write("a.cs", "public class Example { }\n");
        for (var i = 0; i < 50; i++) _repo.Write($"file{i}.txt", "test\n");
        _repo.Git("add", ".");
        _repo.Git("commit", "-qm", "many files");
        var commits = await new GitRepository(_repo.Path).GetCommitsAsync(2, null, false);
        _vm.ShowCommit(commits[1]);
        await Settled();

        var added = new List<int>();
        _vm.Files.CollectionChanged += (_, e) =>
        {
            if (e.NewItems != null) added.Add(e.NewItems.Count);
        };
        var previews = new List<FullDiffViewModel>();
        _vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(_vm.InlineDiff) && _vm.InlineDiff != null) previews.Add(_vm.InlineDiff);
        };
        _vm.ShowCommit(commits[0]);
        await Settled();

        Assert.Equal([51], added);
        var preview = Assert.Single(previews);
        Assert.Equal("a.cs", preview.Path);
        Assert.NotNull(preview.Syntax.Line(false, 1));
        Assert.Same(preview.Syntax.Line(false, 1), _vm.DiffLines.Single(l => l.IsAdded).Syntax);
        Assert.Empty(_host.Errors);
    }

    [Fact]
    public async Task Refresh_reuses_unchanged_content_but_detects_edits_with_the_same_line_counts()
    {
        _repo.Write("a.txt", "one\nTWO\n");
        _vm.ShowUncommitted("HEAD");
        await Settled();
        var preview = Assert.IsType<FullDiffViewModel>(_vm.InlineDiff);
        var lines = _vm.DiffLines;
        _vm.ShowUncommitted("HEAD");
        await Settled();
        Assert.Same(preview, _vm.InlineDiff);
        Assert.Same(lines, _vm.DiffLines);

        _repo.Write("a.txt", "one\nNEW\n");
        _vm.ShowUncommitted("HEAD");
        await Settled();
        Assert.NotSame(preview, _vm.InlineDiff);
        Assert.Equal("NEW", _vm.DiffLines.Single(l => l.IsAdded).Text);
    }

    [Fact]
    public async Task Uncommitted_changes_are_grouped_and_an_unchanged_refresh_keeps_the_list()
    {
        _repo.Write("a.txt", "one\ntwo\nthree\n");
        _repo.Git("add", "a.txt");
        _repo.Write("b.txt", "bee, changed\n");
        _repo.Write("new.txt", "new\n");

        _vm.ShowUncommitted("HEAD");
        await Settled();
        Assert.Equal(["Staged changes", "Changes"], _vm.Groups.Select(g => g.Title));
        Assert.Equal(["a.txt"], Paths(_vm, FileGroup.Staged));
        Assert.Equal(["b.txt", "new.txt"], Paths(_vm, FileGroup.Unstaged));
        Assert.Equal(1, _vm.StagedCount);

        // A refresh that finds the same changes must not rebuild the list (that made it flicker).
        var rebuilt = 0;
        _vm.Files.CollectionChanged += (_, _) => rebuilt++;
        _vm.ShowUncommitted("HEAD");
        await Settled();
        Assert.Equal(0, rebuilt);
    }

    [Fact]
    public async Task Selected_files_stage_together_and_the_selection_follows_the_file()
    {
        _repo.Write("x.txt", "x\n");
        _repo.Write("y.txt", "y\n");
        _repo.Write("b.txt", "bee, changed\n");
        _vm.ShowUncommitted("HEAD");
        await Settled();

        FileChangeViewModel File(string path) => _vm.Files.Single(f => f.Change.Path == path);
        _vm.SelectWorkingFile(File("x.txt"), toggle: false, range: false);
        _vm.SelectWorkingFile(File("y.txt"), toggle: false, range: true);
        Assert.Equal(["x.txt", "y.txt"], _vm.Files.Where(f => f.IsSelected).Select(f => f.Change.Path).Order());

        await _vm.StageCommand.ExecuteAsync(File("x.txt"));
        await Settled();
        Assert.Equal(["x.txt", "y.txt"], Paths(_vm, FileGroup.Staged));
        Assert.Equal(["b.txt"], Paths(_vm, FileGroup.Unstaged));
        // The diff stays on the file last picked, now in its staged group.
        Assert.Equal((FileGroup.Staged, "y.txt"), (_vm.SelectedFile!.Group, _vm.SelectedFile.Change.Path));
    }

    [Fact]
    public async Task Hunk_buttons_are_hidden_while_whitespace_is_ignored()
    {
        _repo.Write("a.txt", "one\n  two\nthree\n");
        _vm.ShowUncommitted("HEAD");
        await Settled();
        Assert.NotNull(_vm.DiffLines.First(l => l.IsHunk).Hunk);

        _host.IgnoreWhitespace = true;
        _vm.DiffOptionsChanged();
        await Settled();
        // Only "three" was added; the re-indented line counts as unchanged.
        Assert.Single(_vm.DiffLines, l => l.IsAdded);
    }

    [Fact]
    public async Task Picked_lines_are_all_a_hunk_button_moves()
    {
        _repo.Write("a.txt", "ONE\nTWO\n");
        _vm.ShowUncommitted("HEAD");
        await Settled();
        var hunk = _vm.DiffLines.Single(l => l.IsHunk).Hunk!;
        Assert.Null(hunk.PickedNote);
        Assert.False(_vm.DiffLines.Single(l => l.IsHunk).CanPick);
        Assert.All(_vm.DiffLines.Where(l => !l.IsHunk), l => Assert.True(l.CanPick));

        // Replace "one" with "ONE" only.
        foreach (var line in _vm.DiffLines.Where(l => l.Text is "one" or "ONE")) line.IsPicked = true;
        Assert.Equal("2 lines picked", hunk.PickedNote);
        // The split layout's header is the same hunk, so it moves the same lines.
        Assert.Same(hunk, _vm.SplitRows.Single(r => r.IsHunk).Hunk);

        await _vm.StageHunkCommand.ExecuteAsync(hunk);
        await Settled();

        Assert.Empty(_host.Errors);
        Assert.Equal("ONE\ntwo\n", _repo.Git("show", ":a.txt"));
        Assert.Equal("ONE\nTWO\n", File.ReadAllText(Path.Combine(_repo.Path, "a.txt")));
    }

    [Fact]
    public async Task Committing_with_nothing_staged_asks_then_stages_everything()
    {
        _repo.Write("b.txt", "bee, changed\n");
        _repo.Write("new.txt", "new\n");
        _vm.ShowUncommitted("HEAD");
        await Settled();

        _vm.CommitMessage = "Everything at once";
        await _vm.CommitCommand.ExecuteAsync(null);

        Assert.Equal(["Commit all changes"], _host.Confirmations);
        Assert.Empty(_host.Errors);
        Assert.Equal("Everything at once", _repo.Git("log", "-1", "--format=%s").Trim());
        Assert.Empty(_repo.Git("status", "--porcelain"));
        Assert.Equal("", _vm.CommitMessage);
    }

    [Fact]
    public async Task Comments_show_under_their_lines_and_follow_edits_and_deletes()
    {
        _repo.Write("a.txt", "one\nTWO\n");
        _repo.Git("commit", "-qam", "second");
        var commit = (await new GitRepository(_repo.Path).GetCommitsAsync(1, null, false)).Single();
        var counts = new List<int>();
        _vm.CommentsChanged = (_, n) => counts.Add(n);

        _vm.ShowCommit(commit);
        await Settled();
        var deleted = _vm.DiffLines.Single(l => l.IsDeleted);
        var added = _vm.DiffLines.Single(l => l.IsAdded);
        Assert.Equal((true, 2), (deleted.Spot!.OldSide, deleted.Spot.Line));
        Assert.Equal((false, 2), (added.Spot!.OldSide, added.Spot.Line));
        Assert.Null(_vm.DiffLines.Single(l => l.IsHunk).Spot);

        _host.PromptAnswers.Enqueue(["Why upper case?"]);
        await added.Spot.AddCommand.ExecuteAsync(null);
        await Settled();
        var comment = Assert.Single(_vm.DiffLines.Single(l => l.IsAdded).Comments);
        Assert.Equal(("Why upper case?", "Tester", true), (comment.Text, comment.Author, comment.IsMine));
        Assert.Empty(_vm.DiffLines.Single(l => l.IsDeleted).Comments);
        // The split view shows it under the row of both sides.
        Assert.Single(_vm.SplitRows.Single(r => r.Right.IsAdded).Comments);

        _host.PromptAnswers.Enqueue(["Why upper case here?"]);
        await comment.EditCommand.ExecuteAsync(null);
        await Settled();
        comment = Assert.Single(_vm.DiffLines.Single(l => l.IsAdded).Comments);
        Assert.Equal("Why upper case here?", comment.Text);

        await comment.DeleteCommand.ExecuteAsync(null);
        await Settled();
        Assert.Empty(_vm.DiffLines.Single(l => l.IsAdded).Comments);
        Assert.Equal([0, 1, 1, 0], counts);

        // Uncommitted changes can't take comments.
        _repo.Write("b.txt", "changed\n");
        _vm.ShowUncommitted("HEAD");
        await Settled();
        Assert.All(_vm.DiffLines, l => Assert.Null(l.Spot));
    }

    [Fact]
    public async Task The_full_diff_says_who_last_changed_the_caret_line_on_each_side()
    {
        _repo.Write("a.txt", "one\nTWO\n");
        _repo.Git("-c", "user.name=Ana", "commit", "-qam", "Shout two");
        var commit = (await new GitRepository(_repo.Path).GetCommitsAsync(1, null, false)).Single();
        _vm.ShowCommit(commit);
        await Settled();
        await _vm.OpenFullDiffCommand.ExecuteAsync(null);
        var diff = Assert.Single(_host.Diffs);

        // The blame arrives after the window opens; the note follows the caret from then on.
        var shown = new TaskCompletionSource();
        diff.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(FullDiffViewModel.LineBlame) && diff.LineBlame != null) shown.TrySetResult(); };
        diff.SetCaret(false, 1);
        await shown.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(new LineNote(false, 1, "Ana, just now • Shout two"), diff.LineBlame);
        // The old side is blamed at the parent: line 2 was written by the first commit.
        diff.SetCaret(true, 1);
        Assert.Equal("Tester, just now • first", diff.LineBlame?.Text);
        diff.Detach();
    }

    [Fact]
    public async Task WorkingItems_flattens_groups_and_files_in_display_order()
    {
        _repo.Write("a.txt", "staged\n");
        _repo.Git("add", "a.txt");
        _repo.Write("b.txt", "unstaged\n");

        _vm.ShowUncommitted("HEAD");
        await Settled();

        Assert.Equal(4, _vm.WorkingItems.Count);
        Assert.IsType<FileGroupViewModel>(_vm.WorkingItems[0]);
        Assert.Equal("a.txt", Assert.IsType<FileChangeViewModel>(_vm.WorkingItems[1]).Change.Path);
        Assert.IsType<FileGroupViewModel>(_vm.WorkingItems[2]);
        Assert.Equal("b.txt", Assert.IsType<FileChangeViewModel>(_vm.WorkingItems[3]).Change.Path);
    }

    [Fact]
    public async Task Switching_text_to_image_and_back_to_same_text_restores_text_diff()
    {
        // Minimal valid 1x1 PNG.
        byte[] png = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");
        _repo.Write("a.txt", "changed\n");
        File.WriteAllBytes(Path.Combine(_repo.Path, "pic.png"), png);

        await TerminalTestApp.Ui.Dispatch<bool>(async () =>
        {
            _vm.ShowUncommitted("HEAD");
            await Settled();

            var textFile = _vm.Files.Single(f => f.Change.Path == "a.txt");
            var imageFile = _vm.Files.Single(f => f.Change.Path == "pic.png");

            _vm.SelectedFile = textFile;
            await Settled();
            Assert.False(_vm.IsImageDiff);
            Assert.NotEmpty(_vm.DiffLines);

            _vm.SelectedFile = imageFile;
            await Settled();
            Assert.True(_vm.IsImageDiff);
            Assert.Empty(_vm.DiffLines);

            _vm.SelectedFile = textFile;
            await Settled();
            Assert.False(_vm.IsImageDiff);
            Assert.NotEmpty(_vm.DiffLines);
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task FileHistory_ShowCommit_does_not_hang_while_initial_load_is_running()
    {
        var repo = new GitRepository(_repo.Path);
        var fh = new FileHistoryViewModel(repo, "a.txt", null, _host, blame: false);
        var row = new BlameRowViewModel(1, "one", null, new BlameCommit("1111111111111111111111111111111111111111", "Tester", "t@example.com", DateTimeOffset.UtcNow, "missing"), true, false, fh);
        await fh.ShowCommitCommand.ExecuteAsync(row).WaitAsync(TimeSpan.FromSeconds(5));
        await fh.Loads.WhenIdleAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Contains("isn't in this file's history", fh.HistoryMessage);
    }
}
