using Scriban;
using SpotifyHonorific.Activities;
using SpotifyHonorific.Core;
using SpotifyHonorific.Utils;
using System.Collections.Generic;
using System.Numerics;

namespace SpotifyHonorific.Configuration;

public static class ConfigValidator
{
    private const int LongTemplateLength = 100;

    private static readonly string LongTemplateHint =
        $"doesn't use the 'truncate' filter. A title over {TitleRenderingService.MAX_TITLE_LENGTH} characters is cut short at the end.";

    public static bool Validate(Config config, out List<string> errors)
    {
        errors = [];

        if (config.Enabled && !config.UsesLocalMedia && !config.HasSpotifyLogin)
        {
            errors.Add("Spotify authentication required when plugin is enabled. Please authenticate with Spotify in the config.");
        }

        if (config.Enabled && !config.UsesLocalMedia && string.IsNullOrWhiteSpace(config.SpotifyClientId))
        {
            errors.Add("Spotify Client ID is required. Please set up your Spotify app credentials.");
        }

        foreach (var activityConfig in config.ActivityConfigs)
        {
            ValidateActivityConfig(activityConfig, errors);
        }

        ValidateLocalMediaFields(config, errors);

        return errors.Count == 0;
    }

    private static void ValidateLocalMediaFields(Config config, List<string> errors)
    {
        if (!config.UsesLocalMedia) return;
        var active = config.ActiveConfig();
        if (active == null) return;

        var warning = LocalMediaTemplateCheck.EmptyFieldsWarning(active.TitleTemplate);
        if (warning != null) errors.Add($"'{active.DisplayName()}': {warning}");
    }

    private static void ValidateActivityConfig(ActivityConfig config, List<string> errors)
    {
        var prefix = $"'{config.DisplayName()}'";

        ValidateTitleTemplate(config, prefix, errors);
        if (LocalMediaTemplateCheck.UsesCoverArt(config.TitleTemplate))
        {
            errors.Add($"{prefix}: Cover art (Activity.Album.Images) is a web link. Titles only show text, so leave it out.");
        }
        ValidateColors(config, prefix, errors);
    }

    private static void ValidateTitleTemplate(ActivityConfig config, string prefix, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(config.TitleTemplate))
        {
            errors.Add($"{prefix}: Title template is empty.");
            return;
        }

        var titleTemplate = Template.Parse(config.TitleTemplate);
        if (titleTemplate.HasErrors)
        {
            var templateErrors = TemplateHelper.GetTemplateErrors(titleTemplate);
            errors.Add($"{prefix}: Invalid title template syntax - {templateErrors}");
            return;
        }

        var hasTruncate = config.TitleTemplate.Contains("truncate", System.StringComparison.OrdinalIgnoreCase);
        if (!hasTruncate && config.TitleTemplate.Length > LongTemplateLength)
        {
            errors.Add($"{prefix}: Title template is very long ({config.TitleTemplate.Length} chars) and {LongTemplateHint}");
        }
    }

    private static void ValidateColors(ActivityConfig config, string prefix, List<string> errors)
    {
        if (config.Color.HasValue && !IsValidNormalizedRgb(config.Color.Value))
        {
            errors.Add($"{prefix}: Color values must be between 0 and 1 (RGB normalized).");
        }

        if (config.Glow.HasValue && !IsValidNormalizedRgb(config.Glow.Value))
        {
            errors.Add($"{prefix}: Glow values must be between 0 and 1 (RGB normalized).");
        }
    }

    private static bool IsValidNormalizedRgb(Vector3 color)
        => color.X >= 0 && color.X <= 1 &&
           color.Y >= 0 && color.Y <= 1 &&
           color.Z >= 0 && color.Z <= 1;
}
