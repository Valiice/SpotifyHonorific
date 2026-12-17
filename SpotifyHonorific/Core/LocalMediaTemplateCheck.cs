using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace SpotifyHonorific.Core;

public static partial class LocalMediaTemplateCheck
{
    private const string SizeSuffix = ".size";

    private static readonly string[] FilledFields =
    [
        "Name", "Artists", "Artists.Name", "Album", "Album.Name", "Album.Artists", "Album.Artists.Name", "DurationMs", "ProgressMs", "TrackNumber",
    ];

    public static bool UsesCoverArt(string template)
        => template.Contains("Album.Images", StringComparison.Ordinal);

    public static string[] EmptyFields(string template)
        => ActivityPath().Matches(template)
            .Select(match => IndexerPattern().Replace(match.Groups[1].Value, string.Empty))
            .Select(path => path.EndsWith(SizeSuffix, StringComparison.Ordinal) ? path[..^SizeSuffix.Length] : path)
            .Where(path => !FilledFields.Contains(path, StringComparer.Ordinal) && !path.StartsWith("Album.Images", StringComparison.Ordinal))
            .Distinct()
            .ToArray();

    public static string? EmptyFieldsWarning(string template)
    {
        var fields = EmptyFields(template);
        return fields.Length == 0 ? null : $"uses {string.Join(", ", fields)}. Only Spotify account mode fills these, so they stay empty in this mode.";
    }

    [GeneratedRegex(@"\bActivity\.((?:\w+|\[[^\]]*\])(?:\.\w+|\[[^\]]*\])*)")]
    private static partial Regex ActivityPath();

    [GeneratedRegex(@"\[[^\]]*\]")]
    private static partial Regex IndexerPattern();
}
