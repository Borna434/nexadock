using System.Windows;
using NexaDock.Core.Abstractions;
using NexaDock.Core.Usage;
using NexaDock.UI.Localization;
using NexaDock.UI.ViewModels;

namespace NexaDock.UI.Views;

/// <summary>
/// The first-run welcome: language, where the bar sits and how big it is, whether it replaces the
/// Windows taskbar and starts with Windows, and what can be connected. Every choice is the same
/// setting Settings shows, applied at once.
/// </summary>
public partial class WelcomeWindow : Window
{
    private readonly SettingsViewModel _viewModel;
    private readonly IAppShell _shell;

    public WelcomeWindow(SettingsViewModel viewModel, IEnumerable<IAiService> ai, IAppShell shell)
    {
        _viewModel = viewModel;
        _shell = shell;
        InitializeComponent();
        DataContext = viewModel;
        Closed += (_, _) => _viewModel.Dispose();
        Loaded += async (_, _) =>
        {
            var found = await Task.Run(() => ai.Where(s => s.IsFound).Select(s => s.Name).ToList());
            AiStatus.Text = found.Count == 0 ? Loc.T("welcome.aiMissing") : Loc.F("welcome.aiFound", string.Join(", ", found));
        };
    }

    private void OnCalendar(object sender, RoutedEventArgs e)
    {
        _shell.ShowSettings("calendar");
        Close();
    }

    private void OnDone(object sender, RoutedEventArgs e) => Close();
}
