using System.Linq;
using System.Text.RegularExpressions;

namespace SpotifyHonorific.Utils;

public static partial class SongTitleHeuristic
{
    // Symbols the default SpotifyHonorific templates and similar music templates wrap the title in.
    private static readonly string[] MusicSymbols = ["♪", "♫", "♩", "♬", "🎵", "🎶"];

    [GeneratedRegex(@".+ - .+")]
    private static partial Regex TrackArtistSeparatorPattern();

    // Honorific titles are free text with no record of what set them, so this is a guess.
    public static bool LooksLikeSong(string title)
    {
        if (string.IsNullOrWhiteSpace(title)) return false;

        if (MusicSymbols.Any(title.Contains)) return true;

        return HasTrackArtistPattern(title);
    }

    public static bool HasTrackArtistPattern(string title) => TrackArtistSeparatorPattern().IsMatch(title);
}
