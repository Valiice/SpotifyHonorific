using System.Text.RegularExpressions;

namespace SpotifyHonorific.Utils;

public static partial class TitleTextCleaner
{
    // Keeps letters, numbers, combining marks, whitespace, and punctuation
    // that commonly appears inside real track/artist names (hyphen, apostrophe,
    // ampersand, parentheses, comma, period). Everything else, decorative
    // symbols like music notes, stars, guillemets, hearts, is stripped, since
    // those come from arbitrary user-configured Scriban templates and carry
    // no search-relevant meaning.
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
