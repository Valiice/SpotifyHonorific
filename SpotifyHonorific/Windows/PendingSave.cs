namespace SpotifyHonorific.Windows;

internal sealed class PendingSave(Config config)
{
    public bool IsPending { get; private set; }

    public void Mark() => IsPending = true;

    public void Flush()
    {
        if (!IsPending) return;
        IsPending = false;
        config.Save();
    }
}
