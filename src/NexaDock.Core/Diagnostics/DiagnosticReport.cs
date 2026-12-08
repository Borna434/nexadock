using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace NexaDock.Core.Diagnostics;

/// <summary>
/// Text for a crash file and for the "Copy diagnostic report" button. Links in log lines are cut
/// down to their host, so private calendar links or sign-in codes never end up in a report.
/// </summary>
public static partial class DiagnosticReport
{
    public static string FormatCrash(Exception exception, string kind, DateTimeOffset now, string version, string os) =>
        new StringBuilder()
            .Append(ProductInfo.Name).Append(' ').AppendLine(version)
            .Append("Time: ").AppendLine(now.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture))
            .Append("Windows: ").AppendLine(os)
            .Append("Kind: ").AppendLine(kind)
            .AppendLine()
            .Append(exception)
            .AppendLine()
            .ToString();

    /// <param name="facts">Name and value pairs about this PC and NexaDock (version, displays, glass).</param>
    /// <param name="lastCrash">The newest crash file, or null.</param>
    /// <param name="logLines">The log, oldest line first; only the end is kept.</param>
    public static string Build(IEnumerable<(string Name, string Value)> facts, string? lastCrash, IReadOnlyList<string> logLines, int tail = 150)
    {
        var sb = new StringBuilder();
        sb.AppendLine("=== NexaDock diagnostic report ===");
        foreach (var (name, value) in facts)
        {
            sb.Append(name).Append(": ").AppendLine(value);
        }

        sb.AppendLine().AppendLine("=== Last crash ===");
        sb.AppendLine(string.IsNullOrWhiteSpace(lastCrash) ? "(none)" : Scrub(lastCrash.TrimEnd()));

        sb.AppendLine().AppendLine($"=== Log (last {Math.Min(tail, logLines.Count)} lines) ===");
        foreach (var line in logLines.Skip(Math.Max(0, logLines.Count - tail)))
        {
            sb.AppendLine(Scrub(line));
        }

        return sb.ToString();
    }

    /// <summary>Replaces every link with its scheme and host: <c>https://calendar.google.com/…</c>.</summary>
    public static string Scrub(string text) =>
        LinkPattern().Replace(text, m => $"{m.Groups["scheme"].Value}://{m.Groups["host"].Value}/…");

    [GeneratedRegex(@"(?<scheme>https?|webcal)://(?<host>[^/\s?#""']+)[^\s""']*", RegexOptions.IgnoreCase)]
    private static partial Regex LinkPattern();
}
