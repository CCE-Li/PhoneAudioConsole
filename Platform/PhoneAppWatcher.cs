using System.Text.RegularExpressions;
using SonicRoute.AndroidAudio;

namespace PhoneAudioConsole.Platform;

/// <summary>
/// Reads which phone apps are currently playing audio, by parsing <c>dumpsys media_session</c>.
/// Session blocks carry a <c>package=</c> line and a playback state line. Formats differ:
/// AOSP prints <c>state=PlaybackState {state=3(PLAYING), ...}</c>, some ROMs print
/// <c>state=PlaybackState {state=3, ...}</c>, vivo's Funtouch can print a bare <c>state=3,</c>
/// or <c>state=PLAYING(3)</c>, and newer Android builds print <c>PlaybackState {state=3, ...}</c>.
/// All forms are accepted.
/// </summary>
internal static class PhoneAppWatcher
{
    private static readonly Regex StateRegex = new(
        @"(?:PlaybackState\s*\{\s*)?state\s*=\s*(?:(?<n>\d+)|PLAYING\s*\(\s*3\s*\))", RegexOptions.Compiled);

    public static async Task<IReadOnlyList<string>> GetPlayingPackagesAsync(AdbClient adb, AndroidDevice device, CancellationToken token)
    {
        string text = await adb.RunAsync(token, "-s", device.Serial, "shell", "dumpsys", "media_session").ConfigureAwait(false);

        var playing = new HashSet<string>(StringComparer.Ordinal);
        // A session block begins with its `package=` line. States never carry across blocks, so
        // every package line resets `current`; this keeps a stale package from inheriting the
        // next session's PLAYING state when USB/volume/telecom sessions interleave.
        string? current = null;
        foreach (string raw in text.Split('\n'))
        {
            string line = raw.Trim();

            string? package = ParsePackage(line);
            if (package != null)
            {
                current = package;
                continue;
            }

            if (current != null && IsPlaying(line))
            {
                playing.Add(current);
            }
        }

        return playing.ToList();
    }

    private static string? ParsePackage(string line)
    {
        int index = line.IndexOf("package=", StringComparison.Ordinal);
        if (index < 0)
        {
            return null;
        }

        string rest = line[(index + "package=".Length)..];
        int end = rest.IndexOfAny([' ', '\t', ')', ',', '}', '/']);
        string package = (end < 0 ? rest : rest[..end]).Trim();
        return package.Length > 0 && package.Contains('.', StringComparison.Ordinal) ? package : null;
    }

    private static bool IsPlaying(string line)
    {
        if (!line.Contains("PlaybackState", StringComparison.Ordinal) && !line.StartsWith("state=", StringComparison.Ordinal))
        {
            return false;
        }

        foreach (Match match in StateRegex.Matches(line))
        {
            if (match.Groups["n"].Success && int.TryParse(match.Groups["n"].Value, out int state) && state == 3)
            {
                return true;
            }

            if (match.Value.Contains("PLAYING", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }
}
