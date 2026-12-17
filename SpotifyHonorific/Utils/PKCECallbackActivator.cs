using System;
using System.Net;
using System.Threading;
using System.Threading.Tasks;

namespace SpotifyHonorific.Utils;

// Source: https://github.com/JohnnyCrazy/SpotifyAPI-NET/blob/master/SpotifyAPI.Web.Auth/Example/PKCECallbackActivator.cs
public sealed class PKCECallbackActivator : IDisposable
{
    private readonly HttpListener _httpListener;

    public Uri RedirectUri { get; }
    private string CallbackPath { get; }

    public PKCECallbackActivator(Uri serverUri, string callbackPath)
    {
        if (!callbackPath.StartsWith('/'))
        {
            callbackPath = $"/{callbackPath}";
        }

        RedirectUri = new Uri(serverUri, callbackPath);
        CallbackPath = callbackPath;

        _httpListener = new HttpListener();
        _httpListener.Prefixes.Add(serverUri.ToString());
    }

    public void Start()
    {
        if (!_httpListener.IsListening)
        {
            _httpListener.Start();
        }
    }

    public async Task<HttpListenerContext> ReceiveContext(CancellationToken cancelToken)
    {
        while (true)
        {
            var contextTask = _httpListener.GetContextAsync();
            var cancelTask = Task.Delay(Timeout.Infinite, cancelToken);

            var resultTask = await Task.WhenAny(contextTask, cancelTask).ConfigureAwait(false);
            if (resultTask == cancelTask)
            {
                throw new TaskCanceledException();
            }

            var context = await contextTask.ConfigureAwait(false);
            if (context.Request.Url?.AbsolutePath == CallbackPath)
            {
                return context;
            }

            context.Response.StatusCode = 404;
            context.Response.Close();
        }
    }

    public void Dispose() => _httpListener.Close();
}
