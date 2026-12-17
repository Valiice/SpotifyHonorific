using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace SpotifyHonorific.Core;

// Wine cannot pipe output from a Linux process, so a helper loop writes the MPRIS state to a file until "alive" goes stale.
// XL.Core's seccomp filter kills a command now and then, so a failed call falls back to the last good answer for a few seconds.
// Players are asked in parallel so a few hung ones cannot push a round past StaleAfter.
public sealed partial class LinuxMediaReader : IMediaReader
{
    // A new prefix maps Z: to /, but users can remove or move that drive, so Wine is asked where / is.
    private static readonly string? Root = WindowsPathOfRoot();
    private static readonly string? Shell = ToWindows("/bin/sh");
    // The helper finds gdbus through PATH; these are where distros put it, NixOS included.
    private static readonly string[] GdbusLocations = ["/usr/bin/gdbus", "/bin/gdbus", "/usr/local/bin/gdbus", "/run/current-system/sw/bin/gdbus"];
    private static readonly string? FlatpakInfo = ToWindows("/.flatpak-info");
    private const string MprisPrefix = "org.mpris.MediaPlayer2.";
    private const string DefaultFlatpakApp = "dev.goats.xivlauncher";
    private static readonly string? FlatpakInfoText = ReadFlatpakInfo();
    public static string FlatpakOverride { get; } = $"flatpak override --user --talk-name='{MprisPrefix}*' {FlatpakAppId(FlatpakInfoText)}";
    internal const string FlatpakBlockedText = "XIVLauncher can't see your music player yet.";
    private const string QuotedString = @"'(?:[^'\\]|\\.)*'|""(?:[^""\\]|\\.)*""";
    private static readonly TimeSpan StaleAfter = TimeSpan.FromSeconds(8);

    // The plugin touches alive on every read, so the helper scans once per plugin poll and idles when polls slow down.
    private const string HelperScript = """
        export LC_ALL=C.UTF-8
        unset LD_LIBRARY_PATH LD_PRELOAD
        dir="$1"
        names=
        fresh() { [ -f "$dir/alive" ] && [ $(( $(date +%s) - $(stat -c %Y "$dir/alive" 2>/dev/null || echo 0) )) -lt 10 ]; }
        while fresh; do
          list=$(gdbus call --session --timeout 2 --dest org.freedesktop.DBus --object-path /org/freedesktop/DBus --method org.freedesktop.DBus.ListNames) && names=$list
          players=$(echo "$names" | grep -o 'org\.mpris\.MediaPlayer2\.[A-Za-z0-9_.-]*')
          for name in $players; do
            gdbus call --session --timeout 2 --dest "$name" --object-path /org/mpris/MediaPlayer2 --method org.freedesktop.DBus.Properties.GetAll org.mpris.MediaPlayer2.Player > "$dir/new.$name" 2>/dev/null && mv -f "$dir/new.$name" "$dir/last.$name" &
          done
          wait
          now=$(date +%s)
          for name in $players; do
            [ -f "$dir/last.$name" ] && [ $(( now - $(stat -c %Y "$dir/last.$name" 2>/dev/null || echo 0) )) -lt 6 ] && echo "@@player $name" && cat "$dir/last.$name"
          done > "$dir/out.tmp" 2>/dev/null
          mv -f "$dir/out.tmp" "$dir/out"
          while fresh && [ ! "$dir/alive" -nt "$dir/out" ]; do sleep 1; done
        done
        rm -rf "$dir"
        """;

    private string _dir = string.Empty;
    private DateTimeOffset _startedAt;

    public static bool IsSupported => File.Exists(Shell) && GdbusLocations.Any(path => File.Exists(ToWindows(path)));

    // The running instance's grants are in this file; extra-args can name MPRIS while denying it, so only a policy line counts.
    public static bool FlatpakBlocksPlayers { get; } = BlocksPlayers(FlatpakInfoText);

    internal static bool BlocksPlayers(string? flatpakInfo) =>
        flatpakInfo != null
        && !Regex.IsMatch(flatpakInfo, @"^org\.mpris\.MediaPlayer2\.[^=\n]*=(?:talk|own)$", RegexOptions.Multiline)
        && !Regex.IsMatch(flatpakInfo, @"^sockets=.*\bsession-bus\b", RegexOptions.Multiline);

    internal static string FlatpakAppId(string? flatpakInfo) =>
        flatpakInfo != null && Regex.Match(flatpakInfo, @"^name=([\w.-]+)$", RegexOptions.Multiline) is { Success: true } match
            ? match.Groups[1].Value
            : DefaultFlatpakApp;

    private static string? ReadFlatpakInfo()
    {
        try
        {
            return File.Exists(FlatpakInfo) ? File.ReadAllText(FlatpakInfo!) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public string? UnavailableReason => FlatpakBlocksPlayers ? FlatpakBlockedText : null;

    public Task<MediaReadResult?> ReadAsync(Func<IReadOnlyList<MediaSession>, IEnumerable<int>> candidates, Func<MediaTrack, bool> accept)
    {
        var players = Read(DateTimeOffset.Now);
        if (players == null) return Task.FromResult<MediaReadResult?>(null);

        var sessions = players.Select(p => p.Session).ToList();
        var track = candidates(sessions).Where(i => i >= 0 && i < players.Count).Select(i => players[i].Track).FirstOrDefault(accept);
        return Task.FromResult<MediaReadResult?>(new MediaReadResult(sessions, track));
    }

    private IReadOnlyList<(MediaSession Session, MediaTrack Track)>? Read(DateTimeOffset now)
    {
        var alive = Path.Combine(_dir, "alive");
        var output = Path.Combine(_dir, "out");
        var writtenAt = File.Exists(output) ? new DateTimeOffset(File.GetLastWriteTimeUtc(output)) : (DateTimeOffset?)null;

        if (!File.Exists(alive) || now - (writtenAt ?? _startedAt) > StaleAfter)
        {
            StopHelper();
            StartHelper(now);
            return null;
        }

        File.SetLastWriteTimeUtc(alive, now.UtcDateTime);
        return writtenAt == null ? null : Parse(File.ReadAllText(output), writtenAt.Value);
    }

    private void StartHelper(DateTimeOffset now)
    {
        var unixDir = $"/tmp/spotifyhonorific-{Guid.NewGuid():N}";
        _dir = ToWindows(unixDir)!;
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, "helper.sh"), HelperScript.Replace("\r\n", "\n"));
        File.WriteAllText(Path.Combine(_dir, "alive"), string.Empty);
        _startedAt = now;
        using var _ = Process.Start(new ProcessStartInfo(Shell!, [$"{unixDir}/helper.sh", unixDir]) { UseShellExecute = false });
    }

    public void Dispose() => StopHelper();

    private static string? ToWindows(string unixPath) => Root == null ? null : Root + unixPath.TrimStart('/').Replace('/', '\\');

    private static string? WindowsPathOfRoot()
    {
        try
        {
            var path = wine_get_dos_file_name("/");
            if (path == IntPtr.Zero) return null;
            try
            {
                var root = Marshal.PtrToStringUni(path);
                return string.IsNullOrEmpty(root) ? null : root.TrimEnd('\\') + '\\';
            }
            finally
            {
                HeapFree(GetProcessHeap(), 0, path);
            }
        }
        catch (Exception e) when (e is EntryPointNotFoundException or DllNotFoundException)
        {
            return null;
        }
    }

    // Wine-only export; the result is allocated on the process heap.
    [DllImport("kernel32.dll")]
    private static extern IntPtr wine_get_dos_file_name([MarshalAs(UnmanagedType.LPUTF8Str)] string unixPath);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetProcessHeap();

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool HeapFree(IntPtr heap, uint flags, IntPtr memory);

    private void StopHelper()
    {
        if (_dir.Length == 0 || !Directory.Exists(_dir)) return;
        try
        {
            // XL.Core's Wine passes its seccomp filter on, which now and then kills a helper before it can clean up.
            Directory.Delete(_dir, recursive: true);
        }
        catch (Exception e)
        {
            Diagnostics.Error(e, "linux media stop");
        }
    }

    internal static List<(MediaSession Session, MediaTrack Track)> Parse(string output, DateTimeOffset now)
    {
        var players = new List<(MediaSession, MediaTrack)>();
        foreach (var block in output.Split("@@player ", StringSplitOptions.RemoveEmptyEntries))
        {
            var newline = block.IndexOf('\n');
            if (newline < 0) continue;
            var appId = block[..newline].Trim().Replace(MprisPrefix, string.Empty);
            var body = block[(newline + 1)..];

            var isPlaying = StringValue(body, "PlaybackStatus") == "Playing";
            var track = new MediaTrack(
                appId,
                StringValue(body, "xesam:title"),
                StringArray(body, "xesam:artist"),
                StringValue(body, "xesam:album"),
                Microseconds(NumberValue(body, "Position")),
                Microseconds(NumberValue(body, "mpris:length")),
                now,
                StringArray(body, "xesam:albumArtist"),
                (int)Math.Clamp(NumberValue(body, "xesam:trackNumber"), 0, int.MaxValue));
            players.Add((new MediaSession(appId, isPlaying), track));
        }
        return players;
    }

    private static string StringValue(string body, string key)
    {
        var match = Regex.Match(body, $"'{Regex.Escape(key)}': <({QuotedString})>");
        return match.Success ? Unquote(match.Groups[1].Value) : string.Empty;
    }

    private static List<string> StringArray(string body, string key)
    {
        var values = new List<string>();
        var match = Regex.Match(body, $@"'{Regex.Escape(key)}': <(?:@as )?\[((?:{QuotedString}|[^\]'""])*)\]>");
        if (!match.Success) return values;
        foreach (Match item in QuotedStringPattern().Matches(match.Groups[1].Value)) values.Add(Unquote(item.Value));
        return values;
    }

    private static TimeSpan Microseconds(long value)
        => TimeSpan.FromTicks(Math.Clamp(value, 0, TimeSpan.MaxValue.Ticks / TimeSpan.TicksPerMicrosecond) * TimeSpan.TicksPerMicrosecond);

    private static long NumberValue(string body, string key)
    {
        var match = Regex.Match(body, $@"'{Regex.Escape(key)}': <(?:\w+ |@\w+ )?(-?\d+)(?:\.\d+)?>");
        return match.Success && long.TryParse(match.Groups[1].Value, out var value) ? value : 0;
    }

    [GeneratedRegex(QuotedString)]
    private static partial Regex QuotedStringPattern();

    private static string Unquote(string quoted)
    {
        var text = new StringBuilder(quoted.Length);
        for (var i = 1; i < quoted.Length - 1; i++)
        {
            if (quoted[i] != '\\' || i + 1 >= quoted.Length - 1)
            {
                text.Append(quoted[i]);
                continue;
            }

            var escaped = quoted[++i];
            var digits = escaped switch { 'u' => 4, 'U' => 8, _ => 0 };
            if (digits > 0 && i + digits < quoted.Length - 1
                && int.TryParse(quoted.AsSpan(i + 1, digits), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var codePoint)
                && Rune.IsValid(codePoint))
            {
                text.Append(char.ConvertFromUtf32(codePoint));
                i += digits;
                continue;
            }
            text.Append(escaped switch { 'n' => '\n', 't' => '\t', 'r' => '\r', _ => escaped });
        }
        return text.ToString();
    }
}
