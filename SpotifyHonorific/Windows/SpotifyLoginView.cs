using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Utility;
using SpotifyHonorific.Authentication;
using SpotifyHonorific.Core;
using SpotifyHonorific.Utils;
using System;
using System.Threading.Tasks;

namespace SpotifyHonorific.Windows;

internal sealed class SpotifyLoginView
{
    private const int SPOTIFY_CLIENT_ID_MAX_LENGTH = 100;
    private const int PASTED_URL_MAX_LENGTH = 2048;
    private const string SpotifyDashboardUrl = "https://developer.spotify.com/dashboard";
    private const string SetupInstructions =
        "Instructions:\n" +
        "1. Open the Spotify Developer Dashboard (button above).\n" +
        "2. Create a new App and tick Web API.\n" +
        "3. Copy the redirect URI (button above) into the app's Redirect URIs, click Add, then Save.\n" +
        "4. Paste the app's Client ID here.\n" +
        "5. Click 'Authenticate with Spotify' to log in.";
    private const string LoginFallbackHint =
        "Browser did not open? Copy the login link into your browser.\n" +
        "Page after login did not load? Paste its full address below.";
    private const string AuthFailedMessage =
        "Login did not finish. Check that the Client ID is right and that the redirect URI is saved in your Spotify app, then try again.";

    private readonly Config _config;
    private readonly SpotifyAuthenticator _spotifyAuthenticator;
    private readonly SpotifyPollingService _spotifyPollingService;
    private readonly PendingSave _pendingSave;

    private string _clientIdBuffer;
    private string _lastAuthTimeString = string.Empty;
    private DateTime _cachedAuthTime;
    private bool _authInProgress;

    public bool InProgress => _authInProgress;
    private bool _authFailed;
    private bool _authCancelled;
    private string _pastedCallbackUrl = string.Empty;
    private bool _pasteRejected;

    public SpotifyLoginView(Config config, SpotifyAuthenticator spotifyAuthenticator, SpotifyPollingService spotifyPollingService, PendingSave pendingSave)
    {
        _config = config;
        _spotifyAuthenticator = spotifyAuthenticator;
        _spotifyPollingService = spotifyPollingService;
        _pendingSave = pendingSave;
        _clientIdBuffer = config.SpotifyClientId;
    }

    public void Draw()
    {
        ImGui.TextColored(Theme.Muted, "SPOTIFY SETUP");

        if (ImGui.Button("Open Spotify Dashboard"))
        {
            Util.OpenLink(SpotifyDashboardUrl);
        }
        ImGui.SameLine();
        if (ImGui.Button("Copy redirect URI"))
        {
            ImGui.SetClipboardText(SpotifyAuthenticator.RedirectUri);
        }
        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip($"{SpotifyAuthenticator.RedirectUri}\nAdd this exactly to your Spotify app's Redirect URIs.");
        }

        if (ImGui.InputText("Spotify Client ID", ref _clientIdBuffer, SPOTIFY_CLIENT_ID_MAX_LENGTH))
        {
            _config.SpotifyClientId = _clientIdBuffer.Trim();
            _pendingSave.Mark();
        }
        if (ImGui.IsItemDeactivatedAfterEdit())
        {
            _pendingSave.Flush();
        }

        DrawAuthenticateButton();

        ImGui.SameLine();
        DrawAuthenticationState();

        if (_authInProgress)
        {
            DrawLoginFallback();
        }

        if (_authFailed)
        {
            ImGuiHelper.TextWarning(AuthFailedMessage);
        }
    }

    private void DrawLoginFallback()
    {
        ImGui.TextColored(Theme.Muted, LoginFallbackHint);

        var loginUrl = _spotifyAuthenticator.LoginUrl;
        using (ImRaii.Disabled(loginUrl == null))
        {
            if (ImGui.Button("Copy login link") && loginUrl != null)
            {
                ImGui.SetClipboardText(loginUrl);
            }
        }
        ImGui.SameLine();
        if (ImGui.Button("Cancel login"))
        {
            _authCancelled = true;
            _spotifyAuthenticator.Cancel();
        }

        ImGui.InputTextWithHint("##pastedCallback", "http://127.0.0.1:5000/callback?code=...", ref _pastedCallbackUrl, PASTED_URL_MAX_LENGTH);
        ImGui.SameLine();
        if (ImGui.Button("Submit"))
        {
            _pasteRejected = !_spotifyAuthenticator.SubmitPastedUrl(_pastedCallbackUrl);
        }
        if (_pasteRejected)
        {
            ImGuiHelper.TextWarning("That address has no login code. Copy the full address from the browser's address bar.");
        }
    }

    private void DrawAuthenticateButton()
    {
        var hasClientId = !_config.SpotifyClientId.IsNullOrWhitespace();
        using (ImRaii.Disabled(_authInProgress || !hasClientId))
        {
            if (ImGui.Button(_authInProgress ? "Waiting for browser login...###authenticate" : "Authenticate with Spotify###authenticate"))
            {
                _ = StartSpotifyAuth();
            }
        }
        if (!hasClientId && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            ImGui.SetTooltip("Paste your Client ID first.");
        }
    }

    private void DrawAuthenticationState()
    {
        if (!_config.HasSpotifyLogin)
        {
            Theme.Pill("not authenticated", Theme.Red, SetupInstructions);
            return;
        }

        if (_cachedAuthTime != _config.LastSpotifyAuthTime)
        {
            _lastAuthTimeString = $"Last refresh: {_config.LastSpotifyAuthTime}";
            _cachedAuthTime = _config.LastSpotifyAuthTime;
        }
        Theme.Pill("authenticated", Theme.Green, SetupInstructions);
        ImGui.SameLine();
        ImGui.TextColored(Theme.Muted, _lastAuthTimeString);
    }

    private async Task StartSpotifyAuth()
    {
        _authInProgress = true;
        _authFailed = false;
        _authCancelled = false;
        _pasteRejected = false;
        _pastedCallbackUrl = string.Empty;
        try
        {
            var success = await _spotifyAuthenticator.AuthenticateAsync().ConfigureAwait(false);
            _authFailed = !success && !_authCancelled;
            if (success)
            {
                _spotifyPollingService.ResetClient();
            }
        }
        finally
        {
            _authInProgress = false;
        }
    }
}
