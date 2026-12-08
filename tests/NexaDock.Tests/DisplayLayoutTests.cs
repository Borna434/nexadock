using NexaDock.Core.Layout;
using NexaDock.Core.Models;
using NexaDock.Core.Settings;
using NexaDock.Core.Widgets;

namespace NexaDock.Tests;

public class DisplayLayoutTests
{
    private const string Second = @"\\.\DISPLAY2";

    [Fact]
    public void A_display_without_its_own_layout_gets_apps_and_clock()
    {
        var types = BarLayouts.Get(new DockSettings { SameBarOnEveryDisplay = false }, Second).Select(w => w.TypeId);

        Assert.Equal([WidgetTypes.Apps, WidgetTypes.Clock], types);
    }

    [Fact]
    public void Default_secondary_layout_has_stable_ids()
    {
        Assert.Equal(WidgetCatalog.SecondaryLayout(Second), WidgetCatalog.SecondaryLayout(Second));
    }

    [Fact]
    public void Editing_an_extra_bar_leaves_the_main_bar_alone()
    {
        var s = new DockSettings { SameBarOnEveryDisplay = false, Widgets = [WidgetPlacement.Create(WidgetTypes.Weather)] };
        var layout = new[] { WidgetPlacement.Create(WidgetTypes.Apps), WidgetPlacement.Create(WidgetTypes.Volume) };

        var changed = BarLayouts.With(s, Second, layout);

        Assert.Equal(s.Widgets, changed.Widgets);
        Assert.Equal(layout, BarLayouts.Get(changed, Second));
        Assert.Equal(layout, BarLayouts.Get(changed, @"\\.\display2")); // device names ignore case
        Assert.Single(BarLayouts.With(changed, Second, layout).DisplayLayouts);
    }

    [Fact]
    public void With_the_same_bar_everywhere_every_display_shares_the_main_layout()
    {
        var s = new DockSettings { Widgets = [WidgetPlacement.Create(WidgetTypes.Weather)] };
        Assert.Equal(s.Widgets, BarLayouts.Get(s, Second));

        var layout = new[] { WidgetPlacement.Create(WidgetTypes.Apps) };
        var changed = BarLayouts.With(s, Second, layout);
        Assert.Equal(layout, changed.Widgets); // editing any bar edits them all
        Assert.Empty(changed.DisplayLayouts);
    }

    [Fact]
    public void Display_layouts_and_the_switch_survive_saving()
    {
        var s = BarLayouts.With(new DockSettings { ShowOnAllDisplays = false }, Second,
            [WidgetPlacement.Create(WidgetTypes.Apps), WidgetPlacement.Create(WidgetTypes.Clock)]);

        var json = SettingsSerializer.Serialize(s);
        var back = SettingsSerializer.Deserialize(json)!;

        Assert.False(back.ShowOnAllDisplays);
        Assert.Equal(BarLayouts.Get(SettingsNormalizer.Normalize(s), Second), BarLayouts.Get(back, Second));
    }

    [Fact]
    public void Old_settings_show_bars_on_every_display()
    {
        Assert.True(SettingsSerializer.Deserialize("{\"SchemaVersion\":3}")!.ShowOnAllDisplays);
    }
}

public class BarStylesTests
{
    private const string Second = @"\.\DISPLAY2";

    [Fact]
    public void Extra_bar_follows_the_main_bar_until_it_has_its_own_style()
    {
        var s = NexaDock.Core.Models.DockSettings.Default with { Edge = NexaDock.Core.Models.DockEdge.Bottom, Size = NexaDock.Core.Models.DockSizePreset.Medium };
        Assert.Equal(NexaDock.Core.Models.DockEdge.Bottom, NexaDock.Core.Layout.BarStyles.Effective(s, Second).Edge);

        s = NexaDock.Core.Layout.BarStyles.WithEdge(s, Second, NexaDock.Core.Models.DockEdge.Top);
        s = NexaDock.Core.Layout.BarStyles.WithSize(s, Second, NexaDock.Core.Models.DockSizePreset.Small);
        var own = NexaDock.Core.Layout.BarStyles.Effective(s, Second);
        Assert.Equal(NexaDock.Core.Models.DockEdge.Top, own.Edge);
        Assert.Equal(NexaDock.Core.Models.DockSizePreset.Small, own.Size);
        Assert.Equal(NexaDock.Core.Models.DockEdge.Bottom, NexaDock.Core.Layout.BarStyles.Effective(s, null).Edge);

        var back = NexaDock.Core.Settings.SettingsSerializer.Deserialize(NexaDock.Core.Settings.SettingsSerializer.Serialize(s))!;
        Assert.Equal(s.DisplayStyles, back.DisplayStyles);

        s = NexaDock.Core.Layout.BarStyles.With(s, Second, null, null);
        Assert.Empty(s.DisplayStyles);
    }
}
