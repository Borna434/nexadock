namespace NexaDock.Core.Models;

/// <summary>A launchable dock item.</summary>
/// <param name="Id">Stable unique identifier.</param>
/// <param name="Name">Display name shown in tooltips.</param>
/// <param name="Target">File path, <c>shell:AppsFolder\AUMID</c> or URI understood by the shell.</param>
public sealed record DockShortcut(
    string Id,
    string Name,
    string Target,
    string? Arguments = null,
    string? WorkingDirectory = null)
{
    public static DockShortcut Create(string name, string target, string? arguments = null) =>
        new(Guid.NewGuid().ToString("N"), name, target, arguments);
}

public static class ShortcutOrder
{
    /// <summary>
    /// Moves the shortcut with <paramref name="id"/> so it ends up at <paramref name="index"/>
    /// (clamped). Returns the same list instance when nothing changes.
    /// </summary>
    public static IReadOnlyList<DockShortcut> Move(IReadOnlyList<DockShortcut> list, string id, int index)
    {
        var from = -1;
        for (var i = 0; i < list.Count; i++)
        {
            if (list[i].Id == id)
            {
                from = i;
                break;
            }
        }

        if (from < 0)
        {
            return list;
        }

        var to = Math.Clamp(index, 0, list.Count - 1);
        if (to == from)
        {
            return list;
        }

        var result = list.ToList();
        var item = result[from];
        result.RemoveAt(from);
        result.Insert(to, item);
        return result;
    }
}
