using System.Diagnostics;
using System.IO;
using System.Windows;
using Microsoft.Win32;
using NexaDock.Core;
using NexaDock.UI.Localization;
using NexaDock.UI.Services;

namespace NexaDock.App;

/// <summary>
/// Lists the per-user install in Settings › Apps (with its version, size and icon) and removes it
/// from there: <c>NexaDock.exe --uninstall</c>. Nothing outside the user's profile is touched.
/// </summary>
public static class Uninstaller
{
    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\NexaDock";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    private static string InstallDir => AppContext.BaseDirectory.TrimEnd('\\');

    private static string Exe => Path.Combine(InstallDir, "NexaDock.exe");

    internal static string StartMenuShortcut => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "NexaDock.lnk");

    /// <summary>Writes or refreshes the Apps list entry; only for the installed copy.</summary>
    public static void Register()
    {
        if (!UpdateService.IsInstalledCopy)
        {
            return;
        }

        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(UninstallKey);
            key.SetValue("DisplayName", ProductInfo.Name);
            key.SetValue("DisplayVersion", ProductInfo.Version);
            key.SetValue("Publisher", ProductInfo.Name);
            key.SetValue("DisplayIcon", Exe + ",0");
            key.SetValue("InstallLocation", InstallDir);
            key.SetValue("UninstallString", $"\"{Exe}\" --uninstall");
            key.SetValue("QuietUninstallString", $"\"{Exe}\" --uninstall --quiet");
            key.SetValue("URLInfoAbout", "https://github.com/Borna434/nexadock");
            key.SetValue("NoModify", 1, RegistryValueKind.DWord);
            key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            key.SetValue("EstimatedSize", (int)(FolderBytes(InstallDir) / 1024), RegistryValueKind.DWord);
            if (key.GetValue("InstallDate") is null)
            {
                key.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture));
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            // The Apps entry is a convenience; NexaDock works without it.
        }
    }

    /// <summary>
    /// Runs in a fresh process (no bar): closes the running NexaDock, which restores the taskbar,
    /// asks about personal data, removes the shortcut, the startup entry, the Apps entry and,
    /// once this process has exited, the program folder.
    /// </summary>
    public static void Run(bool quiet)
    {
        // The whole program folder is deleted below. A copy started from anywhere else (an unzipped
        // download, a build) may share its folder with other files, so it never removes anything.
        if (!UpdateService.IsInstalledCopy)
        {
            if (!quiet)
            {
                MessageBox.Show(Loc.F("uninstall.notInstalled", InstallDir), Loc.F("uninstall.title", ProductInfo.Name),
                    MessageBoxButton.OK, MessageBoxImage.Information);
            }

            return;
        }

        var removeData = false;
        if (!quiet)
        {
            var answer = MessageBox.Show(
                Loc.T("uninstall.ask"), Loc.F("uninstall.title", ProductInfo.Name),
                MessageBoxButton.YesNoCancel, MessageBoxImage.Question, MessageBoxResult.No);
            if (answer == MessageBoxResult.Cancel)
            {
                return;
            }

            removeData = answer == MessageBoxResult.Yes;
        }

        if (EventWaitHandle.TryOpenExisting(ProductInfo.ExitEventName, out var exit))
        {
            exit.Set();
            exit.Dispose();
        }

        var me = Environment.ProcessId;
        foreach (var other in Process.GetProcessesByName("NexaDock").Where(p => p.Id != me))
        {
            other.WaitForExit(15_000);
            other.Dispose();
        }

        using (var run = Registry.CurrentUser.OpenSubKey(RunKey, writable: true))
        {
            if (run?.GetValue("NexaDock") is string value && value.Contains(InstallDir, StringComparison.OrdinalIgnoreCase))
            {
                run.DeleteValue("NexaDock", throwOnMissingValue: false);
            }
        }

        Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, throwOnMissingSubKey: false);
        TryDelete(() => File.Delete(StartMenuShortcut));

        var data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), ProductInfo.DataFolderName);
        var command = $"/c ping -n 3 127.0.0.1 >nul & rmdir /s /q \"{InstallDir}\"" + (removeData ? $" & rmdir /s /q \"{data}\"" : string.Empty);
        Process.Start(new ProcessStartInfo("cmd.exe", command) { CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = Path.GetTempPath() })?.Dispose();

        if (!quiet)
        {
            MessageBox.Show(Loc.T(removeData ? "uninstall.doneAll" : "uninstall.doneKept"), Loc.F("uninstall.title", ProductInfo.Name),
                MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private static long FolderBytes(string dir)
    {
        try
        {
            return new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    private static void TryDelete(Action delete)
    {
        try
        {
            delete();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
