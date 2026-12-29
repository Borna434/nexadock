using System.Globalization;
using NexaDock.Core.Models;

namespace NexaDock.Core.Theming;

/// <summary>
/// Keeps text and icons readable on glass, whose real colour depends on what is behind it. Models the
/// bar's surface (what is behind, tint, sheen, tile) and adapts the palette to it.
/// </summary>
public static class GlassContrast
{
    /// <summary>WCAG contrast for normal text.</summary>
    public const double TextContrast = 4.5;

    /// <summary>WCAG contrast for icons and other graphics; the least any adapted colour aims for.</summary>
    public const double IconContrast = 3.0;

    /// <summary>Clear glass turns light below the first value and dark again only above the second, so it does not flicker.</summary>
    private const double TurnLight = 3.0;
    private const double TurnDark = 3.6;

    private static readonly Rgb White = new(255, 255, 255);
    private static readonly Rgb Black = new(0, 0, 0);

    /// <summary>Assumed behind the bar until it has been looked at.</summary>
    public static IReadOnlyList<Rgb> UnknownBehind { get; } = [new(96, 96, 96)];

    /// <summary>What Windows' own acrylic leaves of any background behind cards and panels.</summary>
    public static IReadOnlyList<Rgb> BehindCards(bool dark) => dark ? [new(36, 36, 36), new(84, 84, 84)] : [new(200, 200, 200), new(243, 243, 243)];

    public static double TintAlpha(ThemePalette palette, double opacity, bool nativeBlur)
    {
        // Without blur behind it, the surface needs more body to keep text legible.
        var alpha = Math.Clamp(opacity * palette.TintStrength, 0.05, 0.97);
        return nativeBlur ? alpha : 0.55 + alpha * 0.4;
    }

    /// <summary>Strength of the light over the glass at its top edge; it fades to nothing at the bottom.</summary>
    public static double Sheen(bool dark) => dark ? 0.10 : 0.35;

    /// <summary>Strength of a tile's plate at its top and bottom edge.</summary>
    public static (double Top, double Bottom) Tile(ThemePalette palette) =>
        ((palette.IsDark ? 0.13 : 0.62) * palette.TileStrength, (palette.IsDark ? 0.06 : 0.38) * palette.TileStrength);

    /// <summary>
    /// The palette with every text and icon colour readable over <paramref name="behind"/>. Clear glass
    /// changes between white and dark text; coloured glass keeps its colour and only thickens.
    /// </summary>
    /// <param name="wasLight">Whether the bar shows the light variant of clear glass now.</param>
    public static ThemePalette Adapt(ThemePalette palette, double opacity, bool nativeBlur, IReadOnlyList<Rgb> behind, bool wasLight)
    {
        double Of(ThemePalette p, string colour) => Contrast(colour, p, TintAlpha(p, opacity, nativeBlur), behind);

        if (palette.Id == DockThemeId.Glass)
        {
            if (Of(palette, palette.Foreground) < (wasLight ? TurnDark : TurnLight))
            {
                var light = palette with
                {
                    IsDark = false,
                    TintTop = "#FFFFFFFF", TintBottom = "#FFE3E8F0",
                    Foreground = "#FF12161F", SecondaryForeground = "#FF3A4454",
                };
                palette = Of(light, light.Foreground) > Of(palette, palette.Foreground) ? light : palette;
            }
        }
        else
        {
            while (Of(palette, palette.Foreground) < TextContrast && opacity * palette.TintStrength < 0.97)
            {
                palette = palette with { TintStrength = palette.TintStrength * 1.05 };
            }
        }

        var alpha = TintAlpha(palette, opacity, nativeBlur);
        return palette with
        {
            SecondaryForeground = Readable(palette.SecondaryForeground, palette, alpha, behind, 0.85),
            Accent = Readable(palette.Accent, palette, alpha, behind),
        };
    }

    /// <summary>
    /// The colour, made lighter on dark glass or darker on light glass until it stands out. The goal is
    /// a share of what the main text reaches, so a colour stays a colour where even white is weak.
    /// </summary>
    public static string Readable(string colour, ThemePalette palette, double tintAlpha, IReadOnlyList<Rgb> behind, double share = 0.7)
    {
        var goal = Math.Clamp(share * Contrast(palette.Foreground, palette, tintAlpha, behind), IconContrast, TextContrast);
        var from = Parse(colour);
        var towards = palette.IsDark ? White : Black;
        for (var step = 0; step < 20; step++)
        {
            var candidate = Over(towards, step * 0.05, from).Hex;
            if (Contrast(candidate, palette, tintAlpha, behind) >= goal)
            {
                return candidate;
            }
        }

        return palette.Foreground;
    }

    /// <summary>White or near-black, whichever reads better on a fill of <paramref name="fill"/>.</summary>
    public static string On(string fill)
    {
        const string Dark = "#FF0B0F18";
        return Ratio(White, Parse(fill)) >= Ratio(Parse(Dark), Parse(fill)) ? "#FFFFFFFF" : Dark;
    }

    /// <summary>
    /// Contrast of a colour on the bar, with and without a tile under it, over nearly all of what is
    /// behind: the worst tenth is left out, so one bright icon on the desktop does not decide.
    /// </summary>
    public static double Contrast(string colour, ThemePalette palette, double tintAlpha, IReadOnlyList<Rgb> behind)
    {
        var text = Parse(colour);
        return behind
            .Select(b => new[] { 0.35, 0.65 }.Min(y => Math.Min(
                Ratio(text, Surface(palette, tintAlpha, b, y, tile: false)),
                Ratio(text, Surface(palette, tintAlpha, b, y, tile: true)))))
            .Order()
            .ElementAt(behind.Count / 10);
    }

    /// <summary>Average colours of <paramref name="count"/> equal pieces of a BGRA strip, left to right.</summary>
    public static IReadOnlyList<Rgb> Pieces(ReadOnlySpan<byte> bgra, int width, int height, int count = 16)
    {
        count = Math.Min(count, width);
        if (count <= 0 || height <= 0 || bgra.Length < width * height * 4)
        {
            return [];
        }

        var pieces = new Rgb[count];
        for (var i = 0; i < count; i++)
        {
            long r = 0, g = 0, b = 0, n = 0;
            for (var y = 0; y < height; y++)
            {
                for (var x = width * i / count; x < width * (i + 1) / count; x++)
                {
                    var at = (y * width + x) * 4;
                    b += bgra[at];
                    g += bgra[at + 1];
                    r += bgra[at + 2];
                    n++;
                }
            }

            pieces[i] = new Rgb((byte)(r / n), (byte)(g / n), (byte)(b / n));
        }

        return pieces;
    }

    /// <summary>
    /// The colour behind the glass, worked out from the colour the glass shows at height
    /// <paramref name="y"/> where no tile covers it: the sheen and the tint are known, so they can be
    /// taken off again.
    /// </summary>
    public static Rgb Behind(Rgb shown, ThemePalette palette, double tintAlpha, double y)
    {
        var tint = Over(Parse(palette.TintBottom), y, Parse(palette.TintTop));
        return Without(tint, tintAlpha, Without(Parse(palette.Highlight), SheenAt(palette, y), shown));
    }

    /// <summary>
    /// How far a colour behind the glass may move before the text looks at it again. Dense glass shows
    /// little of it, and what is worked out from so little is less exact.
    /// </summary>
    public static int Tolerance(double tintAlpha) => (int)Math.Min(255, 16 / (1 - tintAlpha));

    /// <summary>Whether the view behind the bar changed enough to look at the colours again.</summary>
    public static bool Differs(IReadOnlyList<Rgb> a, IReadOnlyList<Rgb> b, int tolerance = 16) =>
        a.Count != b.Count || a.Zip(b).Any(p =>
            Math.Abs(p.First.R - p.Second.R) > tolerance || Math.Abs(p.First.G - p.Second.G) > tolerance || Math.Abs(p.First.B - p.Second.B) > tolerance);

    public static double Ratio(Rgb a, Rgb b)
    {
        var (la, lb) = (Luminance(a), Luminance(b));
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    /// <summary>"#AARRGGBB" or "#RRGGBB"; the alpha is ignored.</summary>
    public static Rgb Parse(string hex)
    {
        var rgb = uint.Parse(hex.AsSpan(hex.Length - 6), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return new Rgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
    }

    /// <param name="y">Height on the bar, 0 at the top edge and 1 at the bottom.</param>
    public static Rgb Surface(ThemePalette palette, double tintAlpha, Rgb behind, double y, bool tile)
    {
        var highlight = Parse(palette.Highlight);
        var glass = Over(highlight, SheenAt(palette, y), Over(Over(Parse(palette.TintBottom), y, Parse(palette.TintTop)), tintAlpha, behind));
        var plate = Tile(palette);
        return tile ? Over(highlight, plate.Top + (plate.Bottom - plate.Top) * y, glass) : glass;
    }

    private static double SheenAt(ThemePalette palette, double y) =>
        Sheen(palette.IsDark) * (y < 0.4 ? 1 - 0.65 * y / 0.4 : 0.35 * (1 - y) / 0.6);

    private static Rgb Without(Rgb top, double alpha, Rgb mixed)
    {
        byte Undo(byte t, byte m) => (byte)Math.Clamp(Math.Round((m - t * alpha) / (1 - alpha)), 0, 255);
        return new Rgb(Undo(top.R, mixed.R), Undo(top.G, mixed.G), Undo(top.B, mixed.B));
    }

    private static Rgb Over(Rgb top, double alpha, Rgb bottom)
    {
        byte Mix(byte t, byte b) => (byte)Math.Round(t * alpha + b * (1 - alpha));
        return new Rgb(Mix(top.R, bottom.R), Mix(top.G, bottom.G), Mix(top.B, bottom.B));
    }

    private static double Luminance(Rgb c)
    {
        static double Linear(byte v)
        {
            var s = v / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Linear(c.R) + 0.7152 * Linear(c.G) + 0.0722 * Linear(c.B);
    }
}
