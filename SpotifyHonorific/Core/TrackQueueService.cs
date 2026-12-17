using Dalamud.Plugin.Services;
using SpotifyAPI.Web;
using SpotifyHonorific.Utils;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading.Tasks;

namespace SpotifyHonorific.Core;

public class TrackQueueService
{
    private const int SEARCH_RESULT_LIMIT = 5;
    private const string NothingSeenYetMessage = "SpotifyHonorific: Haven't seen their song info yet, wait a few seconds and try again.";

    private readonly SpotifyPollingService _pollingService;
    private readonly IPluginLog _pluginLog;
    private readonly ChatNotifier _chat;

    public TrackQueueService(SpotifyPollingService pollingService, IPluginLog pluginLog, ChatNotifier chat)
    {
        _pollingService = pollingService;
        _pluginLog = pluginLog;
        _chat = chat;
    }

    public const string NeedsLoginText = "Queueing needs a Spotify login. Pick Spotify account in the Account tab and log in. The login stays when you switch modes.";

    public bool CanQueue => _pollingService.HasLogin;

    public void QueueNearbySong(SongQuery? query)
    {
        Diagnostics.Event($"nearby queue: query='{query?.Text}' hints='{(query == null ? "" : string.Join(" | ", query.Hints))}'");
        if (query == null)
        {
            _chat.Print(NothingSeenYetMessage);
            return;
        }

        _ = QueueTrackFromTitleAsync(query.Text, query.Hints);
    }

    public async Task QueueTrackFromTitleAsync(string rawTitle, IReadOnlyList<string>? titleHints = null)
    {
        var query = TitleTextCleaner.Clean(rawTitle);
        if (string.IsNullOrWhiteSpace(query))
        {
            _chat.Print("SpotifyHonorific: No track found in their title.");
            return;
        }

        if (_pollingService.RateLimitGate.IsActive(DateTime.UtcNow))
        {
            _chat.PrintError("SpotifyHonorific: Spotify is rate limiting requests right now. Try again in a little while.");
            return;
        }

        using var cts = _pollingService.CreateRequestCancellation();
        try
        {
            var spotify = await _pollingService.GetAuthenticatedClientAsync(cts.Token).ConfigureAwait(false);
            if (spotify == null)
            {
                _chat.PrintError("SpotifyHonorific: Couldn't reach Spotify just now, try again in a moment.");
                return;
            }

            var searchResponse = await _pollingService.RunWithAuthRetryAsync(spotify, s => s.Search
                .Item(new SearchRequest(SearchRequest.Types.Track, query) { Limit = SEARCH_RESULT_LIMIT }, cts.Token))
                .ConfigureAwait(false);
            var tracks = searchResponse.Tracks?.Items;
            if (tracks == null || tracks.Count == 0)
            {
                _chat.Print($"SpotifyHonorific: No track found for \"{query}\".");
                return;
            }

            var track = PickBestMatch(tracks, titleHints ?? [query]);

            // A search that recovered from a 401 left a fresh client behind; reuse it instead of refreshing again.
            var queueClient = await _pollingService.GetAuthenticatedClientAsync(cts.Token).ConfigureAwait(false) ?? spotify;
            await _pollingService.RunWithAuthRetryAsync(queueClient,
                s => s.Player.AddToQueue(new PlayerAddToQueueRequest(track.Uri), cts.Token)).ConfigureAwait(false);
            var artistNames = string.Join(", ", track.Artists.Select(a => a.Name));
            _chat.Print($"SpotifyHonorific: Queued \"{track.Name}\" by {artistNames}.");
        }
        catch (OperationCanceledException)
        {
            if (_pollingService.IsShutDown) return;
            _chat.PrintError("SpotifyHonorific: Spotify did not answer in time. Try again in a moment.");
        }
        catch (APITooManyRequestsException e)
        {
            _pollingService.HandleRateLimit(e);
            _chat.PrintError("SpotifyHonorific: Spotify is rate limiting requests right now. Try again in a little while.");
        }
        catch (APIUnauthorizedException e)
        {
            _pluginLog.Warning(e, "Spotify rejected queue request as unauthorized (token missing the queue scope or expired).");
            _chat.PrintError("SpotifyHonorific: Spotify authorization is missing the queue permission. Re-click 'Authenticate with Spotify' in /spotifyhonorific config, then try again.");
        }
        catch (APIException e) when (e.Response?.StatusCode == HttpStatusCode.Forbidden)
        {
            _pluginLog.Warning(e, "Spotify rejected queue request due to insufficient scope.");
            _chat.PrintError("SpotifyHonorific: Queueing needs a Spotify permission this plugin didn't have before. Re-click 'Authenticate with Spotify' in /spotifyhonorific config, then try again.");
        }
        catch (APIException e) when (e.Response?.StatusCode == HttpStatusCode.NotFound)
        {
            // Spotify answers 404 NO_ACTIVE_DEVICE when nothing has played recently.
            _pluginLog.Warning(e, "Spotify queue request failed: no active device.");
            _chat.PrintError("SpotifyHonorific: No active Spotify device. Open Spotify and play or pause something first, then try again.");
        }
        catch (Exception e)
        {
            _pluginLog.Error(e, "Failed to queue track from nearby title.");
            _chat.PrintError("SpotifyHonorific: Failed to queue track. Check /xllog for details.");
        }
    }

    // Spotify sometimes ranks another release of the same song first, such as a romanized title.
    internal static FullTrack PickBestMatch(IReadOnlyList<FullTrack> tracks, IReadOnlyList<string> titleHints)
    {
        foreach (var hint in titleHints)
        {
            var exact = tracks.FirstOrDefault(t => string.Equals(t.Name, hint.Trim(), StringComparison.OrdinalIgnoreCase));
            if (exact != null) return exact;
        }

        foreach (var hint in titleHints)
        {
            var partial = tracks.FirstOrDefault(t => hint.Contains(t.Name, StringComparison.OrdinalIgnoreCase));
            if (partial != null) return partial;
        }

        return tracks[0];
    }
}
