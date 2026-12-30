using System.Windows.Controls;
using NexaDock.Core.Tray;
using NexaDock.UI.Views;

namespace NexaDock.Tests;

[Collection("WPF")] // WPF's shared state does not stand two threads creating controls at once
public class TrayMenuTests
{
    private static TrayMenuItem Item(string text, bool enabled = true) => new(text, IsEnabled: enabled);

    [Theory]
    [InlineData("Copy\tCtrl+C", "Copy", "Ctrl+C")]
    [InlineData("  Open  ", "Open", "")]
    [InlineData("", "", "")]
    public void Key_hints_are_split_off(string raw, string text, string shortcut) =>
        Assert.Equal((text, shortcut), TrayMenus.Split(raw));

    [Theory]
    [InlineData("&Close", "_Close")]
    [InlineData("Save && quit", "Save & quit")]
    [InlineData("my_file", "my__file")]
    [InlineData("R & D", "R & D")]
    [InlineData("End&", "End&")]
    public void Access_keys_and_underscores_keep_the_apps_text(string text, string wpf) =>
        Assert.Equal(wpf, TrayMenus.ToAccessText(text));

    [Fact]
    public void A_menu_with_a_line_that_has_no_text_is_left_to_the_app()
    {
        Assert.True(TrayMenus.IsComplete([Item("Open"), TrayMenuItem.Separator, Item("Quit")]));
        Assert.False(TrayMenus.IsComplete([Item("Open"), Item("")]));
        Assert.False(TrayMenus.IsComplete([TrayMenuItem.Separator]));
        Assert.False(TrayMenus.IsComplete([]));
        Assert.False(TrayMenus.IsComplete([Item("More") with { Children = [Item("")] }]));
    }

    [Fact]
    public void A_command_is_found_again_by_its_text_and_never_mistaken_for_another()
    {
        var step = new TrayMenuStep(1, "Mute");
        Assert.Equal(1, TrayMenus.Find([Item("Open"), Item("Mute")], step));
        Assert.Equal(2, TrayMenus.Find([Item("Open"), Item("New line"), Item("Mute")], step)); // moved
        Assert.Equal(-1, TrayMenus.Find([Item("Open"), Item("Quit")], step)); // now another command stands there
        Assert.Equal(-1, TrayMenus.Find([Item("Open"), Item("Mute", enabled: false)], step));
        Assert.Equal(-1, TrayMenus.Find([Item("Mute"), Item("x"), Item("Mute")], step)); // which one?
        Assert.Equal(1, TrayMenus.Find([Item("Mute"), Item("Mute")], step)); // still in its place
    }

    [Fact]
    public void The_bars_menu_shows_the_apps_lines_and_reports_the_way_to_the_chosen_one() => Sta(() =>
    {
        IReadOnlyList<TrayMenuStep>? chosen = null;
        var calls = 0;
        var menu = new ContextMenu();
        GlassMenu.Fill(menu,
        [
            TrayMenuItem.Separator,
            new TrayMenuItem("&Open", "Enter", IsDefault: true),
            TrayMenuItem.Separator,
            TrayMenuItem.Separator,
            new TrayMenuItem("Status", Children: [new TrayMenuItem("Away", IsChecked: true), new TrayMenuItem("Busy", IsEnabled: false)]),
            new TrayMenuItem("Devices", ChildrenUnread: true),
            TrayMenuItem.Separator,
        ], path => { chosen = path; calls++; });

        Assert.Equal(4, menu.Items.Count); // one separator is left, between commands
        Assert.IsType<Separator>(menu.Items[1]);
        var open = (MenuItem)menu.Items[0]!;
        Assert.Equal("_Open", open.Header);
        Assert.Equal("Enter", open.InputGestureText);

        var status = (MenuItem)menu.Items[2]!;
        var away = (MenuItem)status.Items[0]!;
        Assert.True(away.IsChecked);
        Assert.False(((MenuItem)status.Items[1]!).IsEnabled);
        away.RaiseEvent(new System.Windows.RoutedEventArgs(MenuItem.ClickEvent));
        Assert.Equal([new TrayMenuStep(4, "Status"), new TrayMenuStep(0, "Away")], chosen);
        Assert.Equal(1, calls);

        ((MenuItem)menu.Items[3]!).RaiseEvent(new System.Windows.RoutedEventArgs(MenuItem.ClickEvent));
        Assert.Null(chosen); // that submenu is opened in the app's own menu
    });

    [Theory]
    [InlineData("Store|Library|-|Exit", 4)]
    [InlineData("Store|Library|-|Exit|Store|Library|-|Exit", 4)]   // listed twice while the app builds it
    [InlineData("Store|Library|-|Exit|Store|Library|-|Exit|Store", 4)]
    [InlineData("On|On|On|On", 4)]
    [InlineData("A|B|A|B", 4)]
    [InlineData("Store|Library|-|Exit|Store|Library|-|Help", 8)]
    [InlineData("", 0)]
    public void A_menu_listed_several_times_counts_once(string lines, int expected)
    {
        var items = lines.Split('|', StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l == "-" ? TrayMenuItem.Separator : new TrayMenuItem(l)).ToList();
        Assert.Equal(expected, TrayMenus.CountOnce(items));
    }

    private static void Sta(Action test)
    {
        Exception? failed = null;
        var thread = new Thread(() =>
        {
            try
            {
                test();
            }
            catch (Exception ex)
            {
                failed = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failed is not null)
        {
            throw new Xunit.Sdk.XunitException(failed.ToString());
        }
    }
}
