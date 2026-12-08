using System.Globalization;
using NexaDock.Core;
using NexaDock.Core.Diagnostics;

namespace NexaDock.Infrastructure.Diagnostics;

/// <summary>
/// Crash files in <c>logs\crashes</c> (the newest ten are kept) and a marker that tells whether
/// the previous run ended without a clean exit.
/// </summary>
public static class CrashStore
{
    private const int Keep = 10;

    public static string Directory
    {
        get
        {
            var dir = Path.Combine(AppPaths.LogDirectory, "crashes");
            System.IO.Directory.CreateDirectory(dir);
            return dir;
        }
    }

    private static string MarkerPath => Path.Combine(AppPaths.LogDirectory, "running.marker");

    /// <summary>Writes a crash file; never throws.</summary>
    public static string? Write(Exception exception, string kind)
    {
        try
        {
            var now = DateTimeOffset.Now;
            var path = Path.Combine(Directory, $"crash-{now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture)}.txt");
            File.WriteAllText(path, DiagnosticReport.FormatCrash(exception, kind, now, ProductInfo.Version, Environment.OSVersion.VersionString));
            foreach (var old in Files().Skip(Keep))
            {
                old.Delete();
            }

            return path;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Crash files, newest first.</summary>
    public static IEnumerable<FileInfo> Files() =>
        new DirectoryInfo(Directory).GetFiles("crash-*.txt").OrderByDescending(f => f.Name);

    public static FileInfo? Latest() => Files().FirstOrDefault();

    /// <summary>Marks this run as started; returns true when the previous one did not exit cleanly.</summary>
    public static bool MarkRunning()
    {
        try
        {
            var unclean = File.Exists(MarkerPath);
            File.WriteAllText(MarkerPath, DateTimeOffset.Now.ToString("O", CultureInfo.InvariantCulture));
            return unclean;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public static void MarkClean()
    {
        try
        {
            File.Delete(MarkerPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>The log's lines (previous file first), read while the logger keeps writing.</summary>
    public static IReadOnlyList<string> ReadLog()
    {
        var lines = new List<string>();
        foreach (var path in new[] { AppPaths.LogPath + ".1", AppPaths.LogPath })
        {
            try
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream);
                while (reader.ReadLine() is { } line)
                {
                    lines.Add(line);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }

        return lines;
    }
}
