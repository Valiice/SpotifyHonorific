using SpotifyHonorific.Utils;
using System;
using System.Collections.Generic;
using System.Linq;

namespace SpotifyHonorific.Core;

// The default template cycles a placeholder, the track and the artist, so a few polls together hold the whole song.
public sealed class RecentTitleCache
{
    private const int SongParts = 2;
    private const double MaxAgeSeconds = 40.0;
    // Default template phases are about 10 s apart, so samples further apart than this straddle a song change.
    private const double SameCycleWindowSeconds = 15.0;
    private const int MaxKnownListeners = 200;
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

        // Set once a text came back after the other was shown, which proves both belong to one song.
        public bool Alternated { get; set; }
    }

    private readonly Dictionary<NearbyPlayerId, Listener> _listeners = new();
    private readonly Dictionary<NearbyPlayerId, DateTime> _knownSpotifyListeners = new();

    public void Record(NearbyPlayerId player, string cleanedTitle, DateTime seenAt)
    {
        if (string.IsNullOrWhiteSpace(cleanedTitle)) return;

        if (SpotifyPlaceholderDetector.IsPlaceholder(cleanedTitle))
        {
            RememberSpotifyListener(player, seenAt);
            return;
        }

        if (SpotifyPlaceholderDetector.IsNoInfoPhase(cleanedTitle)) return;

        if (!_listeners.TryGetValue(player, out var listener))
        {
            DropExpiredListeners(seenAt);
            listener = new Listener();
            _listeners[player] = listener;
        }

        var samples = listener.Samples;
        if (RemoveExpiredSamples(samples, seenAt))
        {
            listener.Alternated = false;
        }

        var existing = FindSample(samples, cleanedTitle);
        if (existing != null)
        {
            listener.Alternated |= HasSampleSeenAfter(samples, existing.SeenAt);
            existing.SeenAt = seenAt;
            return;
        }

        // A third text means the song changed, and so does a new text after one that stayed longer than any cycle phase.
        if (samples.Count >= SongParts || IsStaticTitle(listener))
        {
            samples.Clear();
            listener.Alternated = false;
        }

        samples.Add(new Sample { Text = cleanedTitle, FirstSeenAt = seenAt, SeenAt = seenAt });
    }

    public bool IsKnownSpotifyListener(NearbyPlayerId player) => _knownSpotifyListeners.ContainsKey(player);

    public IReadOnlyList<string> GetFreshSamples(NearbyPlayerId player, DateTime now)
    {
        if (!_listeners.TryGetValue(player, out var listener)) return [];

        var fresh = listener.Samples.FindAll(s => !IsExpired(s, now));
        if (fresh.Count == 0) return [];

        var newest = fresh.MaxBy(s => s.SeenAt)!;

        // A "Track - Artist" text is complete on its own; an older sample could only be left over from a previous song.
        if (fresh.Count == 1 || SongTitleHeuristic.HasTrackArtistPattern(newest.Text)) return [newest.Text];

        var oldest = fresh.MinBy(s => s.SeenAt)!;
        var sameSong = listener.Alternated || (newest.SeenAt - oldest.SeenAt).TotalSeconds <= SameCycleWindowSeconds;
        if (!sameSong) return [newest.Text];

        fresh.Sort(static (a, b) => a.FirstSeenAt.CompareTo(b.FirstSeenAt));
        return fresh.ConvertAll(s => s.Text);
    }

    public SongQuery? BuildSearchQuery(NearbyPlayerId player, DateTime now, string? fallbackTitle)
    {
        var samples = GetFreshSamples(player, now);
        if (samples.Count > 0) return new SongQuery(string.Join(' ', samples), samples);

        if (fallbackTitle == null) return null;

        var cleaned = TitleTextCleaner.Clean(fallbackTitle);
        return SpotifyPlaceholderDetector.IsNoInfoPhase(cleaned) ? null : new SongQuery(cleaned, [cleaned]);
    }

    public string? DescribeSong(NearbyPlayerId player, DateTime now)
    {
        var parts = GetFreshSamples(player, now);
        return parts.Count == 0 ? null : string.Join(DisplaySeparator, parts);
    }

    internal IReadOnlyList<(string CharacterName, bool KnownListener, int FreshSampleCount)> GetDiagnosticSnapshot(DateTime now)
    {
        var players = new HashSet<NearbyPlayerId>(_listeners.Keys);
        players.UnionWith(_knownSpotifyListeners.Keys);

        return players
            .OrderBy(p => p.Name, StringComparer.Ordinal)
            .ThenBy(p => p.HomeWorldId)
            .Select(p => (p.Name, IsKnownSpotifyListener(p), GetFreshSamples(p, now).Count))
            .ToList();
    }

    private void RememberSpotifyListener(NearbyPlayerId player, DateTime seenAt)
    {
        if (!_knownSpotifyListeners.ContainsKey(player) && _knownSpotifyListeners.Count >= MaxKnownListeners)
        {
            ForgetLongestUnseenListener();
        }

        _knownSpotifyListeners[player] = seenAt;
    }

    private void ForgetLongestUnseenListener()
    {
        var first = true;
        var oldest = default(KeyValuePair<NearbyPlayerId, DateTime>);
        foreach (var known in _knownSpotifyListeners)
        {
            if (!first && known.Value >= oldest.Value) continue;
            oldest = known;
            first = false;
        }

        _knownSpotifyListeners.Remove(oldest.Key);
    }

    private void DropExpiredListeners(DateTime now)
    {
        foreach (var (player, listener) in _listeners)
        {
            if (!HasFreshSample(listener, now)) _listeners.Remove(player);
        }
    }

    private static bool HasFreshSample(Listener listener, DateTime now)
    {
        foreach (var sample in listener.Samples)
        {
            if (!IsExpired(sample, now)) return true;
        }

        return false;
    }

    private static bool RemoveExpiredSamples(List<Sample> samples, DateTime now)
    {
        var removed = false;
        for (var i = samples.Count - 1; i >= 0; i--)
        {
            if (!IsExpired(samples[i], now)) continue;
            samples.RemoveAt(i);
            removed = true;
        }

        return removed;
    }

    private static Sample? FindSample(List<Sample> samples, string text)
    {
        foreach (var sample in samples)
        {
            if (sample.Text == text) return sample;
        }

        return null;
    }

    private static bool HasSampleSeenAfter(List<Sample> samples, DateTime seenAt)
    {
        foreach (var sample in samples)
        {
            if (sample.SeenAt > seenAt) return true;
        }

        return false;
    }

    private static bool IsExpired(Sample sample, DateTime now) => (now - sample.SeenAt).TotalSeconds > MaxAgeSeconds;

    private static bool IsStaticTitle(Listener listener)
        => listener.Samples.Count == 1
           && !listener.Alternated
           && (listener.Samples[0].SeenAt - listener.Samples[0].FirstSeenAt).TotalSeconds > MaxAgeSeconds;
}
