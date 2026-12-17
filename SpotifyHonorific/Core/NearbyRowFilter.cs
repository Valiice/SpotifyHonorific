using SpotifyHonorific.Utils;
using System;

namespace SpotifyHonorific.Core;

public static class NearbyRowFilter
{
    // A scan runs every three seconds, so a row older than this was missed by several scans: the player left or cleared their title.
    private const double StaleSeconds = 10;

    public static bool Matches(string rawTitle, string? song, bool knownListener, bool onlyLikelySongs, string searchFilter)
    {
        var likelySong = !onlyLikelySongs || knownListener || SongTitleHeuristic.LooksLikeSong(rawTitle);

        return likelySong
            && (string.IsNullOrEmpty(searchFilter)
                || rawTitle.Contains(searchFilter, StringComparison.OrdinalIgnoreCase)
                || (song?.Contains(searchFilter, StringComparison.OrdinalIgnoreCase) ?? false));
    }

    public static bool IsStale(DateTime lastSeen, DateTime now) => (now - lastSeen).TotalSeconds > StaleSeconds;
}
