using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using GitGraph.App.Controls;
using GitGraph.App.Services;
using GitGraph.App.ViewModels;

namespace GitGraph.App.Views;

public partial class RepoTabView : UserControl
{
    private DetailsViewModel? _details;
    private MainWindowViewModel? _main;
    // The panel height the user last dragged to, restored after hiding or maximizing.
    private GridLength _panelHeight = new(320);

    public RepoTabView()
    {
        InitializeComponent();
        SizeChanged += (_, _) => LimitDetailsHeight();
        // Tunnel so Ctrl+click is seen before the ListBox turns it into a selection toggle.
        CommitList.AddHandler(PointerPressedEvent, OnCommitPointerPressed, RoutingStrategies.Tunnel);
        CommitList.SelectionChanged += (_, _) =>
        {
            // A refresh re-selects the same commit; don't let that scroll the list.
            if (CommitList.SelectedItem is { } item && !_restoringScroll) CommitList.ScrollIntoView(item);
        };
        // Choosing a commit, by click or arrow keys, shows its details even if the panel was hidden;
        // the menu bar's toggle follows. A refresh re-selecting the same commit doesn't count.
        CommitList.Tapped += (_, _) => ShowDetailsPanel();
        CommitList.KeyUp += (_, e) =>
        {
            if (e.Key is Key.Up or Key.Down or Key.PageUp or Key.PageDown or Key.Home or Key.End) ShowDetailsPanel();
        };
        CommitList.TemplateApplied += (_, _) =>
        {
            if (CommitList.Scroll is not ScrollViewer sv) return;
            sv.ScrollChanged += OnCommitsScrolled;
            RestoreTabPosition();
        };
    }

    private void ShowDetailsPanel()
    {
        if (_main is { ShowDetailsPanel: false } main && CommitList.SelectedItem != null) main.ShowDetailsPanel = true;
    }

    private bool _restoringScroll;
    private int _scrollVersion;
    private double _rowHeight;
    private const int LoadAheadRows = 30;

    private double RowHeight() =>
        _rowHeight > 0 ? _rowHeight : _rowHeight = (double)this.FindResource("RowHeight")!;

    private void OnFontScaleChanged() => _rowHeight = 0;

    /// <summary>Infinite scroll: the next page loads before the end of the list comes into view.</summary>
    private void OnCommitsScrolled(object? sender, ScrollChangedEventArgs e)
    {
        if (sender is not ScrollViewer sv || DataContext is not RepoTabViewModel vm) return;
        if (!_restoringScroll) vm.CommitListOffset = sv.Offset.Y;
        var rowHeight = RowHeight();
        if (vm.HasMore && !vm.IsLoading && !vm.LoadMoreCommand.IsRunning
            && sv.Offset.Y + sv.Viewport.Height >= sv.Extent.Height - LoadAheadRows * rowHeight)
            vm.LoadMoreCommand.Execute(null);
    }

    /// <summary>
    /// Every load rebuilds the rows (a longer page, or a refresh after the repository changed).
    /// The rows above stay the same, so put the list back where the user was reading.
    /// </summary>
    private void KeepScrollPosition(bool switchingTabs = false)
    {
        if (_tab?.CommitListOffset is not { } keep || (!switchingTabs && keep <= 0) || CommitList.Scroll is not ScrollViewer sv)
            return;
        var version = ++_scrollVersion;
        _restoringScroll = true;
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (_scrollVersion != version) return;
            sv.Offset = sv.Offset.WithY(keep);
            _restoringScroll = false;
        }, Avalonia.Threading.DispatcherPriority.Loaded);
    }

    private RepoTabViewModel? _tab;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        _scrollVersion++;
        _restoringScroll = false;
        if (_tab != null)
        {
            _tab.PropertyChanged -= OnTabChanged;
            _tab.HeadFocused -= CenterRow;
        }
        _tab = DataContext as RepoTabViewModel;
        if (_tab != null)
        {
            _tab.PropertyChanged += OnTabChanged;
            _tab.HeadFocused += CenterRow;
        }
        if (_details != null) _details.PropertyChanged -= OnDetailsChanged;
        _details = (DataContext as RepoTabViewModel)?.Details;
        if (_details != null)
        {
            _details.PropertyChanged += OnDetailsChanged;
            // Another tab may have shown or hidden the shared panel since this one was last active.
            _details.SyncPanel();
        }
        ApplyPanelLayout();
        RestoreTabPosition();
    }

    private void RestoreTabPosition()
    {
        if (_tab is { CommitListOffset: null, SelectedRow: { IsHead: true } head }) CenterRow(head);
        else KeepScrollPosition(switchingTabs: true);
    }

    // The panel's visibility is shared app state, toggled from the menu bar; follow it.
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _rowHeight = 0;
        FontScale.Changed += OnFontScaleChanged;
        _main = TopLevel.GetTopLevel(this)?.DataContext as MainWindowViewModel;
        if (_main != null) _main.PropertyChanged += OnMainChanged;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        FontScale.Changed -= OnFontScaleChanged;
        if (_main != null) _main.PropertyChanged -= OnMainChanged;
        _main = null;
    }

    private void OnMainChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainWindowViewModel.ShowDetailsPanel)) _details?.SyncPanel();
    }

    /// <summary>Brings the checked-out commit to the middle of the list.</summary>
    private void CenterRow(CommitRowViewModel row)
    {
        var version = ++_scrollVersion;
        _restoringScroll = false;
        CommitList.ScrollIntoView(row);
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (_scrollVersion != version || _tab?.SelectedRow != row || CommitList.Scroll is not ScrollViewer sv) return;
            var index = _tab?.Rows.IndexOf(row) ?? -1;
            if (index < 0) return;
            var rowHeight = RowHeight();
            var target = index * rowHeight - (sv.Viewport.Height - rowHeight) / 2;
            sv.Offset = sv.Offset.WithY(Math.Clamp(target, 0, Math.Max(0, sv.Extent.Height - sv.Viewport.Height)));
        }, Avalonia.Threading.DispatcherPriority.Loaded);
    }

    private void OnTabChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(RepoTabViewModel.SelectedBranch) or nameof(RepoTabViewModel.ShowRemotes) or nameof(RepoTabViewModel.IsFiltered))
        {
            if (_tab != null) _tab.CommitListOffset = null;
            _scrollVersion++;
            _restoringScroll = false;
        }
        else if (e.PropertyName == nameof(RepoTabViewModel.Rows))
        {
            KeepScrollPosition();
        }
    }

    private void OnDetailsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(DetailsViewModel.IsPanelVisible) or nameof(DetailsViewModel.IsMaximized))
            ApplyPanelLayout();
    }

    /// <summary>Rows: 1 column headings, 2 graph, 3 splitter, 4 details panel.</summary>
    private void ApplyPanelLayout()
    {
        var rows = Layout.RowDefinitions;
        var visible = _details?.IsPanelVisible ?? true;
        var maximized = visible && _details?.IsMaximized == true;

        // Remember the dragged height while the panel is in its normal state.
        if (rows[4].Height.IsAbsolute && rows[4].Height.Value > 0) _panelHeight = rows[4].Height;

        rows[1].Height = maximized ? new GridLength(0) : GridLength.Auto;
        rows[2].Height = maximized ? new GridLength(0) : GridLength.Star;
        rows[4].Height = !visible ? new GridLength(0) : maximized ? GridLength.Star : _panelHeight;
        Graph.IsVisible = !maximized;
        Headings.IsVisible = !maximized;
        DetailsSplitter.IsVisible = visible && !maximized;
        if (visible && !DetailsPane.IsVisible) Motion.SlideIn(DetailsPane, offsetX: 0f, offsetY: 10f);
        DetailsPane.IsVisible = visible;
        LimitDetailsHeight();
    }

    private void LimitDetailsHeight()
    {
        // Leave room for the graph when the terminal reduces the space available to this view.
        Layout.RowDefinitions[4].MaxHeight = _tab?.Terminal.IsVisible == true && _details?.IsMaximized != true
            ? Math.Max(80, Bounds.Height * 0.55) : double.PositiveInfinity;
    }

    public void FocusFind()
    {
        FindBox.Focus();
        FindBox.SelectAll();
    }

    private void OnCommitPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is not RepoTabViewModel vm) return;
        // Ctrl+click compares two commits; Shift+click selects the commits between, to cherry-pick or revert together.
        var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        if (!(e.KeyModifiers.HasFlag(KeyModifiers.Control) || shift) || !e.GetCurrentPoint(CommitList).Properties.IsLeftButtonPressed) return;
        var row = (e.Source as Visual)?.GetSelfAndVisualAncestors()
            .OfType<Control>()
            .Select(c => c.DataContext)
            .OfType<CommitRowViewModel>()
            .FirstOrDefault();
        if (row is null) return;
        if (shift) vm.SelectRange(row);
        else vm.SetCompare(row);
        e.Handled = true;
    }
}
