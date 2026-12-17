using Dalamud.Utility;
using SpotifyHonorific.Core;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace SpotifyHonorific.Updaters;

public partial class Updater
{
    private static readonly string PluginVersion =
        typeof(Updater).Assembly.GetName().Version?.ToString(3) ?? "unknown";

    private static readonly JsonSerializerOptions ReportJsonOptions = new()
    {
        WriteIndented = true,
        IncludeFields = true,
    };

    private double RequestsPerMinute(TimeSpan sessionDuration)
        => (_pollingService.ApiCallCount + _pollingService.ApiErrorCount)
            / Math.Max(sessionDuration.TotalMinutes, 1.0 / 60.0);

    public string GetPerformanceStats()
    {
        var now = DateTime.Now;
        var sessionDuration = now - _sessionStartTime;
        var rateLimitRemaining = _pollingService.RateLimitGate.Remaining(DateTime.UtcNow);
        var rateLimitedText = rateLimitRemaining > TimeSpan.Zero
            ? $"Yes ({rateLimitRemaining.TotalSeconds:0}s remaining)"
            : "No";
        var lastRetryAfterText = _pollingService.LastRetryAfter is { } retryAfter
            ? $"{retryAfter.TotalSeconds:0}s"
            : "never";
        var protectionText = _config.RateLimitProtection
            ? $"On (current interval: {_currentPollIntervalSeconds:0}s)"
            : "Off";

        return $"""
            === SpotifyHonorific Performance Stats ===
            Plugin version: {PluginVersion}
            Session Duration: {sessionDuration:hh\:mm\:ss}

            API Statistics:
            • Total API calls: {_pollingService.ApiCallCount}
            • API errors: {_pollingService.ApiErrorCount}
            • Requests per minute: {RequestsPerMinute(sessionDuration):F1}
            • Average response time: {_pollingService.AverageResponseTime:F0}ms
            • Token refreshes: {_pollingService.TokenRefreshCount}
            • Token rejections recovered: {_pollingService.AuthRecoveredCount}/{_pollingService.AuthRetryCount}

            Rate Limiting:
            • 429s this session: {_pollingService.RateLimit429Count}
            • Rate limited: {rateLimitedText}
            • Last Retry-After: {lastRetryAfterText}
            • Rate limit protection: {protectionText}

            Template Cache:
            • Cache hits: {_templateCache.CacheHits}
            • Cache misses: {_templateCache.CacheMisses}
            • Hit rate: {_templateCache.HitRate:F1}%
            • Cached templates: {_templateCache.CachedTemplateCount}

            Music:
            • Unique tracks this session: {_tracksPlayedThisSession.Count}
            • Currently playing: {(_isMusicPlaying ? "Yes" : "No")}
            • Player AFK: {(IsPlayerAfk ? "Yes" : "No")}
            • Paused for duty: {(IsPausedForDuty ? "Yes" : "No")}
            """;
    }

    public string GetDiagnosticReportJson()
    {
        var now = DateTime.Now;
        var sessionDuration = now - _sessionStartTime;

        var (authenticated, clientIdConfigured, lastAuthTime, configNode) = _config.WithLock(() =>
        {
            var node = JsonSerializer.SerializeToNode(_config, ReportJsonOptions)!.AsObject();
            node.Remove("SpotifyClientId");
            node.Remove("SpotifyRefreshToken");
            return (!_config.SpotifyRefreshToken.IsNullOrWhitespace(),
                    !_config.SpotifyClientId.IsNullOrWhitespace(),
                    _config.LastSpotifyAuthTime,
                    node);
        });

        var gate = _pollingService.RateLimitGate;
        var track = _playbackState.CurrentTrack;

        var report = new
        {
            meta = new
            {
                generatedAtLocal = now,
                generatedAtUtc = DateTime.UtcNow,
                pluginVersion = PluginVersion,
                dotnetRuntimeVersion = Environment.Version.ToString(),
                sessionStart = _sessionStartTime,
                sessionDurationSeconds = sessionDuration.TotalSeconds,
            },
            config = configNode,
            authentication = new
            {
                authenticated,
                clientIdConfigured,
                lastAuthTime,
                tokenAgeMinutes = (now - lastAuthTime).TotalMinutes,
            },
            api = new
            {
                totalCalls = _pollingService.ApiCallCount,
                errorCount = _pollingService.ApiErrorCount,
                requestsPerMinute = RequestsPerMinute(sessionDuration),
                averageResponseMs = _pollingService.AverageResponseTime,
                tokenRefreshCount = _pollingService.TokenRefreshCount,
                authRetryCount = _pollingService.AuthRetryCount,
                authRecoveredCount = _pollingService.AuthRecoveredCount,
                lastError = _pollingService.LastError,
                responseTimesMs = _pollingService.GetResponseTimeSnapshot(),
            },
            rateLimit = new
            {
                count429 = _pollingService.RateLimit429Count,
                lastRetryAfterSeconds = _pollingService.LastRetryAfter?.TotalSeconds,
                gateActive = gate.IsActive(DateTime.UtcNow),
                gateRemainingSeconds = gate.Remaining(DateTime.UtcNow).TotalSeconds,
                fallbackEscalationCount = gate.FallbackEscalationCount,
                protectionEnabled = _config.RateLimitProtection,
                currentPollIntervalSeconds = _currentPollIntervalSeconds,
            },
            templateCache = new
            {
                hits = _templateCache.CacheHits,
                misses = _templateCache.CacheMisses,
                hitRatePercent = _templateCache.HitRate,
                cachedTemplateCount = _templateCache.CachedTemplateCount,
            },
            nearby = BuildNearbySection(_nearbyTitleWatcher.History, _nearbyTitleWatcher.RecentTitleCache, DateTime.UtcNow, _config.Enabled),
            music = new
            {
                currentlyPlaying = _isMusicPlaying,
                uniqueTracksSession = _tracksPlayedThisSession.Count,
                currentTrackName = track?.Name,
                currentTrackArtists = track?.Artists.Select(a => a.Name).ToList(),
            },
            player = new
            {
                isAfk = IsPlayerAfk,
                isLoggedIn = _isLoggedIn,
                pausedForDuty = IsPausedForDuty,
                honorificMissing = HonorificMissing,
            },
            events = _pollingService.GetEventSnapshot(),
        };

        return JsonSerializer.Serialize(report, ReportJsonOptions);
    }

    // Character names must never leave the machine, so each becomes a stable per-report placeholder.
    internal static object BuildNearbySection(IReadOnlyList<NearbyPlayerEntry> history, RecentTitleCache cache, DateTime now, bool watcherEnabled)
    {
        var placeholders = new Dictionary<string, string>();

        string Anon(string name)
        {
            if (!placeholders.TryGetValue(name, out var alias))
            {
                alias = $"player{placeholders.Count + 1}";
                placeholders[name] = alias;
            }
            return alias;
        }

        return new
        {
            watcherEnabled,
            historyCount = history.Count,
            history = history
                .Select(e => new { player = Anon(e.CharacterName), title = e.RawTitle, lastSeen = e.LastSeen })
                .ToList(),
            titleCache = cache.GetDiagnosticSnapshot(now)
                .Select(s => new { player = Anon(s.CharacterName), knownSpotifyListener = s.KnownListener, freshSampleCount = s.FreshSampleCount })
                .ToList(),
        };
    }
}
