using Dalamud.Plugin.Services;
using Dalamud.Utility;
using SpotifyAPI.Web;
using SpotifyHonorific.Core;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace SpotifyHonorific.Authentication;

public class SpotifyAuthenticator : IDisposable
{
    private const int AUTH_TIMEOUT_MINUTES = 5;
    private static readonly Uri ServerUri = new("http://127.0.0.1:5000");
    private const string CallbackPath = "callback";
    public const string RedirectUri = "http://127.0.0.1:5000/" + CallbackPath;

    private readonly Config _config;
    private readonly IPluginLog _pluginLog;
    private AuthCodeReceiver? _receiver;
    private CancellationTokenSource? _cancel;

    public SpotifyAuthenticator(Config config, IPluginLog pluginLog)
    {
        _config = config;
        _pluginLog = pluginLog;
    }

    public string? LoginUrl { get; private set; }

    public bool SubmitPastedUrl(string pasted)
    {
        var accepted = _receiver?.SubmitPastedUrl(pasted) ?? false;
        Diagnostics.Event($"auth pasted url accepted={accepted}");
        return accepted;
    }

    public void Cancel()
    {
        try
        {
            _cancel?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Login finished on another thread at the same moment.
        }
    }

    public async Task<bool> AuthenticateAsync()
    {
        if (string.IsNullOrWhiteSpace(_config.SpotifyClientId))
        {
            _pluginLog.Error("Spotify authentication failed: Client ID is required.");
            return false;
        }

        Cleanup();
        _cancel = new CancellationTokenSource(TimeSpan.FromMinutes(AUTH_TIMEOUT_MINUTES));
        _receiver = new AuthCodeReceiver(ServerUri, CallbackPath);
        try
        {
            _receiver.Start();
            if (_receiver.ListenerError != null)
            {
                _pluginLog.Warning(_receiver.ListenerError, "Could not start the login listener; waiting for a pasted URL instead.");
            }
            Diagnostics.Event($"auth start listener={(_receiver.ListenerError == null ? "ok" : _receiver.ListenerError.Message)}");

            var (verifier, challenge) = PKCEUtil.GenerateCodes();
            var loginRequest = new LoginRequest(_receiver.RedirectUri, _config.SpotifyClientId, LoginRequest.ResponseType.Code)
            {
                CodeChallenge = challenge,
                CodeChallengeMethod = "S256",
                State = _receiver.State,
                Scope = [Scopes.UserReadCurrentlyPlaying, Scopes.UserReadPlaybackState, Scopes.UserModifyPlaybackState]
            };
            LoginUrl = loginRequest.ToUri().ToString();
            Util.OpenLink(LoginUrl);

            var code = await _receiver.WaitForCodeAsync(_cancel.Token).ConfigureAwait(false);
            Diagnostics.Event($"auth code from={_receiver.CodeSource} received={code != null}");
            if (code == null)
            {
                _pluginLog.Error("Spotify auth failed: No code received.");
                return false;
            }

            var tokenResponse = await new OAuthClient().RequestToken(
                new PKCETokenRequest(_config.SpotifyClientId, code, _receiver.RedirectUri, verifier), _cancel.Token
            ).ConfigureAwait(false);

            _config.WithLock(() =>
            {
                _config.SpotifyRefreshToken = tokenResponse.RefreshToken;
                _config.LastSpotifyAuthTime = DateTime.Now;
                _config.Save();
            });

            _pluginLog.Information("Successfully authenticated with Spotify!");
            return true;
        }
        catch (OperationCanceledException)
        {
            _pluginLog.Warning("Spotify authentication timed out or was cancelled.");
            Diagnostics.Event("auth cancelled or timed out");
            return false;
        }
        catch (Exception e)
        {
            Diagnostics.Error(e, "Spotify authentication failed");
            return false;
        }
        finally
        {
            Cleanup();
        }
    }

    private void Cleanup()
    {
        LoginUrl = null;
        Cancel();
        _receiver?.Dispose();
        _receiver = null;
        _cancel?.Dispose();
        _cancel = null;
    }

    public void Dispose() => Cleanup();
}
