using NexaDock.Core.Models;

namespace NexaDock.Core.Layout;

/// <summary>What a top-level window means for the question "is a full-screen app covering this display?".</summary>
public enum ScreenWindowRole
{
    /// <summary>A normal app window: a game, a browser, Discord.</summary>
    App,

    /// <summary>NexaDock's own window, Start or Search: the user is using the desktop, not the game.</summary>
    Desk,

    /// <summary>
    /// In front only for a moment while windows are switched: the Alt+Tab overlay, or no window at
    /// all. It says nothing itself; the windows below it do.
    /// </summary>
    Passing,

    /// <summary>The desktop itself: nothing below it is visible.</summary>
    Desktop,
}

/// <summary>A window as the full-screen rule sees it (physical pixels).</summary>
/// <param name="WasFullscreen">It was full screen while it was in front; overlays that merely cover the screen never are.</param>
public sealed record ScreenWindow(ScreenWindowRole Role, PixelRect Bounds, bool IsBorderless = false, bool IsMaximized = false, bool WasFullscreen = false);

/// <summary>
/// Decides whether a full-screen app covers a display, so the bar there steps aside. The window in
/// front decides for its own display. A game on another display, or below the Alt+Tab overlay, still
/// covers its display and is found through the window order.
/// </summary>
public static class FullscreenRule
{
    /// <summary>Overlaps smaller than this (shadows, a maximized window's hidden frame) do not count.</summary>
    private const int MinOverlap = 64;

    /// <param name="stack">Visible windows, topmost first; read only when the window in front does not decide.</param>
    /// <param name="systemBusy">Windows itself reports a full-screen app or presentation.</param>
    public static bool IsCovered(PixelRect display, ScreenWindow front, IEnumerable<ScreenWindow> stack, bool systemBusy)
    {
        if (front.Role is ScreenWindowRole.App or ScreenWindowRole.Desk && Overlaps(front.Bounds, display))
        {
            return front.Role == ScreenWindowRole.App && IsFullscreen(front, display, systemBusy);
        }

        foreach (var window in stack)
        {
            switch (window.Role)
            {
                case ScreenWindowRole.Desktop:
                    return false;
                case ScreenWindowRole.App when Overlaps(window.Bounds, display):
                    return window.WasFullscreen && IsExactly(window.Bounds, display) && window.IsBorderless;
            }
        }

        return false;
    }

    /// <summary>Whether a window in front fills <paramref name="display"/> as a game, video or slideshow does.</summary>
    public static bool IsFullscreen(ScreenWindow window, PixelRect display, bool systemBusy)
    {
        var b = window.Bounds;
        if (b.X > display.X || b.Y > display.Y || b.Right < display.Right || b.Bottom < display.Bottom)
        {
            return false;
        }

        // A borderless window exactly the size of the display: browser video and F11, borderless
        // games. Windows does not always report these as "busy" (YouTube in Chrome, for one).
        if (window.IsBorderless && IsExactly(b, display))
        {
            return true;
        }

        // Maximized windows can report a rectangle covering the whole monitor (frameless apps);
        // they are not full-screen. Otherwise Windows' own verdict (what the taskbar uses) counts.
        return !window.IsMaximized && systemBusy;
    }

    private static bool IsExactly(PixelRect a, PixelRect b) =>
        Math.Abs(a.X - b.X) <= 1 && Math.Abs(a.Y - b.Y) <= 1
        && Math.Abs(a.Right - b.Right) <= 1 && Math.Abs(a.Bottom - b.Bottom) <= 1;

    private static bool Overlaps(PixelRect a, PixelRect b) =>
        Math.Min(a.Right, b.Right) - Math.Max(a.X, b.X) >= MinOverlap
        && Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Y, b.Y) >= MinOverlap;
}
