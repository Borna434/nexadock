using NexaDock.Core.Abstractions;

namespace NexaDock.Tests;

public class ExitRulesTests
{
    /// <summary>An update, a script or a restart that waited for an answer would hang.</summary>
    [Fact]
    public void Only_a_click_on_exit_asks_first()
    {
        var asks = Enum.GetValues<ExitSource>().Where(ExitRules.NeedsConfirmation);
        Assert.Equal([ExitSource.BarMenu, ExitSource.TrayIcon], asks);
    }
}
