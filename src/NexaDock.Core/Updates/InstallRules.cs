namespace NexaDock.Core.Updates;

/// <summary>What a copy that was started outside the install folder asks the user.</summary>
public enum InstallOffer
{
    /// <summary>Nothing: just run.</summary>
    None,

    /// <summary>Install this copy (or replace an older installed one).</summary>
    Install,

    /// <summary>The same or a newer version is installed already: start that one instead.</summary>
    OpenInstalled,
}

/// <summary>Decides when a downloaded copy offers to install itself for the current user.</summary>
public static class InstallRules
{
    /// <summary>
    /// Lists the files of a release package, one relative path per line. Only tools/package.ps1 writes
    /// it, so development builds never have it. It also keeps the install to NexaDock's own files when
    /// the zip was unpacked into a folder with other things in it, such as Downloads.
    /// </summary>
    public const string FileListName = "NexaDock.files.txt";

    /// <param name="folder">Where this copy runs from.</param>
    /// <param name="installFolder">Where the installed copy lives.</param>
    /// <param name="isPackage">True when <paramref name="folder"/> holds a release package (see <see cref="FileListName"/>).</param>
    /// <param name="hasArguments">Started with options (--settings, --wait-for…), so not by a double click.</param>
    /// <param name="installed">Version in the install folder, or null when there is none.</param>
    /// <param name="declined">The <see cref="DeclinedKey"/> the user last said no to, if any.</param>
    public static InstallOffer Decide(
        string folder, string installFolder, bool isPackage, bool hasArguments, Version current, Version? installed, string? declined)
    {
        if (!isPackage || hasArguments || SameFolder(folder, installFolder)
            || string.Equals(declined?.Trim(), DeclinedKey(folder, current), StringComparison.OrdinalIgnoreCase))
        {
            return InstallOffer.None;
        }

        return installed is null || UpdateRules.IsNewer(current, installed) ? InstallOffer.Install : InstallOffer.OpenInstalled;
    }

    /// <summary>A "no" counts for this version in this folder; a new download asks again.</summary>
    public static string DeclinedKey(string folder, Version version) => $"{version.ToString(3)} {Clean(folder)}";

    public static bool SameFolder(string a, string b) => string.Equals(Clean(a), Clean(b), StringComparison.OrdinalIgnoreCase);

    private static string Clean(string folder) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
}
