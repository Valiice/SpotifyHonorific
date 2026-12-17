using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Services;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;

namespace SpotifyHonorific.Core;

public interface IHonorificTitleReader
{
    bool TryGetTitle(int objectIndex, DateTime utcNow, out string title);
}

public sealed class HonorificTitleReader : IHonorificTitleReader
{
    private const int IPC_FAILURE_BACKOFF_SECONDS = 60;

    private readonly ICallGateSubscriber<int, string> _getCharacterTitleSubscriber;
    private readonly IPluginLog _pluginLog;
    private readonly Dictionary<int, (string Json, string Title)> _lastParsedByIndex = new();
    private DateTime _ipcRetryAt = DateTime.MinValue;

    public HonorificTitleReader(IDalamudPluginInterface pluginInterface, IPluginLog pluginLog)
    {
        _getCharacterTitleSubscriber = pluginInterface.GetIpcSubscriber<int, string>("Honorific.GetCharacterTitle");
        _pluginLog = pluginLog;
    }

    public bool TryGetTitle(int objectIndex, DateTime utcNow, out string title)
    {
        title = string.Empty;

        if (utcNow < _ipcRetryAt) return false;

        string rawJson;
        try
        {
            rawJson = _getCharacterTitleSubscriber.InvokeFunc(objectIndex);
        }
        catch (Exception e)
        {
            _ipcRetryAt = utcNow.AddSeconds(IPC_FAILURE_BACKOFF_SECONDS);
            Diagnostics.Event($"honorific ipc failed for object {objectIndex}, backing off {IPC_FAILURE_BACKOFF_SECONDS}s: {e.Message}");
            _pluginLog.Debug($"Honorific.GetCharacterTitle IPC unavailable or failed, backing off for {IPC_FAILURE_BACKOFF_SECONDS}s: {e.Message}");
            return false;
        }

        if (string.IsNullOrWhiteSpace(rawJson)) return false;

        if (_lastParsedByIndex.TryGetValue(objectIndex, out var last) && last.Json == rawJson)
        {
            title = last.Title;
            return title.Length > 0;
        }

        var found = TryExtractCustomTitle(rawJson, out title);
        _lastParsedByIndex[objectIndex] = (rawJson, title);
        return found;
    }

    // Honorific returns its title-data JSON; IsOriginal:true marks a real in-game title, never a song.
    internal static bool TryExtractCustomTitle(string rawJson, out string title)
    {
        title = string.Empty;

        try
        {
            var data = JObject.Parse(rawJson);

            // A JSON null here is a non-null JValue, which ToObject<bool> would throw on.
            if (data["IsOriginal"]?.ToObject<bool?>() == true) return false;

            var extracted = data["Title"]?.ToString();
            if (string.IsNullOrWhiteSpace(extracted)) return false;

            title = extracted;
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
