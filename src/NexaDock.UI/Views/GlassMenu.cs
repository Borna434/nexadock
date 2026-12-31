using System.Windows;
using System.Windows.Controls;
using NexaDock.Core.Tray;
using NexaDock.UI.Theming;

namespace NexaDock.UI.Views;

/// <summary>Icons of the bar's own menus, as characters of Segoe Fluent Icons.</summary>
public static class MenuGlyphs
{
    public const string Open = "\uE8A7";
    public const string NewWindow = "\uE78B";
    public const string Pin = "\uE718";
    public const string Unpin = "\uE77A";
    public const string Close = "\uE711";
    public const string Remove = "\uE74D";
    public const string Profile = "\uE77B";
    public const string Search = "\uE721";
    public const string Settings = "\uE713";
    public const string TaskManager = "\uE9D9";
    public const string Exit = "\uF3B1";
}

/// <summary>
/// The one look of every menu on the bar: its own right-click menus and the menus of background
/// apps, which keep their texts but not their many different designs.
/// </summary>
public static class GlassMenu
{
    private static ResourceDictionary? _styles;

    /// <param name="brushes">The colours of the cards; without them the menu uses its own dark ones.</param>
    public static ContextMenu Create(GlassBrushes? brushes)
    {
        _styles ??= new ResourceDictionary { Source = new Uri("/NexaDock.UI;component/Views/MenuStyles.xaml", UriKind.Relative) };
        var menu = new ContextMenu();
        menu.Resources.MergedDictionaries.Add(_styles);
        if (brushes is not null)
        {
            Colour(menu.Resources, brushes);
        }

        menu.SetResourceReference(FrameworkElement.StyleProperty, "Menu.Glass");
        return menu;
    }

    private static void Colour(ResourceDictionary target, GlassBrushes brushes)
    {
        target["Bar.Menu"] = brushes.Menu;
        target["Bar.Rim"] = brushes.Rim;
        target["Bar.Foreground"] = brushes.Foreground;
        target["Bar.Secondary"] = brushes.SecondaryForeground;
        target["Bar.HoverFill"] = brushes.HoverFill;
        target["Bar.Separator"] = brushes.Separator;
        target["Bar.Accent"] = brushes.Accent;
    }

    /// <param name="choose">Gets the way to the chosen item; null for a submenu that has to be opened in the app's own menu.</param>
    public static void Fill(ItemsControl menu, IReadOnlyList<TrayMenuItem> items, Action<IReadOnlyList<TrayMenuStep>?> choose) =>
        Fill(menu, items, [], choose);

    private static void Fill(ItemsControl menu, IReadOnlyList<TrayMenuItem> items, IReadOnlyList<TrayMenuStep> parents, Action<IReadOnlyList<TrayMenuStep>?> choose)
    {
        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            if (item.IsSeparator)
            {
                // Apps hide lines and leave their separators behind: never two in a row, none at the ends.
                if (menu.Items.Count > 0 && menu.Items[^1] is not Separator && items.Skip(i + 1).Any(n => !n.IsSeparator))
                {
                    menu.Items.Add(new Separator());
                }

                continue;
            }

            IReadOnlyList<TrayMenuStep> path = [.. parents, new TrayMenuStep(i, item.Text)];
            var entry = new MenuItem
            {
                Header = TrayMenus.ToAccessText(item.Text) + (item.ChildrenUnread ? "…" : string.Empty),
                InputGestureText = item.Shortcut,
                IsEnabled = item.IsEnabled,
                IsChecked = item.IsChecked,
                FontWeight = item.IsDefault ? FontWeights.SemiBold : FontWeights.Normal,
            };
            if (item.HasChildren)
            {
                Fill(entry, item.Children!, path, choose);
            }
            else
            {
                entry.Click += (_, _) => choose(item.ChildrenUnread ? null : path);
            }

            menu.Items.Add(entry);
        }
    }
}
