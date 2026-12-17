using Dalamud.Game.Command;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin.Services;
using SpotifyHonorific.Authentication;
using SpotifyHonorific.Core;
using SpotifyHonorific.Windows;
using SpotifyHonorific.Updaters;
using SpotifyHonorific.Activities;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SpotifyHonorific;

public sealed class Plugin : IDalamudPlugin
{
    [PluginService] internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
    [PluginService] internal static ICommandManager CommandManager { get; private set; } = null!;
    [PluginService] internal static IChatGui ChatGui { get; private set; } = null!;
    [PluginService] internal static IPluginLog PluginLog { get; private set; } = null!;
    [PluginService] internal static IFramework Framework { get; private set; } = null!;
    [PluginService] internal static IClientState ClientState { get; private set; } = null!;
    [PluginService] internal static IObjectTable ObjectTable { get; private set; } = null!;
    [PluginService] internal static INotificationManager NotificationManager { get; private set; } = null!;
    [PluginService] internal static IContextMenu ContextMenu { get; private set; } = null!;
    [PluginService] internal static ICondition Condition { get; private set; } = null!;
    [PluginService] internal static ITextureProvider TextureProvider { get; private set; } = null!;

    private const string CommandName = "/spotifyhonorific";
    private const string CommandHelpMessage = $"Use {CommandName} to open the settings window, {CommandName} nearby to see nearby players' titles, or {CommandName} stats to view performance statistics.";

    public Config Config { get; init; }

    public readonly WindowSystem WindowSystem = new("SpotifyHonorific");
    private ConfigWindow ConfigWindow { get; init; }
    private ChangelogWindow ChangelogWindow { get; init; }
    private NearbyListeningWindow NearbyListeningWindow { get; init; }
    private Updater Updater { get; init; }
    private PlaybackState PlaybackState { get; init; }
    private NearbyTitleWatcher NearbyTitleWatcher { get; init; }
    private RecentTitleCache RecentTitleCache { get; init; }
    private SpotifyPollingService SpotifyPollingService { get; init; }
    private HonorificTitleReader HonorificTitleReader { get; init; }
    private SpotifyAuthenticator SpotifyAuthenticator { get; init; }
    private TrackQueueService TrackQueueService { get; init; }
    private NearbyTrackContextMenu NearbyTrackContextMenu { get; init; }
    private DevBridge DevBridge { get; init; }

    public Plugin()
    {
        Config = PluginInterface.GetPluginConfig() as Config ?? new Config(ActivityConfig.GetDefaults());
        Config.Initialize(PluginInterface);
        Diagnostics.Start(Config.DebugTrace);

        PlaybackState = new PlaybackState();
        HonorificTitleReader = new HonorificTitleReader(PluginInterface, PluginLog);
        RecentTitleCache = new RecentTitleCache();
        NearbyTitleWatcher = new NearbyTitleWatcher(Framework, ObjectTable, HonorificTitleReader, RecentTitleCache);
        var chatNotifier = new ChatNotifier(ChatGui, Framework);
        SpotifyPollingService = new SpotifyPollingService(Config, PluginLog, chatNotifier);
        Updater = new(ChatGui, Config, Framework, PluginInterface, PluginLog, ClientState, ObjectTable, Condition, PlaybackState, NotificationManager, NearbyTitleWatcher, SpotifyPollingService);
        TrackQueueService = new TrackQueueService(SpotifyPollingService, PluginLog, chatNotifier);
        NearbyTrackContextMenu = new NearbyTrackContextMenu(ContextMenu, HonorificTitleReader, RecentTitleCache, TrackQueueService);
        SpotifyAuthenticator = new SpotifyAuthenticator(Config, PluginLog);
        var nearbyListeningView = new NearbyListeningView(NearbyTitleWatcher, RecentTitleCache, TrackQueueService);
        var current = typeof(Plugin).Assembly.GetName().Version ?? new Version();
        var all = LoadChangelog();
        // Dev builds keep the csproj version, so notes for the next release would otherwise be hidden.
        var releases = PluginInterface.IsDev ? all : Changelog.Shipped(all, current);
        var seenUpTo = releases.Select(r => r.Version).Append(current).Max()!;
        ChangelogWindow = new ChangelogWindow(releases, Config, () => MarkSeen(Config, seenUpTo));
        ConfigWindow = new ConfigWindow(Config, new(), Updater, SpotifyAuthenticator, SpotifyPollingService, PlaybackState, nearbyListeningView, ChatGui);
        NearbyListeningWindow = new NearbyListeningWindow(nearbyListeningView);

        WindowSystem.AddWindow(ConfigWindow);
        WindowSystem.AddWindow(NearbyListeningWindow);
        WindowSystem.AddWindow(ChangelogWindow);

        var unseen = Changelog.Unseen(releases, Config.LastSeenVersion, freshInstall: PluginInterface.Reason == PluginLoadReason.Installer);
        Diagnostics.Event($"changelog: last seen {Config.LastSeenVersion ?? "none"}, running {current}, {releases.Count} releases, {unseen.Count} unseen, load reason {PluginInterface.Reason}");
        if (unseen.Count > 0)
        {
            ChangelogWindow.Show(unseen);
        }
        else
        {
            MarkSeen(Config, seenUpTo);
        }

        CommandManager.AddHandler(CommandName, new CommandInfo(OnCommand)
        {
            HelpMessage = CommandHelpMessage
        });

        PluginInterface.UiBuilder.Draw += DrawUI;
        PluginInterface.UiBuilder.OpenConfigUi += ToggleConfigUI;
        PluginInterface.UiBuilder.OpenMainUi += ToggleConfigUI;

        DevBridge = new DevBridge(
            "SpotifyHonorific",
            DevState,
            new Dictionary<string, Action>
            {
                ["open"] = () => ConfigWindow.IsOpen = true,
                ["close"] = () => ConfigWindow.IsOpen = false,
                ["changelog"] = () => ChangelogWindow.Show([]),
                ["close-changelog"] = () => ChangelogWindow.IsOpen = false,
                ["discord-reset"] = () => Config.DiscordNoticeDismissed = false,
                ["trace-on"] = () => Diagnostics.Enabled = true,
                ["trace-off"] = () => Diagnostics.Enabled = false,
                ["source-account"] = () => { Config.SongSource = SongSource.SpotifyAccount; Config.Save(); },
                ["source-offline"] = () => { Config.SongSource = SongSource.LocalSpotify; Config.Save(); },
                ["ask-any-player"] = () => ConfigWindow.AskAnyPlayer(),
                ["source-any"] = () => { Config.SongSource = SongSource.LocalAnyPlayer; Config.Save(); },
                ["linux-beta-preview"] = () => ConfigWindow.PreviewLinuxBeta = !ConfigWindow.PreviewLinuxBeta,
            });
    }

    public void Dispose()
    {
        DevBridge.Dispose();
        PluginInterface.UiBuilder.Draw -= DrawUI;
        PluginInterface.UiBuilder.OpenConfigUi -= ToggleConfigUI;
        PluginInterface.UiBuilder.OpenMainUi -= ToggleConfigUI;

        WindowSystem.RemoveAllWindows();
        CommandManager.RemoveHandler(CommandName);
        NearbyTrackContextMenu.Dispose();
        SpotifyAuthenticator.Dispose();
        Updater.Dispose();
        NearbyTitleWatcher.Dispose();
        SpotifyPollingService.Dispose();
    }

    private void OnCommand(string command, string args)
    {
        var trimmedArgs = args.AsSpan().Trim();

        if (trimmedArgs.IsEmpty || trimmedArgs.Equals("config", StringComparison.OrdinalIgnoreCase))
        {
            ToggleConfigUI();
        }
        else if (trimmedArgs.Equals("nearby", StringComparison.OrdinalIgnoreCase))
        {
            NearbyListeningWindow.Toggle();
        }
        else if (trimmedArgs.Equals("stats", StringComparison.OrdinalIgnoreCase))
        {
            var stats = Updater.GetPerformanceStats();
            ChatGui.Print(stats);
        }
        else
        {
            ChatGui.Print(CommandHelpMessage);
        }
    }

    private object DevState() => new
    {
        windowOpen = ConfigWindow.IsOpen,
        changelogOpen = ChangelogWindow.IsOpen,
        lastSeen = Config.LastSeenVersion,
        discordDismissed = Config.DiscordNoticeDismissed,
        showHeaderLinks = Config.ShowHeaderLinks,
        trace = Diagnostics.Enabled,
        songSource = Config.SongSource.ToString(),
    };

    private static IReadOnlyList<Release> LoadChangelog()
    {
        using var stream = typeof(Plugin).Assembly.GetManifestResourceStream("CHANGELOG.md");
        if (stream is null)
        {
            return [];
        }

        using var reader = new StreamReader(stream);
        return Changelog.Parse(reader.ReadToEnd());
    }

    private static void MarkSeen(Config config, Version seen)
    {
        var version = seen.ToString();
        if (config.LastSeenVersion == version)
        {
            return;
        }

        config.LastSeenVersion = version;
        config.Save();
        Diagnostics.Event($"changelog seen up to {version}");
    }

    private void DrawUI() => WindowSystem.Draw();

    public void ToggleConfigUI() => ConfigWindow.Toggle();
}
