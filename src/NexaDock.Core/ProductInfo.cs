namespace NexaDock.Core;

/// <summary>Single source of truth for product naming and well-known identifiers.</summary>
public static class ProductInfo
{
    public const string Name = "NexaDock";
    public const string Tagline = "Smart Liquid Glass bar for Windows";
    /// <summary>
    /// The app version. Its only source is &lt;Version&gt; in Directory.Build.props, which the build
    /// stamps into the assembly; the "+commit" suffix the SDK appends is dropped.
    /// </summary>
    public static string Version { get; } = ReadVersion();
    public const string Phase = "Phase 5";

    /// <summary>Folder under %LOCALAPPDATA% that holds the database and logs.</summary>
    public const string DataFolderName = "NexaDock";
    public const string DatabaseFileName = "nexadock.db";
    public const string LogFileName = "nexadock.log";

    public const string SingleInstanceMutexName = @"Local\NexaDock.SingleInstance";
    public const string ShowDockEventName = @"Local\NexaDock.ShowDock";
    public const string ShowSettingsEventName = @"Local\NexaDock.ShowSettings";
    public const string ExitEventName = @"Local\NexaDock.Exit";

    /// <summary>GitHub repository ("owner/name") whose releases deliver updates.</summary>
    public const string UpdateRepository = "Borna434/nexadock";

    public static string DisplayTitle => $"{Name} {Version}";

    internal static string ReadVersion()
    {
        var assembly = typeof(ProductInfo).Assembly;
        var informational = System.Reflection.CustomAttributeExtensions
            .GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(assembly)?.InformationalVersion;
        return CleanVersion(informational) ?? assembly.GetName().Version?.ToString(3) ?? "0.0.0";
    }

    /// <summary>"0.8.3+5f1c2ab" → "0.8.3"; empty → null.</summary>
    public static string? CleanVersion(string? informational)
    {
        if (string.IsNullOrWhiteSpace(informational))
        {
            return null;
        }

        var plus = informational.IndexOf('+');
        return (plus >= 0 ? informational[..plus] : informational).Trim();
    }
}
