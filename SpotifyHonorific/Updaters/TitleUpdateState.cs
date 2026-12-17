using System;

namespace SpotifyHonorific.Updaters;

internal sealed class TitleUpdateState
{
    public Action? UpdateAction { get; set; }
    public string? LastSentJson { get; set; }

    public void Clear()
    {
        UpdateAction = null;
        LastSentJson = null;
    }

    public void ForceResend()
    {
        LastSentJson = null;
    }

    public bool ShouldSend(string serializedData) => serializedData != LastSentJson;
}
