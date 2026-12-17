using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.Gui.ContextMenu;
using Dalamud.Plugin.Services;
using System;

namespace SpotifyHonorific.Core;

public sealed class NearbyTrackContextMenu : IDisposable
{
    private readonly IContextMenu _contextMenu;
    private readonly IHonorificTitleReader _titleReader;
    private readonly RecentTitleCache _recentTitleCache;
    private readonly TrackQueueService _trackQueueService;

    public NearbyTrackContextMenu(IContextMenu contextMenu, IHonorificTitleReader titleReader, RecentTitleCache recentTitleCache, TrackQueueService trackQueueService)
    {
        _contextMenu = contextMenu;
        _titleReader = titleReader;
        _recentTitleCache = recentTitleCache;
        _trackQueueService = trackQueueService;

        _contextMenu.OnMenuOpened += OnMenuOpened;
    }

    public void Dispose()
    {
        _contextMenu.OnMenuOpened -= OnMenuOpened;
    }

    private void OnMenuOpened(IMenuOpenedArgs args)
    {
        if (args.MenuType != ContextMenuType.Default || !_trackQueueService.CanQueue) return;
        if (args.Target is not MenuTargetDefault target) return;
        if (target.TargetObject is not IPlayerCharacter playerCharacter) return;

        if (!_titleReader.TryGetTitle(playerCharacter.ObjectIndex, DateTime.UtcNow, out var title)) return;

        var player = new NearbyPlayerId(playerCharacter.Name.TextValue, playerCharacter.HomeWorld.RowId);
        args.AddMenuItem(new MenuItem
        {
            Name = "Queue their track (SpotifyHonorific)",
            PrefixChar = 'S',
            OnClicked = _ => HandleQueueClicked(player, title)
        });
    }

    private void HandleQueueClicked(NearbyPlayerId player, string title)
        => _trackQueueService.QueueNearbySong(_recentTitleCache.BuildSearchQuery(player, DateTime.UtcNow, title));
}
