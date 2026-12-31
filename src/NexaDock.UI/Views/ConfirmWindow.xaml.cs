using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using NexaDock.UI.Theming;
using NexaDock.UI.ViewModels;

namespace NexaDock.UI.Views;

/// <summary>
/// A yes/no question in the look of the bar's menus, in the middle of the display the pointer is on.
/// "No" has the focus, so Enter, Space and Esc all keep things as they are.
/// </summary>
public partial class ConfirmWindow : Window
{
    public ConfirmWindow(DockViewModel dock, string heading, string body, string confirm, string cancel)
    {
        InitializeComponent();
        if (dock.CardBrushes is { } brushes)
        {
            ThemeResources.Apply(Resources, brushes, dock.Metrics, dock.Spacing);
        }

        Title = heading;
        Heading.Text = heading;
        Body.Text = body;
        ConfirmButton.Content = confirm;
        CancelButton.Content = cancel;
    }

    /// <summary>True once the question was answered with yes.</summary>
    public bool Confirmed { get; private set; }

    /// <summary>The bar never has the focus itself, so Windows may refuse a plain Activate.</summary>
    public void TakeFocus()
    {
        Activate();
        DockWindow.ForceForeground(new WindowInteropHelper(this).Handle);
        CancelButton.Focus();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Close();
        }
    }

    private void OnConfirm(object sender, RoutedEventArgs e)
    {
        Confirmed = true;
        Close();
    }

    private void OnCancel(object sender, RoutedEventArgs e) => Close();
}
