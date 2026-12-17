using System;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web;

namespace SpotifyHonorific.Core;

public sealed class AuthCodeReceiver : IDisposable
{
    private const string SuccessPage =
        "<html><body><h2>Spotify login received</h2><p>You can close this tab and return to the game.</p></body></html>";
    private const string FailurePage =
        "<html><body><h2>Spotify login failed</h2><p>No authorization code received. Close this tab and try again in the game.</p></body></html>";

    private readonly HttpListener _listener = new();
    private readonly string _callbackPath;
    private readonly TaskCompletionSource<string> _pastedCode = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public AuthCodeReceiver(Uri serverUri, string callbackPath)
    {
        _callbackPath = "/" + callbackPath;
        RedirectUri = new Uri(serverUri, _callbackPath);
        _listener.Prefixes.Add(serverUri.ToString());
    }

    public Uri RedirectUri { get; }

    // Spotify echoes this back, so a callback or pasted URL from another login attempt or another page is ignored.
    public string State { get; } = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));

    public Exception? ListenerError { get; private set; }

    public string? CodeSource { get; private set; }

    // Under Wine the http.sys listener may fail to start or never see the callback, so the pasted URL stays as a fallback.
    public void Start()
    {
        try
        {
            _listener.Start();
        }
        catch (Exception e)
        {
            ListenerError = e;
        }
    }

    public bool SubmitPastedUrl(string pasted)
    {
        var code = ParseCode(pasted, State);
        return code != null && _pastedCode.TrySetResult(code);
    }

    public async Task<string?> WaitForCodeAsync(CancellationToken cancellationToken)
    {
        if (ListenerError != null)
        {
            return await WaitForPastedCode(cancellationToken).ConfigureAwait(false);
        }

        using var raceCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var fromBrowser = ReceiveCallbackCode(raceCts.Token);
        var fromPaste = WaitForPastedCode(raceCts.Token);
        var winner = await Task.WhenAny(fromBrowser, fromPaste).ConfigureAwait(false);
        if (fromBrowser.IsFaulted)
        {
            ListenerError = fromBrowser.Exception.InnerException;
            return await fromPaste.ConfigureAwait(false);
        }
        await raceCts.CancelAsync().ConfigureAwait(false);
        return await winner.ConfigureAwait(false);
    }

    public static string? ParseCode(string pasted, string state)
    {
        if (!Uri.TryCreate(pasted.Trim(), UriKind.Absolute, out var uri))
        {
            return null;
        }

        var query = HttpUtility.ParseQueryString(uri.Query);
        var code = query["code"];
        return query["state"] == state && !string.IsNullOrEmpty(code) ? code : null;
    }

    private async Task<string?> WaitForPastedCode(CancellationToken cancellationToken)
    {
        var code = await _pastedCode.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        CodeSource = "pasted";
        return code;
    }

    private async Task<string?> ReceiveCallbackCode(CancellationToken cancellationToken)
    {
        var context = await _listener.GetContextAsync().WaitAsync(cancellationToken).ConfigureAwait(false);
        while (context.Request.Url?.AbsolutePath != _callbackPath || context.Request.QueryString["state"] != State)
        {
            context.Response.StatusCode = 404;
            context.Response.Close();
            context = await _listener.GetContextAsync().WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        var code = context.Request.QueryString["code"];
        var received = !string.IsNullOrEmpty(code);
        RespondToBrowser(context, received ? 200 : 400, received ? SuccessPage : FailurePage);
        CodeSource = "browser";
        return received ? code : null;
    }

    private static void RespondToBrowser(HttpListenerContext context, int statusCode, string html)
    {
        try
        {
            var buffer = Encoding.UTF8.GetBytes(html);
            context.Response.StatusCode = statusCode;
            context.Response.ContentType = "text/html; charset=utf-8";
            context.Response.ContentLength64 = buffer.Length;
            context.Response.OutputStream.Write(buffer, 0, buffer.Length);
            context.Response.Close();
        }
        catch (Exception e) when (e is HttpListenerException or ObjectDisposedException or InvalidOperationException)
        {
            // The browser may have gone away; the code was already read, so login still goes on.
        }
    }

    public void Dispose()
    {
        _listener.Close();
    }
}
