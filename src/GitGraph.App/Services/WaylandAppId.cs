using System.Reflection;
using Avalonia.Controls;
using NWayland.Protocols.XdgShell;

namespace GitGraph.App.Services;

/// <summary>
/// Gives Wayland windows an app_id, so GNOME links them to gitgraph.desktop (name and icon in the dock) instead
/// of showing "Unknown". Called for every window by <see cref="WindowSetup"/>. Avalonia 12.1's experimental Wayland backend never sets one, and doesn't expose its
/// xdg_toplevel; this finds the NWayland toplevel inside the window and calls its SetAppId. Does nothing under
/// X11, where the window class GitGraph already matches the desktop file's StartupWMClass.
/// </summary>
public static class WaylandAppId
{
    public const string AppId = "gitgraph";

    public static void Apply(Window window)
    {
        if (!OperatingSystem.IsLinux()) return;
        try
        {
            var impl = typeof(TopLevel).GetProperty("PlatformImpl", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                ?.GetValue(window);
            if (impl is null || impl.GetType().Assembly.GetName().Name != "Avalonia.Wayland") return;

            // Name the three fields explicitly so Native AOT can preserve their metadata.
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var proxy = Type.GetType("Avalonia.Wayland.WindowImpl, Avalonia.Wayland")
                ?.GetField("_surfaceProxy", flags)?.GetValue(impl);
            if (proxy is null) return;
            var target = Type.GetType("Avalonia.Wayland.Server.Persistent.WXdgTopLevelProxy, Avalonia.Wayland")
                ?.GetField("_target", flags)?.GetValue(proxy);
            if (target is null) return;
            if (Type.GetType("Avalonia.Wayland.Server.Persistent.WXdgTopLevel, Avalonia.Wayland")
                ?.GetField("_xdgTopLevel", flags)?.GetValue(target) is XdgToplevel toplevel)
                toplevel.SetAppId(AppId);
        }
        catch (Exception e) when (e is TargetInvocationException or MemberAccessException or InvalidOperationException or ArgumentException)
        {
            // Internals changed in a newer Avalonia; the window just keeps no app_id.
        }
    }
}
