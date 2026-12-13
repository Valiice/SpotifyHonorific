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

    private readonly SpotifyPollingService _pollingService;
    private readonly IPluginLog _pluginLog;
    private readonly ChatNotifier _chat;

    public TrackQueueService(SpotifyPollingService pollingService, IPluginLog pluginLog, ChatNotifier chat)
    {
        _pollingService = pollingService;
        _pluginLog = pluginLog;
        _chat = chat;
    }

    public async Task QueueTrackFromTitleAsync(string rawTitle, IReadOnlyList<string>? titleHints = null)
    {
        var query = TitleTextCleaner.Clean(rawTitle);
        if (string.IsNullOrWhiteSpace(query))
        {
            _chat.Print("SpotifyHonorific: No track found in their title.");
            return;
        }

        if (_pollingService.RateLimitGate.IsActive(DateTime.Now))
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
                _chat.PrintError("SpotifyHonorific: Not authenticated with Spotify. Use /spotifyhonorific config to log in.");
                return;
            }

            // Both calls go through the auth retry: the spurious 401s that hit
            // the poll loop hit these too, and without it a transient rejection
            // tells the user to re-authenticate, which does not help.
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

            // Re-read the client: if the search above recovered from a 401 it
            // did so onto a fresh one, and starting the queue call from the
            // rejected client would burn a second refresh to rediscover that.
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
            // Spotify returns 404 NO_ACTIVE_DEVICE when nothing has played
            // recently, the queue needs an active playback session to attach to.
            _pluginLog.Warning(e, "Spotify queue request failed: no active device.");
            _chat.PrintError("SpotifyHonorific: No active Spotify device. Open Spotify and play or pause something first, then try again.");
        }
        catch (Exception e)
        {
            _pluginLog.Error(e, "Failed to queue track from nearby title.");
            _chat.PrintError("SpotifyHonorific: Failed to queue track. Check /xllog for details.");
        }
    }

    // Spotify's ranking sometimes puts a different release of the same song
    // first (e.g. a romanized "Usseewa" over the Japanese-titled "うっせぇわ"
    // the player's title actually showed). Prefer the result whose name
    // matches one of the title texts we actually saw, falling back to
    // Spotify's top hit.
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
