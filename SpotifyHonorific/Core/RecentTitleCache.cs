using SpotifyHonorific.Utils;
using System;
using System.Collections.Generic;
using System.Linq;

namespace SpotifyHonorific.Core;

// Tracks, per character, the last couple of distinct "real" (non-placeholder)
// title samples seen recently. The default SpotifyHonorific template cycles
// every ~10s between a "Listening to Spotify" placeholder, the track name,
// and the artist name, sampling this plugin's own 3s poll over one cycle
// naturally captures both the track and artist phases, which can then be
// combined into a much better Spotify search query than whatever single
// phase happens to be showing at the exact moment someone right-clicks.
public sealed class RecentTitleCache
{
    private const int SongParts = 2;
    private const double MaxAgeSeconds = 40.0;
    // Phases of the default template are ~10s apart within one ~30s cycle;
    // two samples further apart than this likely straddle a song change.
    private const double SameCycleWindowSeconds = 15.0;
    private const string DisplaySeparator = " · ";

    private sealed class Sample
    {
        public required string Text { get; init; }
        public required DateTime FirstSeenAt { get; init; }
        public required DateTime SeenAt { get; set; }
    }

    private sealed class Listener
    {
        public List<Sample> Samples { get; } = [];

        // Set once one text came back after the other was shown. That proves the two
        // cycle within one song, so the pair is kept however long each phase lasts.
        public bool Alternated { get; set; }
    }

    private readonly Dictionary<string, Listener> _listeners = new();
    private readonly HashSet<string> _knownSpotifyListeners = new();

    public void Record(string characterName, string cleanedTitle, DateTime seenAt)
    {
        if (string.IsNullOrWhiteSpace(cleanedTitle)) return;

        if (SpotifyPlaceholderDetector.IsPlaceholder(cleanedTitle))
        {
            // The placeholder phase carries no song info, but seeing it at all
            // proves this character runs SpotifyHonorific, remember that so
            // the window's song filter can pass them regardless of what
            // symbols their template uses.
            _knownSpotifyListeners.Add(characterName);
            return;
        }

        if (SpotifyPlaceholderDetector.IsNoInfoPhase(cleanedTitle)) return;

        if (!_listeners.TryGetValue(characterName, out var listener))
        {
            listener = new Listener();
            _listeners[characterName] = listener;
        }

        var samples = listener.Samples;
        if (samples.RemoveAll(s => (seenAt - s.SeenAt).TotalSeconds > MaxAgeSeconds) > 0)
        {
            listener.Alternated = false;
        }

        var existing = samples.Find(s => s.Text == cleanedTitle);
        if (existing != null)
        {
            listener.Alternated |= samples.Exists(s => s.SeenAt > existing.SeenAt);
            existing.SeenAt = seenAt;
            return;
        }

        // A third text means the song changed, and so does any new text after one that stayed on screen longer than any
        // cycle phase. Keeping the older text would pair it with the new song.
        if (samples.Count >= SongParts || IsStaticTitle(listener))
        {
            samples.Clear();
            listener.Alternated = false;
        }

        samples.Add(new Sample { Text = cleanedTitle, FirstSeenAt = seenAt, SeenAt = seenAt });
    }

    private static bool IsStaticTitle(Listener listener)
        => listener.Samples.Count == 1
           && !listener.Alternated
           && (listener.Samples[0].SeenAt - listener.Samples[0].FirstSeenAt).TotalSeconds > MaxAgeSeconds;

    public bool IsKnownSpotifyListener(string characterName) => _knownSpotifyListeners.Contains(characterName);

    // The texts that make up the player's current song, in the order they
    // first appeared, so the result reads the same in every phase of the cycle.
    public IReadOnlyList<string> GetFreshSamples(string characterName, DateTime now)
    {
        if (!_listeners.TryGetValue(characterName, out var listener)) return [];

        var fresh = listener.Samples.FindAll(s => (now - s.SeenAt).TotalSeconds <= MaxAgeSeconds);
        if (fresh.Count == 0) return [];

        var newest = fresh.MaxBy(s => s.SeenAt)!;

        // A sample already containing a "Track - Artist" pattern is complete
        // on its own; appending an older sample only risks polluting the
        // query with text left over from a previous song.
        if (fresh.Count == 1 || SongTitleHeuristic.HasTrackArtistPattern(newest.Text)) return [newest.Text];

        var oldest = fresh.MinBy(s => s.SeenAt)!;
        var sameSong = listener.Alternated || (newest.SeenAt - oldest.SeenAt).TotalSeconds <= SameCycleWindowSeconds;
        if (!sameSong) return [newest.Text];

        fresh.Sort(static (a, b) => a.FirstSeenAt.CompareTo(b.FirstSeenAt));
        return fresh.ConvertAll(s => s.Text);
    }

    public string? BuildSearchQuery(string characterName, DateTime now) => Join(characterName, now, " ");

    public string? DescribeSong(string characterName, DateTime now) => Join(characterName, now, DisplaySeparator);

    private string? Join(string characterName, DateTime now, string separator)
    {
        var parts = GetFreshSamples(characterName, now);
        return parts.Count == 0 ? null : string.Join(separator, parts);
    }

    // Diagnostic report only: which characters we know about and how much
    // usable data we hold for each, without exposing the sample texts' owners
    // beyond this process (the report anonymizes the names).
    internal IReadOnlyList<(string CharacterName, bool KnownListener, int FreshSampleCount)> GetDiagnosticSnapshot(DateTime now)
    {
        var names = new HashSet<string>(_listeners.Keys);
        names.UnionWith(_knownSpotifyListeners);

        return names
            .OrderBy(n => n)
            .Select(n => (n, _knownSpotifyListeners.Contains(n), GetFreshSamples(n, now).Count))
            .ToList();
    }
}
