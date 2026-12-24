using Avalonia.Controls;
using Avalonia.Media;
using AvaloniaEdit;
using GitGraph.App.Controls;
using GitGraph.App.Services;
using GitGraph.Core.Diff;

namespace GitGraph.App.Tests;

public sealed class DiffScrollingTests
{
    [Fact]
    public Task Connector_reads_only_nearby_changes_after_scrolling() => TerminalTestApp.Ui.Dispatch<bool>(() =>
    {
        var left = new TextEditor();
        var right = new TextEditor();
        var oldPane = new DiffPane(left, true);
        var newPane = new DiffPane(right, false);
        var connector = new DiffConnector();
        connector.Attach(oldPane, newPane);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,56,*") };
        Grid.SetColumn(connector, 1);
        Grid.SetColumn(right, 2);
        grid.Children.AddRange([left, connector, right]);

        const int count = 4000;
        var lines = Enumerable.Range(1, count).Select(i => new DiffLine(DiffLineKind.Context, i, i, "line")).ToArray();
        var blocks = new TrackedBlocks(count);
        oldPane.Load(lines, blocks, DiffSyntax.Empty);
        newPane.Load(lines, blocks, DiffSyntax.Empty);
        connector.Load(blocks);
        var window = new Window { Width = 900, Height = 600, Content = grid };
        try
        {
            window.Show();
            window.UpdateLayout();
            left.ScrollToLine(2000);
            right.ScrollToLine(2000);
            window.UpdateLayout();
            Assert.True(oldPane.TextView.VerticalOffset > 0);
            blocks.Reads.Clear();
            using (var dc = new DrawingGroup().Open()) connector.Render(dc);
            Assert.Contains(1998, blocks.Reads);
            Assert.Contains(2000, blocks.Reads);
            Assert.InRange(blocks.Reads.Count, 2, 200);
            return true;
        }
        finally { window.Close(); }
    }, CancellationToken.None);

    private sealed class TrackedBlocks(int count) : IReadOnlyList<DiffBlock>
    {
        public List<int> Reads { get; } = [];
        public int Count => count;

        public DiffBlock this[int index]
        {
            get
            {
                Reads.Add(index);
                return new DiffBlock(index % 2 == 0, index, 1, index, 1);
            }
        }

        public IEnumerator<DiffBlock> GetEnumerator() => Enumerable.Range(0, Count).Select(i => this[i]).GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
