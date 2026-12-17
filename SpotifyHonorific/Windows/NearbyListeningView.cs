using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using SpotifyHonorific.Core;
using System;
using System.Collections.Generic;

namespace SpotifyHonorific.Windows;

public class NearbyListeningView
{
    private const ushort SEARCH_MAX_LENGTH = 100;

    private const double StaleRefreshSeconds = 5;
    private const string NothingSeenYetTooltip = "Nothing usable seen yet, wait a few seconds for their title to cycle.";

    private readonly NearbyTitleWatcher _nearbyTitleWatcher;
    private readonly RecentTitleCache _recentTitleCache;
    private readonly TrackQueueService _trackQueueService;
    private readonly List<Row> _rows = [];
    private string _searchFilter = string.Empty;
    private bool _onlyShowLikelySongs = true;
    private bool _rowsStale = true;
    private double _rowsBuiltAt;
    private int _rowsBuiltForPass = -1;
    private string _lastRowsTrace = string.Empty;

    private readonly record struct Row(string CharacterName, string Title, bool IsStale, string LastSeen, SongQuery? Query, string QueueTooltip);

    public NearbyListeningView(NearbyTitleWatcher nearbyTitleWatcher, RecentTitleCache recentTitleCache, TrackQueueService trackQueueService)
    {
        _nearbyTitleWatcher = nearbyTitleWatcher;
        _recentTitleCache = recentTitleCache;
        _trackQueueService = trackQueueService;
    }

    public void Draw()
    {
        _nearbyTitleWatcher.KeepRunningWhileViewed();
        _rowsStale |= ImGui.InputTextWithHint("##nearbySearch", "Search by song title...", ref _searchFilter, SEARCH_MAX_LENGTH);
        _rowsStale |= ImGui.Checkbox("Only show likely song titles", ref _onlyShowLikelySongs);
        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip("Best-effort guess based on music symbols (♪) or a \"Track - Artist\" pattern in the title. Not reliable, Honorific titles are free text with no way to tell what set them.");
        }

        using (ImRaii.TextWrapPos(0))
        {
            ImGui.TextDisabled("Tip: song matching needs to see both the track and artist in a player's cycling title. Wait a few seconds after someone appears before queueing for the best result.");
        }

        RefreshRowsIfDue();

        if (_rows.Count == 0)
        {
            ImGui.TextColored(Theme.Muted, _nearbyTitleWatcher.History.Count == 0
                ? "No nearby Honorific titles seen yet."
                : "No titles match your filters.");
            return;
        }

        using var table = ImRaii.Table("nearbyListeningTable", 4, ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.RowBg);
        if (!table) return;

        ImGui.TableSetupColumn("Player", ImGuiTableColumnFlags.WidthFixed);
        ImGui.TableSetupColumn("Title", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("Last Seen", ImGuiTableColumnFlags.WidthFixed);
        ImGui.TableSetupColumn("", ImGuiTableColumnFlags.WidthFixed);
        ImGui.TableHeadersRow();

        for (var i = 0; i < _rows.Count; i++)
        {
            DrawRow(i, _rows[i]);
        }
    }

    private void DrawRow(int index, Row row)
    {
        using var id = ImRaii.PushId(index);
        ImGui.TableNextRow();
        using (ImRaii.PushColor(ImGuiCol.Text, Theme.Muted, row.IsStale))
        {
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(row.CharacterName);
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(row.Title);
            if (ImGui.IsItemHovered())
            {
                ImGui.SetTooltip(row.Title);
            }
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(row.LastSeen);
        }
        ImGui.TableNextColumn();
        var canQueue = _trackQueueService.CanQueue;
        using (ImRaii.Disabled(!canQueue))
        {
            if (ImGui.Button("Queue"))
            {
                _trackQueueService.QueueNearbySong(row.Query);
            }
        }
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            ImGui.SetTooltip(canQueue ? row.QueueTooltip : TrackQueueService.NeedsLoginText);
        }
    }

    private void RefreshRowsIfDue()
    {
        var time = ImGui.GetTime();
        var pass = _nearbyTitleWatcher.CompletedPasses;
        if (!_rowsStale && pass == _rowsBuiltForPass && time - _rowsBuiltAt < StaleRefreshSeconds) return;

        _rowsStale = false;
        _rowsBuiltAt = time;
        _rowsBuiltForPass = pass;
        _rows.Clear();

        var now = DateTime.UtcNow;
        foreach (var entry in _nearbyTitleWatcher.History)
        {
            var player = entry.Id;
            var song = _recentTitleCache.DescribeSong(player, now) ?? entry.LastSong;
            var knownListener = _recentTitleCache.IsKnownSpotifyListener(player);
            if (!NearbyRowFilter.Matches(entry.RawTitle, song, knownListener, _onlyShowLikelySongs, _searchFilter)) continue;

            var query = _recentTitleCache.BuildSearchQuery(player, now, entry.LastSong ?? entry.RawTitle);
            _rows.Add(new Row(
                entry.CharacterName,
                song ?? entry.RawTitle,
                NearbyRowFilter.IsStale(entry.LastSeen, now),
                entry.LastSeen.ToLocalTime().ToString("T"),
                query,
                query != null ? $"Spotify will search for: {query.Text}" : NothingSeenYetTooltip));
        }

        if (Diagnostics.Enabled) TraceRows();
    }

    private void TraceRows()
    {
        var shown = new System.Text.StringBuilder();
        foreach (var row in _rows)
        {
            shown.Append($" | {row.CharacterName}='{row.Title}'");
        }

        Diagnostics.Changed(ref _lastRowsTrace,
            $"nearby view: rows={_rows.Count} history={_nearbyTitleWatcher.History.Count} filter='{_searchFilter}' onlySongs={_onlyShowLikelySongs}{shown}");
    }
}
