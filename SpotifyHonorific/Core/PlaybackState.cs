using SpotifyAPI.Web;

namespace SpotifyHonorific.Core;

public sealed class PlaybackState
{
    public FullTrack? CurrentTrack { get; set; }
    internal System.DateTimeOffset? TrackStartedAt { get; set; }
}
