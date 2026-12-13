using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Plugin.Services;
using SpotifyHonorific.Core;
using SpotifyHonorific.Utils;
using System;
using System.Collections.Generic;

namespace SpotifyHonorific.Windows;

// The Nearby Listening UI content, shared between the standalone window
// (/spotifyhonorific nearby) and the Nearby tab in the config window so
// both render the same list with the same filter state.
public class NearbyListeningView
{
    private const ushort SEARCH_MAX_LENGTH = 100;

    private const double StaleRefreshSeconds = 5;

    // A scan runs every three seconds, so a row older than this was missed by several scans: the player left or cleared their title.
    private const double StaleSeconds = 10;

    private readonly NearbyTitleWatcher _nearbyTitleWatcher;
    private readonly RecentTitleCache _recentTitleCache;
    private readonly TrackQueueService _trackQueueService;
    private readonly IChatGui _chatGui;
    private readonly List<Row> _rows = [];
    private string _searchFilter = string.Empty;
    private bool _onlyShowLikelySongs = true;
    private bool _rowsStale = true;
    private double _rowsBuiltAt;
    private int _rowsBuiltForPass = -1;
    private string _lastRowsTrace = string.Empty;

    private readonly record struct Row(string CharacterName, string Title, bool IsStale, string LastSeen);

    public NearbyListeningView(NearbyTitleWatcher nearbyTitleWatcher, RecentTitleCache recentTitleCache, TrackQueueService trackQueueService, IChatGui chatGui)
    {
        _nearbyTitleWatcher = nearbyTitleWatcher;
        _recentTitleCache = recentTitleCache;
        _trackQueueService = trackQueueService;
        _chatGui = chatGui;
    }

    public void Draw()
    {
        _rowsStale |= ImGui.InputTextWithHint("##nearbySearch", "Search by song title...", ref _searchFilter, SEARCH_MAX_LENGTH);
        _rowsStale |= ImGui.Checkbox("Only show likely song titles", ref _onlyShowLikelySongs);
        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip("Best-effort guess based on music symbols (♪) or a \"Track - Artist\" pattern in the title. Not reliable, Honorific titles are free text with no way to tell what set them.");
        }

        // Most titles cycle between track and artist phases; a queue attempt
        // before both have been observed can only search with half the info.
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

        foreach (var row in _rows)
        {
            DrawRow(row);
        }
    }

    private void DrawRow(Row row)
    {
        using var id = ImRaii.PushId(row.CharacterName);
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
        if (ImGui.Button("Queue"))
        {
            QueueForCharacter(row.CharacterName);
        }
        if (ImGui.IsItemHovered())
        {
            var query = _recentTitleCache.BuildSearchQuery(row.CharacterName, DateTime.Now);
            ImGui.SetTooltip(query != null
                ? $"Spotify will search for: {query}"
                : "Nothing usable seen yet, wait a few seconds for their title to cycle.");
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

        var now = DateTime.Now;
        foreach (var entry in _nearbyTitleWatcher.History)
        {
            // A cycling title shows the track, the artist or a filler in turn. The remembered song reads the same in every phase.
            var song = _recentTitleCache.DescribeSong(entry.CharacterName, now) ?? entry.LastSong;
            if (!MatchesFilters(entry, song)) continue;

            _rows.Add(new Row(
                entry.CharacterName,
                song ?? entry.RawTitle,
                (now - entry.LastSeen).TotalSeconds > StaleSeconds,
                entry.LastSeen.ToString("T")));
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

    private bool MatchesFilters(NearbyPlayerEntry entry, string? song)
    {
        var likelySong = !_onlyShowLikelySongs
            || SongTitleHeuristic.LooksLikeSong(entry.RawTitle)
            || _recentTitleCache.IsKnownSpotifyListener(entry.CharacterName);

        return likelySong
            && (string.IsNullOrEmpty(_searchFilter)
                || entry.RawTitle.Contains(_searchFilter, StringComparison.OrdinalIgnoreCase)
                || (song?.Contains(_searchFilter, StringComparison.OrdinalIgnoreCase) ?? false));
    }

    private void QueueForCharacter(string characterName)
    {
        var now = DateTime.Now;
        var query = _recentTitleCache.BuildSearchQuery(characterName, now);
        Diagnostics.Event($"nearby queue: player='{characterName}' query='{query}' samples='{string.Join(" | ", _recentTitleCache.GetFreshSamples(characterName, now))}'");
        if (query == null)
        {
            _chatGui.Print("SpotifyHonorific: Haven't seen their song info yet, wait a few seconds and try again.");
            return;
        }

        _ = _trackQueueService.QueueTrackFromTitleAsync(query, _recentTitleCache.GetFreshSamples(characterName, now));
    }
}
