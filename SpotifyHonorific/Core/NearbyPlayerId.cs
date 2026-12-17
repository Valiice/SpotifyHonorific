namespace SpotifyHonorific.Core;

public readonly record struct NearbyPlayerId(string Name, uint HomeWorldId)
{
    // Users share their trace, so names stay out of it; string hashes are seeded per process, so an alias only holds for one session.
    public string TraceAlias => $"player-{(uint)GetHashCode():x8}";
}
