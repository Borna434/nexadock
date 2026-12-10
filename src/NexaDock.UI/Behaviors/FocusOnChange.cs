using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace NexaDock.UI.Behaviors;

/// <summary>Moves keyboard focus into a text box (caret at the end) when it appears and whenever the bound value changes.</summary>
public static class FocusOnChange
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.RegisterAttached(
        "Value", typeof(object), typeof(FocusOnChange), new PropertyMetadata(null, OnValueChanged));

    public static object? GetValue(DependencyObject d) => d.GetValue(ValueProperty);

    public static void SetValue(DependencyObject d, object? v) => d.SetValue(ValueProperty, v);

    private static void OnValueChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBox box)
        {
            return;
        }

        if (e.OldValue is null)
        {
            // First binding: focus once the card is on screen, so Ctrl+V works straight away.
            box.Loaded += OnLoaded;
            return;
        }

        FocusEnd(box);
    }

    private static void OnLoaded(object sender, RoutedEventArgs e)
    {
        var box = (TextBox)sender;
        box.Loaded -= OnLoaded;
        FocusEnd(box);
    }

    private static void FocusEnd(TextBox box)
    {
        box.Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            box.Focus();
            box.CaretIndex = box.Text.Length;
        });
    }
}
