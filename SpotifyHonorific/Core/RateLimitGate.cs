using System;

namespace SpotifyHonorific.Core;

public sealed class RateLimitGate
{
    private static readonly TimeSpan MaxRetryAfter = TimeSpan.FromHours(24);
    private static readonly TimeSpan FallbackBasePause = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan FallbackMaxPause = TimeSpan.FromHours(1);
    private const int MaxFallbackShift = 7;

    private DateTime _pausedUntil = DateTime.MinValue;
    private int _consecutiveFallbacks;

    public int FallbackEscalationCount => _consecutiveFallbacks;

    public bool IsActive(DateTime now) => now < _pausedUntil;

    public TimeSpan Remaining(DateTime now) => IsActive(now) ? _pausedUntil - now : TimeSpan.Zero;

    // Spotify answers a probe made before Retry-After with another 429.
    public TimeSpan Activate(TimeSpan retryAfter, DateTime now)
    {
        TimeSpan pause;
        if (retryAfter > TimeSpan.Zero)
        {
            pause = retryAfter > MaxRetryAfter ? MaxRetryAfter : retryAfter;
        }
        else
        {
            var shift = Math.Min(_consecutiveFallbacks, MaxFallbackShift);
            pause = TimeSpan.FromTicks(FallbackBasePause.Ticks << shift);
            if (pause > FallbackMaxPause)
            {
                pause = FallbackMaxPause;
            }
            _consecutiveFallbacks++;
        }

        _pausedUntil = now + pause;
        return pause;
    }

    public void ResetEscalation() => _consecutiveFallbacks = 0;
}
