using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using Microsoft.Win32;
using NexaDock.Core;
using NexaDock.Core.Updates;
using NexaDock.Infrastructure;
using NexaDock.Infrastructure.Updates;
using NexaDock.UI.Localization;
using NexaDock.UI.Services;
using NexaDock.Windows.Services;

namespace NexaDock.App;

/// <summary>
/// A release package started outside the install folder (an unzipped download) offers to install
/// itself for the current user. The folder it was started from and the user's data stay as they are.
/// </summary>
public static class Installer
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    private static string Source => Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);

    private static string InstalledExe => Path.Combine(UpdateService.InstallFolder, ProductInfo.Name + ".exe");

    private static string DeclinedPath => Path.Combine(AppPaths.DataDirectory, "install-declined.txt");

    /// <summary>
    /// Asks when it makes sense. True: the installed copy was started and this one must close;
    /// false: carry on from this folder. Call it only while no other NexaDock runs.
    /// </summary>
    public static bool Offer(string[] args)
    {
        var files = InstallPackage.ReadFileList(Source);
        var offer = InstallRules.Decide(
            Source, UpdateService.InstallFolder, files is not null, args.Length > 0, UpdateRules.Current, InstalledVersion(), ReadDeclined());
        if (offer == InstallOffer.None)
        {
            return false;
        }

        Loc.Apply(Core.Models.AppLanguage.System);
        var title = Loc.F("install.title", ProductInfo.Name);
        var question = Loc.T(offer == InstallOffer.Install ? "install.ask" : "install.askOpen");
        if (MessageBox.Show(question, title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes) != MessageBoxResult.Yes)
        {
            RememberDeclined();
            return false;
        }

        try
        {
            if (offer == InstallOffer.Install)
            {
                InstallPackage.Copy(Source, UpdateService.InstallFolder, files!);
                ShellLinkResolver.Create(Uninstaller.StartMenuShortcut, InstalledExe, UpdateService.InstallFolder, ProductInfo.Tagline);
                MoveStartupEntry();
            }

            var start = new ProcessStartInfo(InstalledExe) { UseShellExecute = false, WorkingDirectory = UpdateService.InstallFolder };
            start.ArgumentList.Add("--wait-for");
            start.ArgumentList.Add(Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
            Process.Start(start)?.Dispose();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception or System.Security.SecurityException)
        {
            MessageBox.Show(Loc.F("install.failed", ex.Message), title, MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
    }

    private static Version? InstalledVersion() =>
        File.Exists(InstalledExe) && Version.TryParse(FileVersionInfo.GetVersionInfo(InstalledExe).FileVersion, out var version) ? version : null;

    /// <summary>"Start with Windows" switched on in this folder's copy now starts the installed one.</summary>
    private static void MoveStartupEntry()
    {
        using var run = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
        if (run?.GetValue(ProductInfo.Name) is string value
            && string.Equals(value.Trim('"'), Environment.ProcessPath, StringComparison.OrdinalIgnoreCase))
        {
            run.SetValue(ProductInfo.Name, $"\"{InstalledExe}\"");
        }
    }

    private static string? ReadDeclined()
    {
        try
        {
            return File.Exists(DeclinedPath) ? File.ReadAllText(DeclinedPath) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static void RememberDeclined()
    {
        try
        {
            File.WriteAllText(DeclinedPath, InstallRules.DeclinedKey(Source, UpdateRules.Current));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // It asks again next time.
        }
    }
}
