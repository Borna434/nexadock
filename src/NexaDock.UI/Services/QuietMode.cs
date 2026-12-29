namespace NexaDock.UI.Services;

/// <summary>
/// Game mode: while a game or another app runs full screen and every bar has stepped aside, the
/// widgets stop sampling the system (CPU, network, audio, logs, clock) so NexaDock costs the game
/// nothing. A bar still visible on another display keeps its widgets live. Work that must not be
/// missed (Focus and Timer rounds, reminders' data) keeps running; the rest catches up on
/// <see cref="Changed"/> or on its first tick after the game.
/// </summary>
public static class QuietMode
{
    private static readonly Dictionary<object, bool> Bars = [];

    public static bool IsActive { get; private set; }

    public static event EventHandler? Changed;

    /// <summary>Each bar reports whether it is hidden behind a full-screen app.</summary>
    public static void Report(object bar, bool hidden)
    {
        Bars[bar] = hidden;
        Update();
    }

    /// <summary>The bar is gone (its display was unplugged, or NexaDock closes).</summary>
    public static void Forget(object bar)
    {
        if (Bars.Remove(bar))
        {
            Update();
        }
    }

    private static void Update()
    {
        var active = Bars.Count > 0 && Bars.Values.All(hidden => hidden);
        if (IsActive == active)
        {
            return;
        }

        IsActive = active;
        Changed?.Invoke(null, EventArgs.Empty);
    }
}
