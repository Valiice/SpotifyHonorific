using FluentAssertions;
using SpotifyHonorific.Core;
using System.Net;
using System.Net.Sockets;

namespace SpotifyHonorific.Tests;

public class AuthCodeReceiverTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private static Uri FreeLocalUri()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        return new Uri($"http://127.0.0.1:{port}/");
    }

    [Theory]
    [InlineData("http://127.0.0.1:5000/callback?code=abc123&state=s1", "abc123")]
    [InlineData("  http://127.0.0.1:5000/callback?state=s1&code=abc123  ", "abc123")]
    [InlineData("http://127.0.0.1:5000/callback?code=abc123&state=other", null)]
    [InlineData("http://127.0.0.1:5000/callback?code=abc123", null)]
    [InlineData("http://127.0.0.1:5000/callback?error=access_denied&state=s1", null)]
    [InlineData("http://127.0.0.1:5000/callback?code=&state=s1", null)]
    [InlineData("abc123", null)]
    [InlineData("", null)]
    public void ParseCode_NeedsTheCodeAndThisLoginsState(string pasted, string? expected)
    {
        AuthCodeReceiver.ParseCode(pasted, "s1").Should().Be(expected);
    }

    [Fact]
    public async Task BrowserCallback_ReturnsCodeAndShowsSuccessPage()
    {
        using var receiver = new AuthCodeReceiver(FreeLocalUri(), "callback");
        receiver.Start();
        receiver.ListenerError.Should().BeNull();

        var waiting = receiver.WaitForCodeAsync(new CancellationTokenSource(Timeout).Token);
        using var http = new HttpClient();
        var response = await http.GetAsync(new Uri(receiver.RedirectUri, $"?code=from-browser&state={receiver.State}"));

        (await waiting).Should().Be("from-browser");
        receiver.CodeSource.Should().Be("browser");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task BrowserCallbackWithoutCode_ReturnsNull()
    {
        using var receiver = new AuthCodeReceiver(FreeLocalUri(), "callback");
        receiver.Start();

        var waiting = receiver.WaitForCodeAsync(new CancellationTokenSource(Timeout).Token);
        using var http = new HttpClient();
        var response = await http.GetAsync(new Uri(receiver.RedirectUri, $"?error=access_denied&state={receiver.State}"));

        (await waiting).Should().BeNull();
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task PastedUrl_WinsWhileListenerWaits()
    {
        using var receiver = new AuthCodeReceiver(FreeLocalUri(), "callback");
        receiver.Start();

        var waiting = receiver.WaitForCodeAsync(new CancellationTokenSource(Timeout).Token);
        receiver.SubmitPastedUrl($"http://127.0.0.1:5000/callback?code=from-paste&state={receiver.State}").Should().BeTrue();

        (await waiting).Should().Be("from-paste");
        receiver.CodeSource.Should().Be("pasted");
    }

    [Fact]
    public async Task ListenerThatCannotStart_StillAcceptsPastedUrl()
    {
        var uri = FreeLocalUri();
        using var holder = new AuthCodeReceiver(uri, "callback");
        holder.Start();
        using var receiver = new AuthCodeReceiver(uri, "callback");
        receiver.Start();
        receiver.ListenerError.Should().NotBeNull();

        var waiting = receiver.WaitForCodeAsync(new CancellationTokenSource(Timeout).Token);
        receiver.SubmitPastedUrl($"http://127.0.0.1:5000/callback?code=from-paste&state={receiver.State}");

        (await waiting).Should().Be("from-paste");
    }

    [Fact]
    public async Task ListenerThatFailsWhileWaiting_StillAcceptsPastedUrl()
    {
        using var receiver = new AuthCodeReceiver(FreeLocalUri(), "callback");

        var waiting = receiver.WaitForCodeAsync(new CancellationTokenSource(Timeout).Token);
        receiver.SubmitPastedUrl($"http://127.0.0.1:5000/callback?code=from-paste&state={receiver.State}");

        (await waiting).Should().Be("from-paste");
        receiver.ListenerError.Should().NotBeNull();
    }

    [Fact]
    public async Task OtherPathsAndForeignStates_Get404AndTheLoginKeepsWaiting()
    {
        using var receiver = new AuthCodeReceiver(FreeLocalUri(), "callback");
        receiver.Start();
        var waiting = receiver.WaitForCodeAsync(new CancellationTokenSource(Timeout).Token);
        using var http = new HttpClient();

        (await http.GetAsync(new Uri(receiver.RedirectUri, "/favicon.ico"))).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await http.GetAsync(new Uri(receiver.RedirectUri, "?code=forged&state=other"))).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await http.GetAsync(new Uri(receiver.RedirectUri, "?code=forged"))).StatusCode.Should().Be(HttpStatusCode.NotFound);
        await http.GetAsync(new Uri(receiver.RedirectUri, $"?code=real&state={receiver.State}"));

        (await waiting).Should().Be("real");
    }

    [Fact]
    public void PastedUrlWithoutCode_IsRejected()
    {
        using var receiver = new AuthCodeReceiver(FreeLocalUri(), "callback");
        receiver.SubmitPastedUrl($"http://127.0.0.1:5000/callback?error=access_denied&state={receiver.State}").Should().BeFalse();
    }

    [Fact]
    public async Task Cancellation_EndsTheWait()
    {
        using var receiver = new AuthCodeReceiver(FreeLocalUri(), "callback");
        receiver.Start();
        using var cts = new CancellationTokenSource();

        var waiting = receiver.WaitForCodeAsync(cts.Token);
        await cts.CancelAsync();

        await waiting.Invoking(t => t).Should().ThrowAsync<OperationCanceledException>();
    }
}
