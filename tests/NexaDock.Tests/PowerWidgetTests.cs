using System.Reflection;
using NexaDock.Core.Abstractions;
using NexaDock.Core.Models;
using NexaDock.Core.Settings;
using NexaDock.Core.Widgets;
using NexaDock.UI.Widgets;

namespace NexaDock.Tests;

public class PowerWidgetTests
{
    [Fact]
    public void The_button_asks_first_and_shuts_down_only_after_a_yes()
    {
        var (widget, calls) = Create();
        var closed = 0;
        widget.CloseCardRequested += (_, _) => closed++;

        Assert.True(widget.HasCard); // a click opens the question instead of OnClick
        widget.ApplySettings(new DockSettings());
        Assert.True(widget.HasCard);

        widget.CancelCommand.Execute(null);
        Assert.Empty(calls);

        widget.ConfirmCommand.Execute(null);
        Assert.Equal([nameof(IShellCommands.ShutDown)], calls);
        Assert.Equal(2, closed);
    }

    [Fact]
    public void With_the_question_off_one_click_shuts_down()
    {
        var (widget, calls) = Create();
        widget.ApplySettings(new DockSettings { ConfirmShutDown = false });

        Assert.False(widget.HasCard);
        widget.OnClick();

        Assert.Equal([nameof(IShellCommands.ShutDown)], calls);
    }

    [Fact]
    public void Settings_saved_before_the_option_existed_ask_too()
    {
        Assert.True(SettingsSerializer.Deserialize("{\"SchemaVersion\":3}")!.ConfirmShutDown);

        var off = new DockSettings { ConfirmShutDown = false };
        Assert.False(SettingsSerializer.Deserialize(SettingsSerializer.Serialize(off))!.ConfirmShutDown);
        Assert.NotEqual(new DockSettings(), off); // or the change would not be saved
    }

    private static (PowerWidget Widget, List<string> Calls) Create()
    {
        var shell = DispatchProxy.Create<IShellCommands, Recorder>();
        return (new PowerWidget(WidgetPlacement.Create(WidgetTypes.Power), shell), ((Recorder)(object)shell).Calls);
    }

    /// <summary>Records calls; never touches Windows.</summary>
    public class Recorder : DispatchProxy
    {
        public List<string> Calls { get; } = [];

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            Calls.Add(targetMethod!.Name);
            return null;
        }
    }
}
