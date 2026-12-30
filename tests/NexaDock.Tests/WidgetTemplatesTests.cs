using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using NexaDock.Core.Abstractions;
using NexaDock.Core.Layout;
using NexaDock.Core.Models;
using NexaDock.Core.Productivity;
using NexaDock.Core.Theming;
using NexaDock.UI.Theming;
using NexaDock.UI.Widgets;

namespace NexaDock.Tests;

/// <summary>A style used before the line that defines it only fails when the card opens, so every template is built here.</summary>
[Collection("WPF")]
public sealed class WidgetTemplatesTests
{
    [Fact]
    public void EveryTemplateFindsItsResources()
    {
        var failures = new List<string>();
        var built = 0;
        OnUiThread(failures, () =>
        {
            var templates = Templates();
            foreach (var key in templates.Keys)
            {
                try
                {
                    if (templates[key] is DataTemplate template)
                    {
                        template.LoadContent();
                        built++;
                    }
                }
                catch (Exception ex)
                {
                    failures.Add($"{key}: {ex.GetBaseException().Message}");
                }
            }
        });

        Assert.Empty(failures);
        Assert.True(built > 20, $"Only {built} templates were built.");
    }

    [Fact]
    public void The_note_icon_is_readable_in_every_note_colour_on_light_and_dark_glass()
    {
        var failures = new List<string>();
        var seen = new HashSet<Color>();
        OnUiThread(failures, () =>
        {
            foreach (var theme in ThemePalettes.All)
            {
                foreach (var behind in new[] { new Rgb(255, 255, 255), new Rgb(24, 26, 32) })
                {
                    var glass = GlassContrast.Adapt(theme, 0.55, false, [behind], wasLight: false);
                    var alpha = GlassContrast.TintAlpha(glass, 0.55, nativeBlur: false);
                    var tile = (FrameworkElement)((DataTemplate)Templates()["NotesWidget.Tile"]!).LoadContent();
                    ThemeResources.Apply(tile.Resources, GlassBrushes.Create(glass, 0.55, BackdropKind.TranslucentFallback, [behind]), DockMetrics.For(default), 6);
                    var icon = (TextBlock)LogicalTreeHelper.FindLogicalNode(tile, "NoteIcon");
                    for (var c = 0; c < NoteBook.ColorCount; c++)
                    {
                        tile.DataContext = new { Active = new NoteTab(StickyNote.Create(c), ".", () => { }), Preview = "x", CountText = "" };
                        System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
                        var shown = ((SolidColorBrush)icon.Foreground).Color;
                        seen.Add(shown);
                        var contrast = GlassContrast.Contrast(shown.ToString(), glass, alpha, [behind]);
                        if (contrast < GlassContrast.IconContrast - 0.01)
                        {
                            failures.Add($"{theme.Id}, note colour {c} over {behind.Hex}: {shown} has {contrast:0.00}");
                        }
                    }
                }
            }
        });

        Assert.Empty(failures);
        Assert.True(seen.Count >= NoteBook.ColorCount * 2, $"only {seen.Count} different colours, so the note colour is not used");
    }

    private static ResourceDictionary Templates()
    {
        _ = System.IO.Packaging.PackUriHelper.UriSchemePack;
        return (ResourceDictionary)Application.LoadComponent(new Uri("/NexaDock.UI;component/Views/WidgetTemplates.xaml", UriKind.Relative));
    }

    private static void OnUiThread(List<string> failures, Action work)
    {
        var thread = new Thread(() =>
        {
            try
            {
                work();
            }
            catch (Exception ex)
            {
                failures.Add(ex.ToString());
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
    }
}
