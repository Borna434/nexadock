using NexaDock.Core.Abstractions;

namespace NexaDock.Core.Diagnostics;

/// <summary>
/// Compares each resource sample with the first one (taken once NexaDock has settled) and names
/// what has grown far beyond it. Each kind of warning is given once per run.
/// </summary>
public sealed class ResourceTrend
{
    private ResourceUsage? _baseline;
    private readonly HashSet<string> _warned = [];

    public IReadOnlyList<string> Add(ResourceUsage usage)
    {
        if (_baseline is null)
        {
            _baseline = usage;
            return [];
        }

        var b = _baseline;
        var found = new List<string>();
        Check(found, "gdi", usage.GdiObjects > 4000 || usage.GdiObjects - b.GdiObjects > 1500,
            $"GDI objects {b.GdiObjects} → {usage.GdiObjects}");
        Check(found, "user", usage.UserObjects > 4000 || usage.UserObjects - b.UserObjects > 1500,
            $"USER objects {b.UserObjects} → {usage.UserObjects}");
        Check(found, "handles", usage.Handles - b.Handles > 3000,
            $"handles {b.Handles} → {usage.Handles}");
        Check(found, "memory", usage.PrivateBytes > 700L << 20 && usage.PrivateBytes > b.PrivateBytes * 3,
            $"private memory {b.PrivateBytes >> 20} MB → {usage.PrivateBytes >> 20} MB");
        return found;
    }

    private void Check(List<string> found, string kind, bool condition, string text)
    {
        if (condition && _warned.Add(kind))
        {
            found.Add(text);
        }
    }
}
