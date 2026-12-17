using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Plugin.Services;
using SpotifyHonorific.Utils;
using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace SpotifyHonorific.Core;

public sealed class NearbyTitleWatcher : IDisposable
{
    private const double TickIntervalSeconds = 3.0;
    private static readonly TimeSpan ViewKeepAlive = TimeSpan.FromSeconds(1);
    private const int SlotsPerFrame = 25;
    // Players only ever occupy the character manager's slots; the rest of the table holds client-side objects.
    private const int CharacterSlots = 200;

    private readonly IFramework _framework;
    private readonly IObjectTable _objectTable;
    private readonly IHonorificTitleReader _titleReader;
    private readonly RecentTitleCache _recentTitleCache;
    private readonly NearbyTitleHistory _history = new();

    private bool _titleActive;
    private DateTime _viewedAt;
    private bool _subscribed;
    private double _timer;
    private int _cursor; // 0 means no pass in progress; otherwise the next slot to process
    private DateTime _passStartedAt;
    private DateTime _previousPassStartedAt;

    private readonly HashSet<NearbyPlayerId> _tracePresentPlayers = [];
    private long _tracePassStartTimestamp;
    private long _tracePassCpuTicks;
    private int _tracePassFrames;
    private int _tracePassPlayers;
    private int _tracePassTitles;
    private (int Players, int Titles, int History) _tracedPassCounts = (-1, -1, -1);

    public NearbyTitleWatcher(IFramework framework, IObjectTable objectTable, IHonorificTitleReader titleReader, RecentTitleCache recentTitleCache)
    {
        _framework = framework;
        _objectTable = objectTable;
        _titleReader = titleReader;
        _recentTitleCache = recentTitleCache;
    }

    internal Func<DateTime> UtcNow { get; init; } = () => DateTime.UtcNow;

    public IReadOnlyList<NearbyPlayerEntry> History => _history.Entries;

    public int CompletedPasses { get; private set; }

    internal RecentTitleCache RecentTitleCache => _recentTitleCache;

    internal IHonorificTitleReader TitleReader => _titleReader;

    // Runs while the own title is active, so right-click queueing has recent samples, and while the Nearby view is on screen.
    public void SetTitleActive(bool active)
    {
        if (active == _titleActive) return;
        _titleActive = active;
        UpdateSubscription();
    }

    public void KeepRunningWhileViewed()
    {
        _viewedAt = UtcNow();
        UpdateSubscription();
    }

    private void UpdateSubscription()
    {
        var wanted = _titleActive || UtcNow() - _viewedAt < ViewKeepAlive;
        if (wanted == _subscribed) return;
        _subscribed = wanted;
        if (wanted)
        {
            _framework.Update += OnFrameworkUpdate;
            return;
        }

        _framework.Update -= OnFrameworkUpdate;
        _cursor = 0;
    }

    private void OnFrameworkUpdate(IFramework framework)
    {
        Update(framework.UpdateDelta.TotalSeconds);
        if (!_titleActive) UpdateSubscription();
    }

    public void Dispose()
    {
        if (_subscribed) _framework.Update -= OnFrameworkUpdate;
        _subscribed = false;
    }

    internal void Update(double deltaSeconds)
    {
        _timer += deltaSeconds;
        if (_cursor == 0)
        {
            if (_timer < TickIntervalSeconds) return;
            _timer = 0;
            // Object index 0 is always the local player.
            _cursor = 1;
            _previousPassStartedAt = _passStartedAt;
            _passStartedAt = UtcNow();
            StartPassTrace();
        }

        var sliceStart = Stopwatch.GetTimestamp();
        var length = Math.Min(_objectTable.Length, CharacterSlots);
        var end = Math.Min(_cursor + SlotsPerFrame, length);
        for (var i = _cursor; i < end; i++)
        {
            if (_objectTable[i] is not IPlayerCharacter playerCharacter) continue;

            _tracePassPlayers++;
            var hasTitle = _titleReader.TryGetTitle(i, _passStartedAt, out var title);
            if (!hasTitle && !Diagnostics.Enabled) continue;

            var player = new NearbyPlayerId(playerCharacter.Name.TextValue, playerCharacter.HomeWorld.RowId);
            if (Diagnostics.Enabled) _tracePresentPlayers.Add(player);
            if (!hasTitle) continue;

            _tracePassTitles++;
            var changed = _history.Upsert(player, title, _passStartedAt);
            var entry = _history.Find(player)!;
            var cleaned = entry.CleanedTitle;
            _recentTitleCache.Record(player, cleaned, _passStartedAt);
            if (changed && SpotifyPlaceholderDetector.IsPlaceholder(cleaned)) entry.KnownSpotifyListener = true;
            if (changed) entry.LastSong = _recentTitleCache.DescribeSong(player, _passStartedAt) ?? entry.LastSong;
            if (changed && Diagnostics.Enabled) TraceTitle(entry, title, cleaned);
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

    private void TraceTitle(NearbyPlayerEntry entry, string rawTitle, string cleaned)
    {
        var kind = SpotifyPlaceholderDetector.IsPlaceholder(cleaned) ? "placeholder"
            : SpotifyPlaceholderDetector.IsNoInfoPhase(cleaned) ? "noinfo"
            : "text";
        Diagnostics.Event(
            $"nearby title: player={entry.Id.TraceAlias} raw='{rawTitle}' clean='{cleaned}' kind={kind} " +
            $"likelySong={SongTitleHeuristic.LooksLikeSong(rawTitle)} knownListener={entry.KnownSpotifyListener} " +
            $"query='{_recentTitleCache.BuildSearchQuery(entry.Id, _passStartedAt, rawTitle)?.Text}'");
    }

    private void TracePassEnd(int tableLength)
    {
        foreach (var entry in _history.Entries)
        {
            if (entry.LastSeen != _previousPassStartedAt) continue;

            Diagnostics.Event(
                $"nearby gone: player={entry.Id.TraceAlias} lastTitle='{entry.RawTitle}' " +
                $"stillInObjectTable={_tracePresentPlayers.Contains(entry.Id)} staysInHistory=True");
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
