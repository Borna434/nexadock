using System.Text;
using Microsoft.Extensions.Logging;

namespace NexaDock.Infrastructure.Usage;

/// <summary>
/// Follows folders of growing <c>*.jsonl</c> logs: every call reads only the bytes appended since the
/// previous one and hands over complete lines. Not thread-safe; the owner locks.
/// </summary>
internal sealed class LogFollower(IReadOnlyList<string> roots, ILogger logger)
{
    private const int ChunkBytes = 1 << 20;

    private readonly Dictionary<string, long> _offsets = new(StringComparer.OrdinalIgnoreCase);

    public bool Found => roots.Any(Directory.Exists);

    /// <param name="cutoff">Files last written before this are skipped without reading.</param>
    /// <param name="markers">Only lines containing one of these are decoded.</param>
    /// <param name="line">Called with the file and the line.</param>
    public void Read(DateTimeOffset cutoff, IReadOnlyList<byte[]> markers, Action<string, string> line)
    {
        foreach (var root in roots.Where(Directory.Exists))
        {
            List<string> files;
            try
            {
                files = Directory.EnumerateFiles(root, "*.jsonl", SearchOption.AllDirectories).ToList();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                logger.LogDebug(ex, "Cannot list {Root}.", root);
                continue;
            }

            foreach (var file in files)
            {
                ReadNew(file, cutoff, markers, line);
            }
        }
    }

    private void ReadNew(string file, DateTimeOffset cutoff, IReadOnlyList<byte[]> markers, Action<string, string> line)
    {
        try
        {
            var info = new FileInfo(file);
            if (info.LastWriteTimeUtc < cutoff.UtcDateTime)
            {
                _offsets[file] = info.Length; // old session: skip without parsing
                return;
            }

            var offset = _offsets.GetValueOrDefault(file);
            if (info.Length < offset)
            {
                offset = 0; // file was rewritten
            }

            if (info.Length == offset)
            {
                return;
            }

            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan);
            stream.Seek(offset, SeekOrigin.Begin);

            // Read in 1 MB pieces: a big session log must not become one huge array that the
            // runtime keeps around afterwards. Only complete lines count; a trailing line without
            // a newline may still be being written and is read next time.
            var buffer = System.Buffers.ArrayPool<byte>.Shared.Rent(ChunkBytes);
            var filled = 0;
            var consumed = offset;
            try
            {
                while (true)
                {
                    if (filled == buffer.Length)
                    {
                        var bigger = System.Buffers.ArrayPool<byte>.Shared.Rent(buffer.Length * 2); // one very long line
                        Buffer.BlockCopy(buffer, 0, bigger, 0, filled);
                        System.Buffers.ArrayPool<byte>.Shared.Return(buffer);
                        buffer = bigger;
                    }

                    var n = stream.Read(buffer, filled, buffer.Length - filled);
                    if (n == 0)
                    {
                        break;
                    }

                    filled += n;
                    var start = 0;
                    while (true)
                    {
                        var newline = Array.IndexOf(buffer, (byte)'\n', start, filled - start);
                        if (newline < 0)
                        {
                            break;
                        }

                        var length = newline - start;
                        if (length > 0 && HasAny(buffer.AsSpan(start, length), markers))
                        {
                            line(file, Encoding.UTF8.GetString(buffer, start, length).TrimEnd((char)13));
                        }

                        start = newline + 1;
                    }

                    consumed += start;
                    Buffer.BlockCopy(buffer, start, buffer, 0, filled - start);
                    filled -= start;
                }
            }
            finally
            {
                System.Buffers.ArrayPool<byte>.Shared.Return(buffer);
            }

            _offsets[file] = consumed;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogDebug(ex, "Cannot read {File}.", file);
        }
    }

    private static bool HasAny(ReadOnlySpan<byte> line, IReadOnlyList<byte[]> markers)
    {
        foreach (var marker in markers)
        {
            if (line.IndexOf(marker) >= 0)
            {
                return true;
            }
        }

        return false;
    }
}
