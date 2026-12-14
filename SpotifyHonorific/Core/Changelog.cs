using System;
using System.Collections.Generic;
using System.Linq;

namespace SpotifyHonorific.Core;

public enum ChangeKind
{
    Note,
    New,
    Improved,
    Fixed,
}

public sealed record Change(ChangeKind Kind, string Text);

public sealed record Release(Version Version, string Label, string Date, string Summary, IReadOnlyList<Change> Changes);

public static class Changelog
{
    private const string ReleasePrefix = "## ";
    private const string ChangePrefix = "- ";

    public static IReadOnlyList<Release> Parse(string markdown)
    {
        var releases = new List<Release>();
        Version? version = null;
        string label = string.Empty, date = string.Empty, summary = string.Empty;
        var changes = new List<Change>();

        void Flush()
        {
            if (version is not null)
                releases.Add(new Release(version, label, date, summary, changes));
            changes = [];
            summary = string.Empty;
        }

        foreach (var raw in markdown.Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith(ReleasePrefix, StringComparison.Ordinal))
            {
                Flush();
                (version, label, date) = ParseHeading(line[ReleasePrefix.Length..]);
            }
            else if (version is null || line.Length == 0)
            {
                continue;
            }
            else if (line.StartsWith(ChangePrefix, StringComparison.Ordinal))
            {
                changes.Add(ParseChange(line[ChangePrefix.Length..]));
            }
            else
            {
                summary = summary.Length == 0 ? line : $"{summary} {line}";
            }
        }

        Flush();
        return releases;
    }

    public static IReadOnlyList<Release> Shipped(IReadOnlyList<Release> releases, Version current) =>
        releases.Where(r => r.Version <= Full(current)).ToList();

    public static IReadOnlyList<Release> Unseen(IReadOnlyList<Release> releases, string? lastSeen, bool freshInstall)
    {
        if (Version.TryParse(lastSeen, out var seen))
            return releases.Where(r => r.Version > Full(seen)).ToList();

        // A fresh install is not greeted with history; a player updating from before the changelog existed sees the newest release.
        return freshInstall || releases.Count == 0 ? [] : [releases.MaxBy(r => r.Version)!];
    }

    private static (Version Version, string Label, string Date) ParseHeading(string heading)
    {
        var open = heading.IndexOf('(');
        var label = (open < 0 ? heading : heading[..open]).Trim();
        var date = open < 0 ? string.Empty : heading[(open + 1)..].TrimEnd(')').Trim();
        var version = Version.TryParse(label.TrimStart('v'), out var parsed) ? Full(parsed) : new Version();
        return (version, label, date);
    }

    private static Version Full(Version v) => new(v.Major, v.Minor, Math.Max(v.Build, 0), Math.Max(v.Revision, 0));

    private static Change ParseChange(string text)
    {
        var colon = text.IndexOf(':');
        var kind = colon < 0 ? ChangeKind.Note : text[..colon].Trim().ToLowerInvariant() switch
        {
            "new" => ChangeKind.New,
            "improved" => ChangeKind.Improved,
            "fixed" => ChangeKind.Fixed,
            _ => ChangeKind.Note,
        };
        return kind == ChangeKind.Note ? new Change(kind, text) : new Change(kind, text[(colon + 1)..].Trim());
    }
}
