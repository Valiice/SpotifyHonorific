using Dalamud.Plugin.Services;
using Dalamud.Utility;
using SpotifyAPI.Web;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace SpotifyHonorific.Core;

// Seams for the two things this service does over the network. The defaults
// are the real Spotify calls; substituting them is the only way to exercise
// token refresh and 401 recovery without HTTP.
internal delegate Task<PKCETokenResponse> TokenRefresher(string clientId, string refreshToken, CancellationToken cancellationToken);

internal delegate ISpotifyClient SpotifyClientFactory(string accessToken);

public class SpotifyPollingService : IDisposable
{
    private const int API_TIMEOUT_MS = 5000;
    internal const int TOKEN_REFRESH_TIMEOUT_MS = 30000;
    private const int DEFAULT_TOKEN_LIFETIME_SECONDS = 3600;
    private const int TOKEN_EXPIRY_MARGIN_SECONDS = 300;
    internal const int REFRESH_FAILURE_BACKOFF_SECONDS = 30;
    private const int MAX_RESPONSE_TIME_SAMPLES = 100;
    // Forced refreshes needed before we stop assuming it is a one-off and tell
    // the user something else is using their Spotify app.
    internal const int TOKEN_CONFLICT_THRESHOLD = 3;
    internal const double ERROR_ANNOUNCE_COOLDOWN_MINUTES = 5;

    private static readonly SpotifyClientConfig ClientConfig = SpotifyClientConfig.CreateDefault();
    private static readonly OAuthClient TokenClient = new(ClientConfig);

    private readonly Config _config;
    private readonly IPluginLog _pluginLog;
    private readonly ChatNotifier _chat;
    private readonly TokenRefresher _refreshToken;
    private readonly SpotifyClientFactory _createClient;

    private ISpotifyClient? _spotify;
    private DateTime _accessTokenExpiresAt;
    private DateTime _nextRefreshAllowedAt;
    private bool _rateLimitAnnounced;
    private bool _tokenConflictAnnounced;
    private string? _lastAnnouncedError;
    private DateTime _lastAnnouncedErrorAt;
    // Serializes the check-then-refresh below. The service is shared between
    // the poll loop and on-demand queue actions; two concurrent refreshes
    // would race with the same single-use PKCE refresh token, and the loser's
    // 400 would wipe the token the winner just saved.
    private readonly SemaphoreSlim _refreshLock = new(1, 1);
    private readonly CancellationTokenSource _shutdown = new();
    private readonly object _statsLock = new();

    private const int MAX_EVENTS = 100;

    private int _apiCallCount;
    private int _apiErrorCount;
    private string _traceNotPlaying = string.Empty;
    private readonly Queue<long> _apiResponseTimes = new(MAX_RESPONSE_TIME_SAMPLES);
    private readonly Queue<PollEvent> _events = new(MAX_EVENTS);

    public int ApiCallCount => _apiCallCount;
    public int ApiErrorCount => _apiErrorCount;
    public double AverageResponseTime
    {
        get
        {
            lock (_statsLock)
            {
                return _apiResponseTimes.Count > 0 ? _apiResponseTimes.Average() : 0;
            }
        }
    }

    public int RateLimit429Count { get; private set; }
    public TimeSpan? LastRetryAfter { get; private set; }
    public int TokenRefreshCount { get; private set; }
    public int AuthRetryCount { get; private set; }
    public int AuthRecoveredCount { get; private set; }

    public string? LastError { get; private set; }

    internal RateLimitGate RateLimitGate { get; } = new();

    public SpotifyPollingService(Config config, IPluginLog pluginLog, ChatNotifier chat)
        : this(config, pluginLog, chat, null, null)
    {
    }

    internal SpotifyPollingService(Config config, IPluginLog pluginLog, ChatNotifier chat,
        TokenRefresher? tokenRefresher, SpotifyClientFactory? clientFactory)
    {
        _config = config;
        _pluginLog = pluginLog;
        _chat = chat;
        _refreshToken = tokenRefresher ?? RequestTokenFromSpotify;
        _createClient = clientFactory ?? (accessToken => new SpotifyClient(ClientConfig.WithToken(accessToken)));
    }

    private static Task<PKCETokenResponse> RequestTokenFromSpotify(string clientId, string refreshToken, CancellationToken cancellationToken)
        => TokenClient.RequestToken(new PKCETokenRefreshRequest(clientId, refreshToken), cancellationToken);

    private static string DescribeNotPlaying(CurrentlyPlaying? currentlyPlaying) => currentlyPlaying == null
        ? "no content (no active device)"
        : $"isPlaying={currentlyPlaying.IsPlaying} type={currentlyPlaying.CurrentlyPlayingType} " +
          $"item={currentlyPlaying.Item?.GetType().Name ?? "none"} progressMs={currentlyPlaying.ProgressMs}";

    public async Task<SpotifyPollResult?> GetCurrentlyPlayingTrackAsync()
    {
        if (RateLimitGate.IsActive(DateTime.Now))
        {
            return null;
        }

        var stopwatch = System.Diagnostics.Stopwatch.StartNew();

        try
        {
            using var clientCts = CancellationTokenSource.CreateLinkedTokenSource(_shutdown.Token);
            clientCts.CancelAfter(TOKEN_REFRESH_TIMEOUT_MS);
            var spotify = await GetSpotifyClientAsync(clientCts.Token).ConfigureAwait(false);

            if (spotify == null)
            {
                HandleError(null, _config.SpotifyRefreshToken.IsNullOrWhitespace()
                    ? "Not connected to Spotify. Authenticate in /spotifyhonorific config."
                    : "Could not refresh the Spotify login. Retrying shortly.");
                return null;
            }

            var currentlyPlaying = await RunWithAuthRetryAsync(spotify, PollCurrentlyPlayingAsync).ConfigureAwait(false);

            stopwatch.Stop();
            _apiCallCount++;
            RecordResponseTime(stopwatch.ElapsedMilliseconds);
            RecordPollSuccess();
            RecordEvent("pollOk", $"{stopwatch.ElapsedMilliseconds}ms");

            if (currentlyPlaying?.IsPlaying == true && currentlyPlaying.Item is FullTrack track)
            {
                _traceNotPlaying = string.Empty;
                return new SpotifyPollResult(track, currentlyPlaying.ProgressMs);
            }

            if (Diagnostics.Enabled) Diagnostics.Changed(ref _traceNotPlaying, $"spotify notPlaying: {DescribeNotPlaying(currentlyPlaying)}");
            return new SpotifyPollResult(null, null);
        }
        catch (OperationCanceledException) when (_shutdown.IsCancellationRequested)
        {
            return null;
        }
        catch (OperationCanceledException)
        {
            _apiErrorCount++;
            RecordEvent("timeout");
            // A timeout says nothing about the token, so the client is kept:
            // discarding it would force a needless refresh on the next poll.
            HandleError(null, "Spotify API request timed out. Retrying next poll.");
            return null;
        }
        catch (HttpRequestException e)
        {
            _apiErrorCount++;
            RecordEvent("networkError", e.HttpRequestError.ToString());
            HandleError(e, "Could not reach Spotify. Retrying next poll.");
            return null;
        }
        catch (APITooManyRequestsException e)
        {
            _apiErrorCount++;
            HandleRateLimit(e);
            return null;
        }
        catch (APIUnauthorizedException e)
        {
            _apiErrorCount++;
            RecordEvent("apiError", DescribeApiError(e));
            HandleError(e, "Spotify rejected a freshly refreshed access token. Re-authenticate in /spotifyhonorific config if this keeps happening.", resetClient: true);
            return null;
        }
        catch (APIException e)
        {
            _apiErrorCount++;
            RecordEvent("apiError", DescribeApiError(e));
            HandleError(e, $"Spotify API error ({DescribeApiError(e)}). Retrying next poll.");
            return null;
        }
        catch (Exception e)
        {
            _apiErrorCount++;
            RecordEvent("apiError", e.GetType().Name);
            HandleError(e, "Unhandled error during Spotify poll");
            return null;
        }
    }

    // Spotify sometimes rejects an access token we minted moments earlier:
    // 401s have been observed on tokens well under a second old, which no
    // expiry window can prevent. Mint a fresh token and run the request again
    // before calling it an error.
    //
    // Every caller holding a client from this service needs this, not just the
    // poll loop, so it wraps one request at a time: a retry re-runs only the
    // rejected call, never the caller's surrounding logic or chat output.
    public async Task<T> RunWithAuthRetryAsync<T>(ISpotifyClient client, Func<ISpotifyClient, Task<T>> operation)
    {
        try
        {
            return await operation(client).ConfigureAwait(false);
        }
        catch (APIUnauthorizedException)
        {
            RecordAuthRetry();

            using var refreshCts = CancellationTokenSource.CreateLinkedTokenSource(_shutdown.Token);
            refreshCts.CancelAfter(TOKEN_REFRESH_TIMEOUT_MS);
            var refreshed = await GetSpotifyClientAsync(refreshCts.Token, rejectedClient: client).ConfigureAwait(false);
            if (refreshed == null)
            {
                throw;
            }

            var result = await operation(refreshed).ConfigureAwait(false);
            RecordAuthRecovered();
            return result;
        }
    }

    private async Task<CurrentlyPlaying?> PollCurrentlyPlayingAsync(ISpotifyClient spotify)
    {
        using var pollCts = CancellationTokenSource.CreateLinkedTokenSource(_shutdown.Token);
        pollCts.CancelAfter(API_TIMEOUT_MS);
        return await spotify.Player.GetCurrentlyPlaying(new PlayerCurrentlyPlayingRequest(), pollCts.Token).ConfigureAwait(false);
    }

    // A rejected token we are about to refresh and retry. Counted separately
    // from the recoveries below because the retry can fail too, and a notice
    // claiming everything was handled must only fire when that is true.
    internal void RecordAuthRetry()
    {
        AuthRetryCount++;
        RecordEvent("authRetry");
    }

    // Repeated recoveries mean something outside this plugin keeps invalidating
    // its tokens. The cause is not knowable from here: Spotify rejects tokens
    // it minted seconds earlier, and a second app on the same Client ID is only
    // one way that happens. Report the observation and leave the diagnosis to
    // the report. Retries that did not recover surface through the normal error
    // path instead, so they are never described as handled.
    internal void RecordAuthRecovered()
    {
        AuthRecoveredCount++;
        RecordEvent("authRecovered");

        if (_tokenConflictAnnounced || AuthRecoveredCount < TOKEN_CONFLICT_THRESHOLD) return;

        _tokenConflictAnnounced = true;
        _chat.PrintError(
            $"SpotifyHonorific: Spotify has rejected this app's access token {AuthRecoveredCount} times. " +
            "Each one was recovered automatically and your title kept working, so no action is needed. " +
            "If it becomes constant, check that no other app is signed in with the same Spotify Client ID.");
    }

    internal static string DescribeApiError(APIException e)
        => e.Response?.StatusCode is { } status
            ? $"{e.GetType().Name} {(int)status}"
            : e.GetType().Name;

    internal static bool IsLoginRevoked(APIException e)
    {
        if (e.Response?.StatusCode == HttpStatusCode.Unauthorized) return true;
        if (e.Response?.StatusCode != HttpStatusCode.BadRequest) return false;

        var body = e.Response.Body as string ?? string.Empty;
        return body.Contains("invalid_grant", StringComparison.Ordinal)
            || body.Contains("invalid_client", StringComparison.Ordinal);
    }

    public void ResetClient()
    {
        _spotify = null;
        _nextRefreshAllowedAt = DateTime.MinValue;
    }

    internal bool IsShutDown => _shutdown.IsCancellationRequested;

    public CancellationTokenSource CreateRequestCancellation()
    {
        var cts = CancellationTokenSource.CreateLinkedTokenSource(_shutdown.Token);
        cts.CancelAfter(TOKEN_REFRESH_TIMEOUT_MS);
        return cts;
    }

    public async Task<ISpotifyClient?> GetAuthenticatedClientAsync(CancellationToken cancellationToken = default)
    {
        using var clientCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _shutdown.Token);
        clientCts.CancelAfter(TOKEN_REFRESH_TIMEOUT_MS);
        return await GetSpotifyClientAsync(clientCts.Token).ConfigureAwait(false);
    }

    private async Task<ISpotifyClient?> GetSpotifyClientAsync(CancellationToken cancellationToken, ISpotifyClient? rejectedClient = null)
    {
        await _refreshLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        var refreshToken = string.Empty;
        try
        {
            string clientId;
            (refreshToken, clientId) = _config.WithLock(() => (_config.SpotifyRefreshToken, _config.SpotifyClientId));

            if (refreshToken.IsNullOrWhitespace() || clientId.IsNullOrWhitespace())
            {
                return null;
            }

            var now = DateTime.UtcNow;
            var forceRefresh = rejectedClient != null && ReferenceEquals(rejectedClient, _spotify);
            if (!forceRefresh && _spotify != null && now < _accessTokenExpiresAt)
            {
                return _spotify;
            }

            if (now < _nextRefreshAllowedAt)
            {
                return null;
            }

            _pluginLog.Debug("Spotify token expired or missing, requesting new one...");

            var response = await _refreshToken(clientId, refreshToken, cancellationToken).ConfigureAwait(false);
            var lifetimeSeconds = response.ExpiresIn > 0 ? response.ExpiresIn : DEFAULT_TOKEN_LIFETIME_SECONDS;

            var stillCurrent = _config.WithLock(() =>
            {
                if (_config.SpotifyRefreshToken != refreshToken) return false;
                if (!string.IsNullOrEmpty(response.RefreshToken))
                {
                    _config.SpotifyRefreshToken = response.RefreshToken;
                }
                _config.LastSpotifyAuthTime = DateTime.Now;
                _config.SaveWithoutRevisionBump();
                return true;
            });

            if (!stillCurrent)
            {
                RecordEvent("refreshSuperseded");
                _spotify = null;
                return null;
            }

            TokenRefreshCount++;
            RecordEvent("tokenRefresh", $"expiresIn={lifetimeSeconds}s");
            _accessTokenExpiresAt = now.AddSeconds(Math.Max(lifetimeSeconds - TOKEN_EXPIRY_MARGIN_SECONDS, lifetimeSeconds / 2));
            _spotify = _createClient(response.AccessToken);
            return _spotify;
        }
        catch (APIException e) when (IsLoginRevoked(e))
        {
            var cleared = _config.WithLock(() =>
            {
                if (_config.SpotifyRefreshToken != refreshToken) return false;
                _config.SpotifyRefreshToken = string.Empty;
                _config.Save();
                return true;
            });
            RecordEvent("loginRevoked", $"{DescribeApiError(e)} cleared={cleared}");
            _pluginLog.Error(e, "Spotify rejected the refresh token, clearing authentication.");
            _spotify = null;
            return null;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (APITooManyRequestsException)
        {
            throw;
        }
        catch (Exception e)
        {
            RecordEvent("refreshFailed", e.GetType().Name);
            _pluginLog.Warning(e, $"Could not refresh the Spotify token, trying again in {REFRESH_FAILURE_BACKOFF_SECONDS}s.");
            LastError = $"Could not refresh the Spotify login. Retrying in {REFRESH_FAILURE_BACKOFF_SECONDS}s.";
            _spotify = null;
            _nextRefreshAllowedAt = DateTime.UtcNow.AddSeconds(REFRESH_FAILURE_BACKOFF_SECONDS);
            return null;
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    private void RecordResponseTime(long milliseconds)
    {
        lock (_statsLock)
        {
            _apiResponseTimes.Enqueue(milliseconds);

            if (_apiResponseTimes.Count > MAX_RESPONSE_TIME_SAMPLES)
            {
                _apiResponseTimes.Dequeue();
            }
        }
    }

    private void RecordEvent(string kind, string? detail = null)
    {
        if (Diagnostics.Enabled && kind != "pollOk") Diagnostics.Event($"spotify {kind} {detail}");

        lock (_statsLock)
        {
            _events.Enqueue(new PollEvent(DateTime.Now, kind, detail));

            if (_events.Count > MAX_EVENTS)
            {
                _events.Dequeue();
            }
        }
    }

    internal IReadOnlyList<PollEvent> GetEventSnapshot()
    {
        lock (_statsLock)
        {
            return _events.ToList();
        }
    }

    internal IReadOnlyList<long> GetResponseTimeSnapshot()
    {
        lock (_statsLock)
        {
            return _apiResponseTimes.ToList();
        }
    }

    internal void HandleRateLimit(APITooManyRequestsException e)
    {
        RateLimit429Count++;
        LastRetryAfter = e.RetryAfter;
        RecordEvent("rateLimited", $"{e.RetryAfter.TotalSeconds:0}s");

        var pause = RateLimitGate.Activate(e.RetryAfter, DateTime.Now);
        var message = $"Spotify rate limit hit (429). Pausing polling for {pause.TotalSeconds:0}s.";
        LastError = $"Rate limited by Spotify, polling resumes in about {FormatPause(pause)}.";

        _pluginLog.Warning(e, message);

        // Announce once per episode so users know why their title stopped;
        // a long rate limit re-arms the gate repeatedly and must not spam chat.
        if (!_rateLimitAnnounced)
        {
            _rateLimitAnnounced = true;
            _chat.PrintError(
                "SpotifyHonorific: Spotify is rate limiting this app's requests. " +
                "This is a Spotify-side limit on your Spotify application, often after very long continuous listening. " +
                $"It is not a plugin error. Polling is paused for about {FormatPause(pause)} and will resume automatically.");
        }
        else if (_config.EnableDebugLogging)
        {
            _chat.PrintError($"SpotifyHonorific: {message}");
        }

        AutoEnableRateLimitProtection();

        // The token is fine; keep the client so no refresh traffic is added.
    }

    private void AutoEnableRateLimitProtection()
    {
        var enabledNow = _config.WithLock(() =>
        {
            if (_config.RateLimitProtection) return false;
            _config.RateLimitProtection = true;
            _config.SaveWithoutRevisionBump();
            return true;
        });

        if (enabledNow)
        {
            _chat.Print(
                "SpotifyHonorific: Rate limit protection has been turned on automatically so this happens less. " +
                "You can change this in /spotifyhonorific config.");
        }
    }

    internal void RecordPollSuccess()
    {
        LastError = null;
        if (!_rateLimitAnnounced) return;

        // First successful poll after an announced episode: close the loop in
        // chat and let the fallback escalation start from scratch next time.
        _rateLimitAnnounced = false;
        RateLimitGate.ResetEscalation();
        _chat.Print("SpotifyHonorific: Spotify rate limit cleared, polling resumed.");
    }

    internal static string FormatPause(TimeSpan pause)
    {
        if (pause < TimeSpan.FromSeconds(90)) return $"{pause.TotalSeconds:0}s";
        if (pause < TimeSpan.FromMinutes(90)) return $"{pause.TotalMinutes:0}m";
        return $"{(int)pause.TotalHours}h {pause.Minutes}m";
    }

    // A recurring failure interleaved with successful polls must not print on
    // every occurrence: that is the "every few minutes" chat spam users hit.
    // Clearing the memo on success would not help, because the failures alternate
    // with successes; only elapsed time ends an episode.
    internal static bool ShouldAnnounceError(string message, string? lastMessage, DateTime lastAnnouncedAt, DateTime now, double cooldownMinutes)
        => message != lastMessage || now >= lastAnnouncedAt.AddMinutes(cooldownMinutes);

    private void HandleError(Exception? e, string message, bool resetClient = false)
    {
        LastError = message;

        if (e != null)
        {
            _pluginLog.Warning(e, message);
        }
        else
        {
            _pluginLog.Warning(message);
        }

        var now = DateTime.Now;
        if (_config.EnableDebugLogging &&
            ShouldAnnounceError(message, _lastAnnouncedError, _lastAnnouncedErrorAt, now, ERROR_ANNOUNCE_COOLDOWN_MINUTES))
        {
            _lastAnnouncedError = message;
            _lastAnnouncedErrorAt = now;
            _chat.PrintError($"SpotifyHonorific: {message}");
        }

        if (resetClient)
        {
            _spotify = null;
            _nextRefreshAllowedAt = DateTime.UtcNow.AddSeconds(REFRESH_FAILURE_BACKOFF_SECONDS);
        }
    }

    public void Dispose() => _shutdown.Cancel();
}
