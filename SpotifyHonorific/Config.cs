using Dalamud.Configuration;
using Dalamud.Plugin;
using Newtonsoft.Json;
using SpotifyHonorific.Activities;
using System;
using System.Collections.Generic;
using System.Runtime.Serialization;
using System.Threading;

namespace SpotifyHonorific;

[Serializable]
public class Config : IPluginConfiguration
{
    [field: NonSerialized]
    private Lock _syncLock = new();

    [field: NonSerialized]
    private IDalamudPluginInterface? _pluginInterface;

    public int Version { get; set; }
    public bool Enabled { get; set; } = true;

    // Bumped on every Save() so the Updater can detect config edits and rebuild
    // its cached title action. Runtime-only; never persisted.
    [JsonIgnore]
    public int Revision { get; private set; }

    // SpotifyClientId and SpotifyRefreshToken are secrets: they are persisted
    // in the Dalamud config file but MUST stay out of the diagnostic report.
    // Updater.GetDiagnosticReportJson removes them by property name; any new
    // secret added to this class must be added to that denylist too.
    public string SpotifyClientId { get; set; } = string.Empty;
    public string SpotifyRefreshToken { get; set; } = string.Empty;
    public DateTime LastSpotifyAuthTime { get; set; } = DateTime.MinValue;

    public bool EnableDebugLogging { get; set; }
    public bool DebugTrace { get; set; }
    public bool EnableNotifications { get; set; } = true;
    public bool IsHonorificSupporter { get; set; }

    // Auto-enabled by SpotifyPollingService the first time Spotify returns a
    // 429; polls less often to keep the user under Spotify's limits.
    public bool RateLimitProtection { get; set; }

    public bool PauseInDuties { get; set; }

    public SongSource SongSource { get; set; } = SongSource.SpotifyAccount;

    public bool AnyPlayerMusicOnly { get; set; }

    [JsonIgnore]
    public bool UsesLocalMedia => SongSource != SongSource.SpotifyAccount;

    [JsonIgnore]
    public bool HasSpotifyLogin => !string.IsNullOrWhiteSpace(SpotifyRefreshToken);

    public string? LastSeenVersion { get; set; }

    public bool DiscordNoticeDismissed { get; set; }

    public bool ShowHeaderLinks { get; set; } = true;

    public string ActiveConfigId { get; set; } = string.Empty;

    // Configs saved before ids existed name the active config instead. Read once on load, never written back.
    [JsonProperty("ActiveConfigName")]
    private string? LegacyActiveConfigName { get; set; }

    public bool ShouldSerializeLegacyActiveConfigName() => false;

    public List<ActivityConfig> ActivityConfigs { get; set; } = [];

    public Config() { }

    public Config(List<ActivityConfig> activityConfigs)
    {
        ActivityConfigs = activityConfigs;
    }

    [OnDeserialized]
    private void OnDeserialized(StreamingContext context)
    {
        _syncLock = new Lock();
        MigrateLegacyActiveConfigName();
    }

    private void MigrateLegacyActiveConfigName()
    {
        if (string.IsNullOrEmpty(ActiveConfigId) && !string.IsNullOrEmpty(LegacyActiveConfigName))
        {
            ActiveConfigId = ActivityConfigs.Find(c => c.Name == LegacyActiveConfigName)?.Id ?? string.Empty;
        }
        LegacyActiveConfigName = null;
    }

    public void Initialize(IDalamudPluginInterface pluginInterface)
    {
        _pluginInterface = pluginInterface;
        var activeConfigId = ActiveConfigId;
        KeepActiveConfigValid();
        if (ActiveConfigId != activeConfigId) Save();
    }

    public void Save()
    {
        lock (_syncLock)
        {
            Revision++;
            SaveWithoutRevisionBump();
        }
    }

    public void SaveWithoutRevisionBump()
    {
        lock (_syncLock)
        {
            var interfaceToUse = _pluginInterface ?? Plugin.PluginInterface;
            interfaceToUse.SavePluginConfig(this);
        }
    }

    public void AddConfigs(IEnumerable<ActivityConfig> configs)
    {
        lock (_syncLock)
        {
            ActivityConfigs.AddRange(configs);
            KeepActiveConfigValid();
        }
    }

    public void RemoveConfig(ActivityConfig config)
    {
        lock (_syncLock)
        {
            ActivityConfigs.Remove(config);
            KeepActiveConfigValid();
        }
    }

    public void RemoveAllConfigs()
    {
        lock (_syncLock)
        {
            ActivityConfigs.Clear();
            KeepActiveConfigValid();
        }
    }

    public void ReplaceConfig(ActivityConfig current, ActivityConfig replacement)
    {
        lock (_syncLock)
        {
            var index = ActivityConfigs.IndexOf(current);
            if (index < 0) return;
            ActivityConfigs[index] = replacement;
            KeepActiveConfigValid();
        }
    }

    public void SwapConfigs(int indexA, int indexB)
    {
        lock (_syncLock)
        {
            (ActivityConfigs[indexA], ActivityConfigs[indexB]) = (ActivityConfigs[indexB], ActivityConfigs[indexA]);
        }
    }

    public int ActiveConfigIndex()
    {
        for (var i = 0; i < ActivityConfigs.Count; i++)
        {
            if (ActivityConfigs[i].Id == ActiveConfigId) return i;
        }

        return 0;
    }

    public ActivityConfig? ActiveConfig() => ActivityConfigs.Count == 0 ? null : ActivityConfigs[ActiveConfigIndex()];

    private void KeepActiveConfigValid() => ActiveConfigId = ActiveConfig()?.Id ?? string.Empty;

    public T WithLock<T>(Func<T> action)
    {
        lock (_syncLock)
        {
            return action();
        }
    }

    public void WithLock(Action action)
    {
        lock (_syncLock)
        {
            action();
        }
    }
}