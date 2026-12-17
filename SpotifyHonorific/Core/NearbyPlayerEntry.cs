using System;

namespace SpotifyHonorific.Core;

public sealed class NearbyPlayerEntry
{
    public required string CharacterName { get; set; }
    public uint HomeWorldId { get; init; }
    public required string RawTitle { get; set; }
    public required DateTime LastSeen { get; set; }
    public string CleanedTitle { get; set; } = string.Empty;
    public string? LastSong { get; set; }
    public bool KnownSpotifyListener { get; set; }

    public NearbyPlayerId Id => new(CharacterName, HomeWorldId);
}
