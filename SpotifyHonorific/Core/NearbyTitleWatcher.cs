using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Plugin.Services;
using SpotifyHonorific.Utils;
using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace SpotifyHonorific.Core;

/// <summary>
/// Polls nearby players' Honorific titles on a timer. A full pass over the
/// object table is sliced across consecutive frames (<see cref="SlotsPerFrame"/>
/// slots per <see cref="Update"/> call) so the per-frame cost stays bounded
/// regardless of zone population. The <see cref="TickIntervalSeconds"/> cadence
/// is measured from the start of one pass to the start of the next, not from
/// when the previous pass finished.
/// </summary>
public sealed class NearbyTitleWatcher
{
    private const double TickIntervalSeconds = 3.0;
    private const int SlotsPerFrame = 25;
    // Players only ever occupy the character manager's slots; the rest of the table holds client-side objects.
    private const int CharacterSlots = 200;

    private readonly IObjectTable _objectTable;
    private readonly IHonorificTitleReader _titleReader;
    private readonly RecentTitleCache _recentTitleCache;
    private readonly NearbyTitleHistory _history = new();

    private double _timer;
    private int _cursor; // 0 means no pass in progress; otherwise the next slot to process
    private DateTime _passStartedAt;
    private DateTime _previousPassStartedAt;

    private readonly HashSet<string> _tracePresentPlayers = [];
    private long _tracePassStartTimestamp;
    private long _tracePassCpuTicks;
    private int _tracePassFrames;
    private int _tracePassPlayers;
    private int _tracePassTitles;
    private (int Players, int Titles, int History) _tracedPassCounts = (-1, -1, -1);

    public NearbyTitleWatcher(IObjectTable objectTable, IHonorificTitleReader titleReader, RecentTitleCache recentTitleCache)
    {
        _objectTable = objectTable;
        _titleReader = titleReader;
        _recentTitleCache = recentTitleCache;
    }

    public IReadOnlyList<NearbyPlayerEntry> History => _history.Entries;

    public int CompletedPasses { get; private set; }

    internal RecentTitleCache RecentTitleCache => _recentTitleCache;

    internal IHonorificTitleReader TitleReader => _titleReader;

    public void Update(double deltaSeconds)
    {
        _timer += deltaSeconds;
        if (_cursor == 0)
        {
            if (_timer < TickIntervalSeconds) return;
            _timer = 0;
            // Index 0 is always the local player (see Updater.cs character index 0
            // usage for Honorific.SetCharacterTitle/ClearCharacterTitle), skip it.
            _cursor = 1;
            _previousPassStartedAt = _passStartedAt;
            _passStartedAt = DateTime.Now;
            StartPassTrace();
        }

        var sliceStart = Stopwatch.GetTimestamp();
        var length = Math.Min(_objectTable.Length, CharacterSlots);
        var end = Math.Min(_cursor + SlotsPerFrame, length);
        for (var i = _cursor; i < end; i++)
        {
            if (_objectTable[i] is not IPlayerCharacter playerCharacter) continue;

            var characterName = playerCharacter.Name.TextValue;
            _tracePassPlayers++;
            if (Diagnostics.Enabled) _tracePresentPlayers.Add(characterName);

            if (!_titleReader.TryGetTitle(i, out var title)) continue;

            _tracePassTitles++;
            var changed = _history.Upsert(characterName, title, _passStartedAt);
            var entry = _history.Find(characterName)!;
            var cleaned = entry.CleanedTitle;
            _recentTitleCache.Record(characterName, cleaned, _passStartedAt);
            if (changed) entry.LastSong = _recentTitleCache.DescribeSong(characterName, _passStartedAt) ?? entry.LastSong;
            if (changed && Diagnostics.Enabled) TraceTitle(characterName, title, cleaned);
        }

        _tracePassCpuTicks += Stopwatch.GetTimestamp() - sliceStart;
        _tracePassFrames++;
        _cursor = end >= length ? 0 : end;
        if (_cursor != 0) return;

        CompletedPasses++;
        if (Diagnostics.Enabled) TracePassEnd(length);
    }

    private void StartPassTrace()
    {
        _tracePresentPlayers.Clear();
        _tracePassStartTimestamp = Stopwatch.GetTimestamp();
        _tracePassCpuTicks = 0;
        _tracePassFrames = 0;
        _tracePassPlayers = 0;
        _tracePassTitles = 0;
    }

    private void TraceTitle(string characterName, string rawTitle, string cleaned)
    {
        var kind = SpotifyPlaceholderDetector.IsPlaceholder(cleaned) ? "placeholder"
            : SpotifyPlaceholderDetector.IsNoInfoPhase(cleaned) ? "noinfo"
            : "text";
        Diagnostics.Event(
            $"nearby title: player='{characterName}' raw='{rawTitle}' clean='{cleaned}' kind={kind} " +
            $"likelySong={SongTitleHeuristic.LooksLikeSong(rawTitle)} knownListener={_recentTitleCache.IsKnownSpotifyListener(characterName)} " +
            $"query='{_recentTitleCache.BuildSearchQuery(characterName, _passStartedAt)}'");
    }

    private void TracePassEnd(int tableLength)
    {
        foreach (var entry in _history.Entries)
        {
            if (entry.LastSeen != _previousPassStartedAt) continue;

            Diagnostics.Event(
                $"nearby gone: player='{entry.CharacterName}' lastTitle='{entry.RawTitle}' " +
                $"stillInObjectTable={_tracePresentPlayers.Contains(entry.CharacterName)} staysInHistory=True");
        }

        var counts = (_tracePassPlayers, _tracePassTitles, _history.Entries.Count);
        if (counts == _tracedPassCounts) return;
        _tracedPassCounts = counts;

        var wallMs = Stopwatch.GetElapsedTime(_tracePassStartTimestamp).TotalMilliseconds;
        var cpuMs = _tracePassCpuTicks * 1000.0 / Stopwatch.Frequency;
        Diagnostics.Event(
            $"nearby pass: table={tableLength} players={_tracePassPlayers} titles={_tracePassTitles} history={_history.Entries.Count} " +
            $"frames={_tracePassFrames} wallMs={wallMs:0.0} cpuMs={cpuMs:0.000}");
    }
}
