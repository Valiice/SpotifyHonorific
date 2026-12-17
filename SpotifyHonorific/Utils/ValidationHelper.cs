using SpotifyHonorific.Activities;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace SpotifyHonorific.Utils;

public static class ValidationHelper
{
    public static bool IsValidNormalizedRgb(Vector3 color)
        => color.X >= 0 && color.X <= 1 &&
           color.Y >= 0 && color.Y <= 1 &&
           color.Z >= 0 && color.Z <= 1;

    public static ActivityConfig? FindActiveConfig(IReadOnlyList<ActivityConfig> configs, string? activeConfigId)
    {
        if (configs.Count == 0)
            return null;

        if (string.IsNullOrEmpty(activeConfigId))
            return configs[0];

        return configs.FirstOrDefault(c => c.Id == activeConfigId) ?? configs[0];
    }

    public static int FindActiveConfigIndex(IReadOnlyList<ActivityConfig> configs, string? activeConfigId)
    {
        if (configs.Count == 0 || string.IsNullOrEmpty(activeConfigId))
            return 0;

        for (var i = 0; i < configs.Count; i++)
        {
            if (configs[i].Id == activeConfigId)
                return i;
        }

        return 0;
    }

    public static bool ConfigExists(IReadOnlyList<ActivityConfig> configs, string? configId)
        => !string.IsNullOrEmpty(configId) && configs.Any(c => c.Id == configId);
}
