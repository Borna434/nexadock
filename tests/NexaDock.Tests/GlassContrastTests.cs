using NexaDock.Core.Models;
using NexaDock.Core.Theming;

namespace NexaDock.Tests;

public class GlassContrastTests
{
    private const double Opacity = 0.55; // the default

    private static readonly Rgb White = new(255, 255, 255);
    private static readonly Rgb Dark = new(24, 26, 32);

    private static readonly string[] Wallpapers = ["#1C50B8", "#050507", "#FAFAF5", "#FF0000", "#00FF00", "#0000FF", "#FFD400", "#7A1FA2"];

    private static ThemePalette Adapt(DockThemeId theme, IReadOnlyList<Rgb> behind, bool wasLight = false, string? accent = null)
    {
        var palette = ThemePalettes.Get(theme);
        return GlassContrast.Adapt(accent is null ? palette : palette with { Accent = accent }, Opacity, nativeBlur: true, behind, wasLight);
    }

    private static double Contrast(string colour, ThemePalette p, IReadOnlyList<Rgb> behind) =>
        GlassContrast.Contrast(colour, p, GlassContrast.TintAlpha(p, Opacity, nativeBlur: true), behind);

    private static Rgb Grey(int v) => new((byte)v, (byte)v, (byte)v);

    [Fact]
    public void The_ratio_follows_wcag()
    {
        Assert.Equal(21, GlassContrast.Ratio(White, new Rgb(0, 0, 0)), 3);
        Assert.Equal(4.48, GlassContrast.Ratio(new Rgb(0x77, 0x77, 0x77), White), 2);
    }

    [Theory]
    [EveryTheme]
    public void Text_is_readable_over_a_white_window_and_a_dark_one(DockThemeId theme)
    {
        foreach (var behind in new[] { White, Dark })
        {
            var p = Adapt(theme, [behind]);
            Assert.True(Contrast(p.Foreground, p, [behind]) >= 4.5, $"{theme} main over {behind.Hex}: {Contrast(p.Foreground, p, [behind]):0.00}");
            Assert.True(Contrast(p.SecondaryForeground, p, [behind]) >= 3.8, $"{theme} secondary over {behind.Hex}: {Contrast(p.SecondaryForeground, p, [behind]):0.00}");
        }
    }

    [Theory]
    [EveryTheme]
    public void Any_wallpaper_colour_makes_a_readable_icon(DockThemeId theme)
    {
        foreach (var colour in Wallpapers)
        {
            foreach (var grey in new[] { 0, 40, 96, 128, 160, 200, 255 })
            {
                IReadOnlyList<Rgb> behind = [Grey(grey)];
                var p = Adapt(theme, behind, accent: colour);
                Assert.True(Contrast(p.Accent, p, behind) >= GlassContrast.IconContrast - 0.01,
                    $"{theme}, wallpaper {colour} over grey {grey}: {p.Accent} has {Contrast(p.Accent, p, behind):0.00}");
            }
        }
    }

    [Fact]
    public void A_colour_that_is_readable_already_stays_as_it_is()
    {
        Assert.Equal(GlassContrast.Parse("#8AB4FF"), GlassContrast.Parse(Adapt(DockThemeId.Glass, [Dark], accent: "#8AB4FF").Accent));
    }

    [Fact]
    public void Clear_glass_keeps_its_look_over_dark_and_medium_backgrounds()
    {
        var glass = ThemePalettes.Get(DockThemeId.Glass);
        foreach (var grey in new[] { 0, 60, 120, 140 })
        {
            var p = Adapt(DockThemeId.Glass, [Grey(grey)]);
            Assert.Equal((glass.TintTop, glass.TintStrength, glass.Foreground), (p.TintTop, p.TintStrength, p.Foreground));
        }

        Assert.False(Adapt(DockThemeId.Glass, [White]).IsDark);
        Assert.Equal(glass.TintStrength, Adapt(DockThemeId.Glass, [White]).TintStrength); // light, but just as clear
    }

    [Fact]
    public void Clear_glass_does_not_flicker_between_white_and_dark_text()
    {
        // Somewhere there is a background where the bar keeps whichever text it has.
        var keeps = Enumerable.Range(0, 256).Where(g =>
            Adapt(DockThemeId.Glass, [Grey(g)], wasLight: false).IsDark && !Adapt(DockThemeId.Glass, [Grey(g)], wasLight: true).IsDark).ToList();
        Assert.True(keeps.Count >= 10, $"only {keeps.Count} grey levels");
    }

    [Fact]
    public void Half_a_white_window_turns_the_text_dark_but_one_bright_spot_does_not()
    {
        var half = Enumerable.Repeat(White, 8).Concat(Enumerable.Repeat(Dark, 8)).ToList();
        var spot = Enumerable.Repeat(Dark, 15).Append(White).ToList();

        var p = Adapt(DockThemeId.Glass, half);

        Assert.False(p.IsDark);
        Assert.True(Contrast(p.Foreground, p, half) >= 3, $"{Contrast(p.Foreground, p, half):0.00}");
        Assert.True(Adapt(DockThemeId.Glass, spot).IsDark);
    }

    [Theory]
    [InlineData("#1C50B8", "#FFFFFFFF")]
    [InlineData("#8AB4FF", "#FF0B0F18")]
    [InlineData("#FFD400", "#FF0B0F18")]
    public void Text_on_an_accent_fill_is_white_or_dark(string fill, string expected) => Assert.Equal(expected, GlassContrast.On(fill));

    [Fact]
    public void A_strip_becomes_its_average_colours()
    {
        byte[] strip = [0, 0, 0, 255, 0, 0, 200, 255, 255, 255, 255, 255, 255, 255, 255, 255]; // BGRA: black, red, white, white
        Assert.Equal([new Rgb(100, 0, 0), White], GlassContrast.Pieces(strip, 4, 1, 2));
        Assert.Empty(GlassContrast.Pieces([], 4, 1, 2));
        Assert.False(GlassContrast.Differs([Grey(100)], [Grey(110)]));
        Assert.True(GlassContrast.Differs([Grey(100)], [Grey(140)]));
    }

    [Theory]
    [EveryTheme]
    public void What_is_behind_can_be_worked_out_from_the_glass(DockThemeId theme)
    {
        foreach (var behind in new[] { White, Dark, new Rgb(28, 80, 184) })
        {
            foreach (var p in new[] { ThemePalettes.Get(theme), Adapt(theme, [behind]) })
            {
                var alpha = GlassContrast.TintAlpha(p, Opacity, nativeBlur: true);
                var shown = GlassContrast.Surface(p, alpha, behind, 0.06, tile: false);
                Assert.False(GlassContrast.Differs([behind], [GlassContrast.Behind(shown, p, alpha, 0.06)], GlassContrast.Tolerance(alpha) / 2),
                    $"{theme}: {behind.Hex} came back as {GlassContrast.Behind(shown, p, alpha, 0.06).Hex}");
            }
        }
    }

    private sealed class EveryThemeAttribute : Xunit.Sdk.DataAttribute
    {
        public override IEnumerable<object[]> GetData(System.Reflection.MethodInfo testMethod) =>
            ThemePalettes.All.Select(p => new object[] { p.Id });
    }
}
