using NexaDock.Core;
using NexaDock.Core.Updates;

namespace NexaDock.Infrastructure.Updates;

/// <summary>Reads the file list of a release package and copies exactly those files.</summary>
public static class InstallPackage
{
    private const string ExeName = ProductInfo.Name + ".exe";

    /// <summary>The package's files (relative paths), or null when <paramref name="folder"/> is not a usable package.</summary>
    public static IReadOnlyList<string>? ReadFileList(string folder)
    {
        try
        {
            var files = File.ReadAllLines(Path.Combine(folder, InstallRules.FileListName))
                .Select(l => l.Trim())
                .Where(l => l.Length > 0)
                .ToList();
            return files.Contains(ExeName, StringComparer.OrdinalIgnoreCase) && files.All(IsInside) ? files : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Copies the listed files over <paramref name="target"/>. Other files in either folder are left
    /// alone and nothing is deleted. Throws before the first change when the package is incomplete.
    /// </summary>
    public static void Copy(string source, string target, IReadOnlyList<string> files)
    {
        if (files.FirstOrDefault(f => !File.Exists(Path.Combine(source, f))) is { } missing)
        {
            throw new FileNotFoundException($"{missing} is missing.");
        }

        // The exe goes last: its version tells what is installed, so a copy that was cut short is
        // offered again instead of passing for a complete install.
        foreach (var file in files.OrderBy(f => string.Equals(f, ExeName, StringComparison.OrdinalIgnoreCase)))
        {
            var destination = Path.Combine(target, file);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(Path.Combine(source, file), destination, overwrite: true);
        }
    }

    private static bool IsInside(string file) =>
        !Path.IsPathRooted(file) && !file.Split('\\', '/').Contains("..");
}
