using System;
using System.Linq;

namespace SpotifyHonorific.Utils;

public static class SpotifyPlaceholderDetector
{
    // Filler phase of the default SpotifyHonorific templates, shown between the track and the artist.
    private const string PlaceholderText = "Listening to Spotify";

    public static bool IsPlaceholder(string cleanedTitle) =>
        string.Equals(cleanedTitle.Trim(), PlaceholderText, StringComparison.OrdinalIgnoreCase);

    // Digits alone still count, since track names like "505" or "1999" are real.
    public static bool IsNoInfoPhase(string cleanedTitle) =>
        IsPlaceholder(cleanedTitle) || !cleanedTitle.Any(char.IsLetterOrDigit);
}
