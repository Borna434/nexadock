using NexaDock.Core.Models;

namespace NexaDock.Core.Layout;

/// <summary>
/// The edge and size a bar uses. The main bar (<c>display</c> null) uses the settings as they are;
/// an extra bar uses its own <see cref="DisplayStyle"/> where it has one, else the main bar's.
/// </summary>
public static class BarStyles
{
    public static DisplayStyle? Find(DockSettings s, string? display) =>
        display is null ? null : s.DisplayStyles.FirstOrDefault(st => string.Equals(st.DeviceName, display, StringComparison.OrdinalIgnoreCase));

    /// <summary>The settings as this bar sees them: its own edge and size filled in.</summary>
    public static DockSettings Effective(DockSettings s, string? display) =>
        Find(s, display) is { } own ? s with { Edge = own.Edge ?? s.Edge, Size = own.Size ?? s.Size } : s;

    /// <summary>Sets an extra bar's edge and size; null follows the main bar.</summary>
    public static DockSettings With(DockSettings s, string display, DockEdge? edge, DockSizePreset? size)
    {
        var others = s.DisplayStyles.Where(st => !string.Equals(st.DeviceName, display, StringComparison.OrdinalIgnoreCase));
        var styles = edge is null && size is null ? others.ToList() : others.Append(new DisplayStyle(display, edge, size)).ToList();
        return s with { DisplayStyles = styles };
    }

    public static DockSettings WithEdge(DockSettings s, string display, DockEdge? edge) =>
        With(s, display, edge, Find(s, display)?.Size);

    public static DockSettings WithSize(DockSettings s, string display, DockSizePreset? size) =>
        With(s, display, Find(s, display)?.Edge, size);
}
