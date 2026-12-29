using NexaDock.Core.Layout;
using NexaDock.Core.Models;

namespace NexaDock.Tests;

/// <summary>When the bar steps aside for a game, and when it must not flicker or cover it.</summary>
public class FullscreenRuleTests
{
    private static readonly PixelRect Left = new(0, 0, 1920, 1200);
    private static readonly PixelRect Right = new(1920, 0, 2560, 1440);

    private static readonly ScreenWindow Game = new(ScreenWindowRole.App, Left, IsBorderless: true, WasFullscreen: true);
    private static readonly ScreenWindow Discord = new(ScreenWindowRole.App, new PixelRect(200, 200, 1200, 800));
    private static readonly ScreenWindow DiscordRight = new(ScreenWindowRole.App, new PixelRect(2100, 200, 1200, 800));
    private static readonly ScreenWindow Desktop = new(ScreenWindowRole.Desktop, new PixelRect(0, 0, 4480, 1440));
    private static readonly ScreenWindow NoWindow = new(ScreenWindowRole.Passing, default);
    private static readonly ScreenWindow AltTab = new(ScreenWindowRole.Passing, Left, IsBorderless: true);

    private static bool Covered(PixelRect display, ScreenWindow front, params ScreenWindow[] stack) =>
        FullscreenRule.IsCovered(display, front, stack, systemBusy: false);

    [Fact]
    public void A_game_in_front_covers_its_display_only()
    {
        Assert.True(Covered(Left, Game, Game, Desktop));
        Assert.False(Covered(Right, Game, Game, Desktop));
    }

    [Fact]
    public void Tabbing_out_on_the_same_display_brings_the_bar_back() =>
        Assert.False(Covered(Left, Discord, Discord, Game, Desktop));

    [Fact]
    public void A_game_stays_uncovered_by_the_bar_while_the_focus_is_on_another_display()
    {
        Assert.True(Covered(Left, DiscordRight, DiscordRight, Game, Desktop));
        Assert.False(Covered(Right, DiscordRight, DiscordRight, Game, Desktop));
    }

    [Fact]
    public void The_alt_tab_overlay_is_not_a_full_screen_app() =>
        Assert.False(Covered(Left, AltTab, Discord, Desktop));

    [Fact]
    public void Alt_tab_or_no_window_in_front_does_not_show_the_bar_over_a_game()
    {
        Assert.True(Covered(Left, AltTab, Game, Discord, Desktop));
        Assert.True(Covered(Left, NoWindow, Game, Discord, Desktop));
    }

    [Fact]
    public void Show_desktop_brings_the_bar_back_even_if_the_game_is_still_open() =>
        Assert.False(Covered(Left, Desktop, Desktop, Game));

    [Fact]
    public void Start_and_our_own_windows_over_a_game_show_the_bar() =>
        Assert.False(Covered(Left, new ScreenWindow(ScreenWindowRole.Desk, new PixelRect(500, 300, 640, 800)), Game, Desktop));

    [Fact]
    public void An_overlay_that_was_never_a_game_does_not_hide_the_bar_for_good()
    {
        var overlay = new ScreenWindow(ScreenWindowRole.App, Left, IsBorderless: true); // covers the screen, never in front
        Assert.False(Covered(Left, DiscordRight, overlay, Desktop));
    }

    [Fact]
    public void A_maximized_window_reaching_over_the_edge_does_not_count_on_the_next_display()
    {
        var maximized = new ScreenWindow(ScreenWindowRole.App, new PixelRect(1912, -8, 2576, 1456), IsMaximized: true);
        Assert.True(Covered(Left, maximized, maximized, Game, Desktop));
    }

    [Theory]
    [InlineData(true, false, false, true)] // borderless, exact size: no word from Windows needed
    [InlineData(false, false, true, true)] // Windows says busy
    [InlineData(false, false, false, false)] // merely covers the screen
    [InlineData(false, true, true, false)] // maximized frameless app
    public void A_window_in_front_is_judged_as_before(bool borderless, bool maximized, bool busy, bool expected) =>
        Assert.Equal(expected, FullscreenRule.IsFullscreen(new ScreenWindow(ScreenWindowRole.App, Left, borderless, maximized), Left, busy));
}
