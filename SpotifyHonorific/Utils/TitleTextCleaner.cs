using System.Text.RegularExpressions;

namespace SpotifyHonorific.Utils;

public static partial class TitleTextCleaner
{
    [GeneratedRegex(@"[^\p{L}\p{N}\p{M}\s'\-&(),.]")]
    private static partial Regex DecorativeSymbolPattern();

    // Playback timers like "02:56" carry no song info and would otherwise clean to bare digits.
    [GeneratedRegex(@"\d+:\d{2}")]
    private static partial Regex PlaybackTimerPattern();

    [GeneratedRegex(@"\s+")]
    private static partial Regex RepeatedWhitespacePattern();

    public static string Clean(string rawTitle)
    {
        var withoutTimers = PlaybackTimerPattern().Replace(rawTitle, "");
        var stripped = DecorativeSymbolPattern().Replace(withoutTimers, "");
        var collapsed = RepeatedWhitespacePattern().Replace(stripped, " ");
        return collapsed.Trim();
    }
}
