using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using NexaDock.Core.Network;

namespace NexaDock.Infrastructure.Network;

/// <summary>
/// Speed test against Cloudflare's public test server (speed.cloudflare.com). Several connections
/// download and then upload meaningless bytes; nothing about the user or the PC is sent.
/// </summary>
public sealed class CloudflareSpeedTest(HttpMessageHandler? handler = null) : ISpeedTest
{
    // The server limits how many large requests one address may make per hour, so a test makes few
    // and big ones. It refuses 100 MB in one request.
    private const int Connections = 4;
    private const int DownloadChunk = 50_000_000;
    private const int UploadChunk = 25_000_000;
    private static readonly Uri Server = new("https://speed.cloudflare.com/");
    private static readonly TimeSpan WarmUp = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan Measure = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan StallAfter = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan EnoughMeasured = TimeSpan.FromSeconds(1.5);

    public async Task<SpeedTestResult> RunAsync(IProgress<SpeedTestProgress> progress, CancellationToken cancellationToken)
    {
        using var own = handler is null
            ? new SocketsHttpHandler { MaxConnectionsPerServer = Connections, AutomaticDecompression = DecompressionMethods.None }
            : null;
        using var http = new HttpClient(handler ?? own!, disposeHandler: false)
        {
            BaseAddress = Server,
            Timeout = Timeout.InfiniteTimeSpan,

            // HTTP/2 would squeeze everything into one connection.
            DefaultRequestVersion = HttpVersion.Version11,
            DefaultVersionPolicy = HttpVersionPolicy.RequestVersionExact,
        };

        var (down, downBytes) = await PhaseAsync(DownloadAsync, false).ConfigureAwait(false);
        var (up, upBytes) = await PhaseAsync(UploadAsync, true).ConfigureAwait(false);
        return new SpeedTestResult(down, up, downBytes + upBytes, DateTime.UtcNow);

        async Task<(double Speed, long Bytes)> PhaseAsync(Func<HttpClient, Action<int>, CancellationToken, Task> transfer, bool uploading)
        {
            long bytes = 0;
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var workers = Enumerable.Range(0, Connections)
                .Select(_ => Task.Run(() => transfer(http, n => Interlocked.Add(ref bytes, n), stop.Token), CancellationToken.None))
                .ToList();
            var firstEnd = Task.WhenAny(workers);
            var meter = new SpeedMeter(WarmUp, StallAfter);
            var clock = Stopwatch.StartNew();
            Exception? failure = null;
            try
            {
                while (meter.Measured < Measure)
                {
                    await Task.WhenAny(firstEnd, Task.Delay(200, cancellationToken)).ConfigureAwait(false);
                    cancellationToken.ThrowIfCancellationRequested();
                    if (firstEnd.IsCompleted)
                    {
                        // Refused or cut off. With fewer connections the rest would come out too slow.
                        failure = (await firstEnd.ConfigureAwait(false)).Exception?.InnerException ?? new IOException("The transfer ended early.");
                        break;
                    }

                    meter.Add(clock.Elapsed, Interlocked.Read(ref bytes));
                    if (meter.IsStalled)
                    {
                        throw new SpeedTestException("The connection to the test server stopped responding.");
                    }

                    var share = Math.Min(1, clock.Elapsed / (WarmUp + Measure));
                    progress.Report(new SpeedTestProgress(uploading, meter.BytesPerSecond, (uploading ? 50 : 0) + share * 50));
                }
            }
            finally
            {
                await stop.CancelAsync().ConfigureAwait(false);
                await Task.WhenAll(workers).ContinueWith(t => _ = t.Exception, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default).ConfigureAwait(false);
            }

            return failure is null || meter.Measured >= EnoughMeasured
                ? (meter.BytesPerSecond, Interlocked.Read(ref bytes))
                : throw failure as SpeedTestException ?? new SpeedTestException("The speed test could not finish.", failure);
        }
    }

    private static void Check(HttpResponseMessage response)
    {
        if (response.StatusCode == HttpStatusCode.TooManyRequests)
        {
            var header = response.Headers.RetryAfter;
            var wait = header?.Delta ?? header?.Date - DateTimeOffset.UtcNow ?? TimeSpan.FromMinutes(10);
            throw new SpeedTestException("The test server allows no more tests for now.") { RetryAfter = wait > TimeSpan.Zero ? wait : TimeSpan.FromMinutes(1) };
        }

        response.EnsureSuccessStatusCode();
    }

    private static async Task DownloadAsync(HttpClient http, Action<int> count, CancellationToken cancellationToken)
    {
        var buffer = new byte[128 * 1024];
        while (true)
        {
            using var response = await http.GetAsync($"__down?bytes={DownloadChunk}", HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            Check(response);
            await using var body = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            int read;
            while ((read = await body.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
            {
                count(read);
            }
        }
    }

    private static async Task UploadAsync(HttpClient http, Action<int> count, CancellationToken cancellationToken)
    {
        while (true)
        {
            using var content = new CountedContent(count);
            using var response = await http.PostAsync("__up", content, cancellationToken).ConfigureAwait(false);
            Check(response);
        }
    }

    /// <summary>Random bytes, so nothing on the way can compress them, counted as they leave.</summary>
    private sealed class CountedContent : HttpContent
    {
        private static readonly byte[] Block = CreateBlock();
        private readonly Action<int> _count;

        public CountedContent(Action<int> count)
        {
            _count = count;
            Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        }

        private static byte[] CreateBlock()
        {
            var block = new byte[64 * 1024];
            Random.Shared.NextBytes(block);
            return block;
        }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) => SerializeToStreamAsync(stream, context, CancellationToken.None);

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken cancellationToken)
        {
            for (var left = UploadChunk; left > 0;)
            {
                var size = Math.Min(left, Block.Length);
                await stream.WriteAsync(Block.AsMemory(0, size), cancellationToken).ConfigureAwait(false);
                _count(size);
                left -= size;
            }
        }

        protected override bool TryComputeLength(out long length)
        {
            length = UploadChunk;
            return true;
        }
    }
}
