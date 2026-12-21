using System.Net;
using System.Net.Sockets;
using System.Text;
using NexaDock.Infrastructure.Calendar;

namespace NexaDock.Tests;

/// <summary>The local page the browser returns to after a Google or Outlook sign-in.</summary>
public sealed class SignInRedirectTests : IDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _giveUp = new(TimeSpan.FromSeconds(15));

    public SignInRedirectTests() => _listener.Start();

    [Fact]
    public async Task A_connection_that_stays_silent_does_not_block_the_sign_in()
    {
        var result = GoogleCalendarClient.ReceiveRedirectAsync([_listener], "Google", _giveUp.Token);
        using var silent = await ConnectAsync(); // browsers open spare connections and leave them idle
        using var real = await ConnectAsync();
        await real.GetStream().WriteAsync(Encoding.ASCII.GetBytes("GET /?code=a%2Fb&state=s HTTP/1.1\r\n\r\n"), _giveUp.Token);

        var query = await result;

        Assert.Equal("a/b", query["code"]);
        Assert.Equal("s", query["state"]);
    }

    [Fact]
    public async Task A_dropped_connection_does_not_end_the_sign_in()
    {
        var result = GoogleCalendarClient.ReceiveRedirectAsync([_listener], "Google", _giveUp.Token);
        using (var dropped = await ConnectAsync())
        {
            dropped.LingerState = new LingerOption(true, 0); // closing now resets the connection
        }

        using var real = await ConnectAsync();
        await real.GetStream().WriteAsync(Encoding.ASCII.GetBytes("GET /?error=access_denied&state=s HTTP/1.1\r\n\r\n"), _giveUp.Token);

        Assert.Equal("access_denied", (await result)["error"]);
    }

    private async Task<TcpClient> ConnectAsync()
    {
        var client = new TcpClient();
        await client.ConnectAsync((IPEndPoint)_listener.LocalEndpoint, _giveUp.Token);
        return client;
    }

    public void Dispose()
    {
        _listener.Stop();
        _giveUp.Dispose();
    }
}
