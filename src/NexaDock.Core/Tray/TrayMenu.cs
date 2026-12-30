namespace NexaDock.Core.Tray;

/// <summary>One line of a background app's own menu, as read from it.</summary>
/// <param name="Text">The app's text as written, with <c>&amp;</c> marking the access key.</param>
/// <param name="Shortcut">Key hint shown at the right edge, or empty.</param>
/// <param name="Children">The submenu; empty for a plain item.</param>
/// <param name="ChildrenUnread">It has a submenu that could not be read ahead of time.</param>
public sealed record TrayMenuItem(
    string Text,
    string Shortcut = "",
    bool IsSeparator = false,
    bool IsEnabled = true,
    bool IsChecked = false,
    bool IsDefault = false,
    IReadOnlyList<TrayMenuItem>? Children = null,
    bool ChildrenUnread = false)
{
    public static TrayMenuItem Separator { get; } = new(string.Empty, IsSeparator: true, IsEnabled: false);

    public bool HasChildren => Children is { Count: > 0 };
}

/// <summary>One step on the way to an item: where it stands, and what it says there.</summary>
public readonly record struct TrayMenuStep(int Index, string Text);

/// <summary>Reads and works the menus background apps open for their icons.</summary>
public interface ITrayMenuReader
{
    /// <summary>Sends a click to an app and reads the menu it opens; null when it opened none, or left its own on screen.</summary>
    /// <param name="iconWindow">The window that owns the icon.</param>
    /// <param name="click">Sends the click to the app.</param>
    /// <param name="menusOnly">Only Windows' own menus count (left clicks often open other windows).</param>
    /// <param name="takeFocus">Gives the focus to the bar, for menus that close only that way; called on another thread.</param>
    Task<IReadOnlyList<TrayMenuItem>?> ReadAsync(IntPtr iconWindow, Action click, bool menusOnly, Action? takeFocus = null);

    /// <summary>
    /// Opens the app's menu again out of sight and presses the item at <paramref name="path"/>.
    /// When that is not possible the menu is put on screen, so the command can still be chosen there.
    /// </summary>
    Task<bool> ChooseAsync(IntPtr iconWindow, Action click, bool menusOnly, IReadOnlyList<TrayMenuStep> path);
}

/// <summary>What can be decided about a menu without Windows.</summary>
public static class TrayMenus
{
    /// <summary>Windows menus put the key hint behind a tab: "Copy\tCtrl+C".</summary>
    public static (string Text, string Shortcut) Split(string raw)
    {
        var tab = raw.IndexOf('\t');
        return tab < 0 ? (raw.Trim(), string.Empty) : (raw[..tab].Trim(), raw[(tab + 1)..].Trim());
    }

    /// <summary>The same text for WPF, which marks access keys with an underscore.</summary>
    public static string ToAccessText(string text)
    {
        var result = new System.Text.StringBuilder(text.Length + 4);
        for (var i = 0; i < text.Length; i++)
        {
            switch (text[i])
            {
                case '_':
                    result.Append("__");
                    break;
                case '&' when i + 1 < text.Length && text[i + 1] == '&':
                    result.Append('&');
                    i++;
                    break;
                case '&' when i + 1 < text.Length && !char.IsWhiteSpace(text[i + 1]):
                    result.Append('_');
                    break;
                default:
                    result.Append(text[i]);
                    break;
            }
        }

        return result.ToString();
    }

    /// <summary>
    /// A menu is only taken over when every line of it can be shown: a line without text would be
    /// a command the user cannot see.
    /// </summary>
    /// <summary>
    /// How many lines belong to the menu when it may be listed several times over, as Steam's is while
    /// it is being built. A short menu that merely repeats a line is left alone.
    /// </summary>
    public static int CountOnce(IReadOnlyList<TrayMenuItem> items)
    {
        for (var length = 3; length * 2 <= items.Count; length++)
        {
            if (Enumerable.Range(length, items.Count - length).All(i => IsSameLine(items[i], items[i - length])))
            {
                return length;
            }
        }

        return items.Count;
    }

    private static bool IsSameLine(TrayMenuItem a, TrayMenuItem b) => a.IsSeparator == b.IsSeparator && a.Text == b.Text;

    public static bool IsComplete(IReadOnlyList<TrayMenuItem> items) =>
        items.Any(i => !i.IsSeparator)
        && items.All(i => i.IsSeparator || (i.Text.Length > 0 && (i.Children is null || i.Children.Count == 0 || IsComplete(i.Children))));

    /// <summary>
    /// Where <paramref name="step"/> stands in a menu that was opened again. Apps rebuild their menu
    /// each time, so the text decides; -1 when that command is gone or can't be told apart.
    /// </summary>
    public static int Find(IReadOnlyList<TrayMenuItem> items, TrayMenuStep step)
    {
        if (step.Index >= 0 && step.Index < items.Count && Matches(items[step.Index], step))
        {
            return step.Index;
        }

        var found = -1;
        for (var i = 0; i < items.Count; i++)
        {
            if (!Matches(items[i], step))
            {
                continue;
            }

            if (found >= 0)
            {
                return -1;
            }

            found = i;
        }

        return found;
    }

    private static bool Matches(TrayMenuItem item, TrayMenuStep step) =>
        !item.IsSeparator && item.IsEnabled && string.Equals(item.Text, step.Text, StringComparison.Ordinal);
}
