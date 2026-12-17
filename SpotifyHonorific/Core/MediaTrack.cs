using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace SpotifyHonorific.Core;

public sealed record MediaSession(string AppId, bool IsPlaying);

public sealed record MediaTrack(string AppId, string Title, IReadOnlyList<string> Artists, string Album, TimeSpan Position, TimeSpan EndTime, DateTimeOffset LastUpdated, IReadOnlyList<string>? AlbumArtists = null, int TrackNumber = 0);

public sealed record MediaReadResult(IReadOnlyList<MediaSession> Sessions, MediaTrack? Track);

public interface IMediaReader : IDisposable
{
    string? UnavailableReason { get; }

    Task<MediaReadResult?> ReadAsync(Func<IReadOnlyList<MediaSession>, IEnumerable<int>> candidates, Func<MediaTrack, bool> accept);
}
