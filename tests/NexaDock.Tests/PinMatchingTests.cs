using NexaDock.Core.Abstractions;

namespace NexaDock.Tests;

public class PinMatchingTests
{
    private const string Root = @"C:\Users\u\AppData\Local\Discord";

    private static TrackedWindow Window(string? exe, string? aumid = null) =>
        new(IntPtr.Zero, "Discord", 1, exe, aumid, false, false);

    [Fact]
    public void Launcher_pin_matches_window_of_versioned_app_folder()
    {
        var pin = new ShortcutIdentity(Root + @"\Discord.exe", "com.squirrel.Discord.Discord");
        Assert.True(pin.Matches(Window(Root + @"\app-1.0.9273\Discord.exe")));
    }

    [Theory]
    [InlineData(@"C:\Users\u\AppData\Local\Discord\app-1.0.9273\Other.exe")] // different exe
    [InlineData(@"C:\Users\u\AppData\Local\Slack\app-4.0\Discord.exe")] // different app folder
    [InlineData(@"C:\Users\u\AppData\Local\Discord\bin\Discord.exe")] // not a versioned folder
    public void Versioned_match_needs_same_name_root_and_app_folder(string exe)
    {
        var pin = new ShortcutIdentity(Root + @"\Discord.exe", null);
        Assert.False(pin.Matches(Window(exe)));
    }

    [Theory]
    [InlineData(@"C:\A\Update.exe", "--processStart Discord.exe", @"C:\A\Discord.exe")]
    [InlineData(@"C:\A\Update.exe", "--processStart \"My App.exe\" --process-start-args x", @"C:\A\My App.exe")]
    [InlineData(@"C:\A\Update.exe", null, @"C:\A\Update.exe")]
    [InlineData(@"C:\A\Discord.exe", "--processStart Discord.exe", @"C:\A\Discord.exe")]
    public void Squirrel_update_shortcut_resolves_to_app_launcher(string target, string? args, string expected) =>
        Assert.Equal(expected, ShortcutIdentity.ResolveSquirrel(target, args));
}
