using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using GitGraph.App.Controls;
using GitGraph.App.Services;
using GitGraph.App.ViewModels;

namespace GitGraph.App.Views;

/// <summary>One file's diff, side by side, in its own maximized window.</summary>
public partial class DiffWindow : ShadUI.Window
{
    public DiffWindow()
    {
        InitializeComponent();
        if (OperatingSystem.IsMacOS())
        {
            WindowButtons.IsVisible = false;
            HeaderBar.Padding = new Thickness(78, 10, 10, 10);
        }
        Opened += (_, _) => Motion.FadeIn(Content as Control);
        // Tunnel, so the keys reach the window before the editors.
        AddHandler(KeyDownEvent, OnShortcutKeyDown, RoutingStrategies.Tunnel);
        // Before the window lets go of its view model (see WindowSetup), which then stops following the comments.
        Closing += (_, e) => { if (!e.Cancel) (DataContext as FullDiffViewModel)?.Detach(); };
    }

    /// <summary>A comment picked in the list: go to its line. Picking the same one again goes there again.</summary>
    private void OnCommentPicked(object? sender, SelectionChangedEventArgs e)
    {
        if (CommentList.SelectedItem is not CommentViewModel comment || DataContext is not FullDiffViewModel vm) return;
        vm.RevealComment(comment);
        CommentList.SelectedItem = null;
    }

    private void OnShortcutKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Close();
            e.Handled = true;
            return;
        }
        if (DataContext is not FullDiffViewModel vm) return;
        var svc = ShortcutService.Instance;
        bool Is(string id) => svc.Parts(id) is { Count: 1 } p && p[0].Matches(e);
        if (Is("NextChange")) vm.NextChangeCommand.Execute(null);
        else if (Is("PreviousChange")) vm.PreviousChangeCommand.Execute(null);
        else return;
        e.Handled = true;
    }

    private void OnHeaderPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Visual source || !e.GetCurrentPoint(source).Properties.IsLeftButtonPressed) return;
        if ((e.Source as Visual)?.GetSelfAndVisualAncestors().Any(v => v is Button or ToggleButton) == true) return;
        if (e.ClickCount == 2)
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        else
            BeginMoveDrag(e);
    }

    private void OnMinimize(object? sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void OnToggleMaximize(object? sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void OnClose(object? sender, RoutedEventArgs e) => Close();
}
