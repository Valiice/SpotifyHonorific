using Dalamud.Utility;
using SpotifyAPI.Web;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace SpotifyHonorific.Core;

public sealed class LocalMediaSource(IMediaReader? reader) : IDisposable
{
    private const string SpotifyAppMarker = "spotif";
    private const string NotSupportedText = "Offline mode and Any player only work on Windows and Linux.";
    private const string NoGdbusText =
        "Offline mode and Any player need gdbus. Install it with your package manager " +
        "(the package is usually called libglib2.0-bin or glib2), then restart the game.";

    private string _traceSessions = string.Empty;
    private string _traceSource = string.Empty;
    private string _lastError = string.Empty;
    private string? _lastAppId;

    // Under Wine the plugin reports Windows, so the host is asked through Dalamud.
    private static readonly Lazy<bool> LinuxHost = new(() => Util.IsWine() && Util.GetHostPlatform() == OSPlatform.Linux);

    public static bool IsLinuxHost => LinuxHost.Value;

    public string? UnavailableReason => reader == null ? NoReaderText(IsLinuxHost) : reader.UnavailableReason;

    internal static string NoReaderText(bool linuxHost) => linuxHost ? NoGdbusText : NotSupportedText;

    public static LocalMediaSource ForThisComputer()
    {
        if (!Util.IsWine()) return new(new WindowsMediaReader());
        return new(IsLinuxHost && LinuxMediaReader.IsSupported ? new LinuxMediaReader() : null);
    }

    public async Task<SpotifyPollResult?> GetCurrentlyPlayingTrackAsync(bool anyPlayer, bool musicOnly)
    {
        if (reader == null) return null;

        try
        {
            var result = await reader.ReadAsync(s => Candidates(s, anyPlayer, _lastAppId), t => IsAcceptable(t, musicOnly)).ConfigureAwait(false);
            _lastError = string.Empty;
            if (result == null) return null;

            if (Diagnostics.Enabled)
            {
                Diagnostics.Changed(ref _traceSessions, "local media sessions: " +
                    string.Join(", ", result.Sessions.Select(s => $"{s.AppId}={(s.IsPlaying ? "playing" : "stopped")}")));
            }

            var track = result.Track;
            if (track == null) return new SpotifyPollResult(null, null);
            _lastAppId = track.AppId;
            if (Diagnostics.Enabled) Diagnostics.Changed(ref _traceSource, $"local media source: {track.AppId}");
            return new SpotifyPollResult(ToTrack(track), ProgressMs(track, DateTimeOffset.Now));
        }
        catch (Exception e)
        {
            if (e.Message != _lastError) Diagnostics.Error(e, "local media read");
            _lastError = e.Message;
            return null;
        }
    }

    internal static List<int> Candidates(IReadOnlyList<MediaSession> sessions, bool anyPlayer, string? lastAppId = null)
    {
        var spotify = new List<int>();
        var others = new List<int>();
        for (var i = 0; i < sessions.Count; i++)
        {
            if (!sessions[i].IsPlaying) continue;
            var group = IsSpotify(sessions[i].AppId) ? spotify : others;
            // Two players can show the same song, so the one read last stays first and they never take turns.
            if (sessions[i].AppId == lastAppId) group.Insert(0, i);
            else group.Add(i);
        }

        if (anyPlayer) spotify.AddRange(others);
        return spotify;
    }

    // Music services report an album; videos, streams and posts do not.
    internal static bool IsAcceptable(MediaTrack track, bool musicOnly)
        => !string.IsNullOrWhiteSpace(track.Title)
           && (!musicOnly || IsSpotify(track.AppId) || !string.IsNullOrWhiteSpace(track.Album));

    private static bool IsSpotify(string appId) => appId.Contains(SpotifyAppMarker, StringComparison.OrdinalIgnoreCase);

    internal static int ProgressMs(MediaTrack track, DateTimeOffset now)
    {
        // Players only report their position on play, pause and seek, so count forward from the last report.
        var progress = track.Position + (now - track.LastUpdated);
        return (int)Math.Clamp(progress.TotalMilliseconds, 0, DurationMs(track));
    }

    internal static FullTrack ToTrack(MediaTrack track)
    {
        var artists = ToArtists(track.Artists);
        return new FullTrack
        {
            // Players can report the length after the title, so it is part of the id and a late length re-renders.
            Id = $"local:{string.Join(", ", track.Artists)}:{track.Album}:{track.Title}:{DurationMs(track)}",
            Uri = string.Empty,
            Href = string.Empty,
            Type = ItemType.Track,
            Name = track.Title,
            Artists = artists,
            Album = new SimpleAlbum
            {
                Id = string.Empty,
                Uri = string.Empty,
                Href = string.Empty,
                Type = string.Empty,
                Name = track.Album,
                AlbumType = string.Empty,
                ReleaseDate = string.Empty,
                ReleaseDatePrecision = string.Empty,
                Artists = track.AlbumArtists is { Count: > 0 } ? ToArtists(track.AlbumArtists) : artists,
                Images = [new Image { Url = string.Empty }],
                ExternalUrls = [],
            },
            DurationMs = DurationMs(track),
            TrackNumber = track.TrackNumber,
            ExternalUrls = [],
            PreviewUrl = string.Empty,
        };
    }

    private static int DurationMs(MediaTrack track)
        => (int)Math.Clamp(track.EndTime.TotalMilliseconds, 0, int.MaxValue);

    private static List<SimpleArtist> ToArtists(IReadOnlyList<string> artists)
        => artists.Where(name => !string.IsNullOrWhiteSpace(name))
            .Select(name => new SimpleArtist { Name = name, Id = string.Empty, Uri = string.Empty, Href = string.Empty, Type = string.Empty, ExternalUrls = [] })
            .ToList();

    public void Dispose() => reader?.Dispose();
}
