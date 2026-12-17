using SpotifyHonorific.Utils;
using System;
using System.Collections.Generic;

namespace SpotifyHonorific.Core;

public sealed class NearbyTitleHistory
{
    private const int MaxEntries = 100;

    private readonly List<NearbyPlayerEntry> _entries = new();
    private readonly Dictionary<NearbyPlayerId, NearbyPlayerEntry> _byId = new();

    public IReadOnlyList<NearbyPlayerEntry> Entries => _entries;

    public bool Upsert(NearbyPlayerId player, string rawTitle, DateTime seenAt)
    {
        if (_byId.TryGetValue(player, out var existing))
        {
            var changed = existing.RawTitle != rawTitle;
            existing.RawTitle = rawTitle;
            existing.LastSeen = seenAt;
            if (changed) existing.CleanedTitle = TitleTextCleaner.Clean(rawTitle);
            return changed;
        }

        if (_entries.Count >= MaxEntries)
        {
            EvictOldest();
        }

        var entry = new NearbyPlayerEntry
        {
            CharacterName = player.Name,
            HomeWorldId = player.HomeWorldId,
            RawTitle = rawTitle,
            LastSeen = seenAt,
            CleanedTitle = TitleTextCleaner.Clean(rawTitle),
        };
        _entries.Add(entry);
        _byId.Add(player, entry);
        return true;
    }

    public NearbyPlayerEntry? Find(NearbyPlayerId player) => _byId.GetValueOrDefault(player);

    private void EvictOldest()
    {
        var oldest = 0;
        for (var i = 1; i < _entries.Count; i++)
        {
            if (_entries[i].LastSeen < _entries[oldest].LastSeen) oldest = i;
        }

        _byId.Remove(_entries[oldest].Id);
        _entries.RemoveAt(oldest);
    }
}
