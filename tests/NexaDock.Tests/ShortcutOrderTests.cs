using NexaDock.Core.Models;
using Xunit;

namespace NexaDock.Tests;

public class ShortcutOrderTests
{
    private static readonly DockShortcut A = new("a", "A", "a.exe");
    private static readonly DockShortcut B = new("b", "B", "b.exe");
    private static readonly DockShortcut C = new("c", "C", "c.exe");

    [Fact]
    public void MovesForwardAndBack()
    {
        Assert.Equal(["b", "c", "a"], ShortcutOrder.Move([A, B, C], "a", 2).Select(s => s.Id));
        Assert.Equal(["c", "a", "b"], ShortcutOrder.Move([A, B, C], "c", 0).Select(s => s.Id));
        Assert.Equal(["a", "c", "b"], ShortcutOrder.Move([A, B, C], "b", 2).Select(s => s.Id));
    }

    [Fact]
    public void ClampsIndexAndIgnoresUnknownOrSamePlace()
    {
        Assert.Equal(["b", "c", "a"], ShortcutOrder.Move([A, B, C], "a", 99).Select(s => s.Id));
        IReadOnlyList<DockShortcut> list = [A, B, C];
        Assert.Same(list, ShortcutOrder.Move(list, "x", 0));
        Assert.Same(list, ShortcutOrder.Move(list, "b", 1));
    }
}
