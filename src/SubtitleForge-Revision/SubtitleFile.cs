using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace SubtitleForge;

public sealed record SubtitleImport(SubtitleData[] Cues, IReadOnlyList<string> Errors);

public static class SubtitleFile
{
    private static readonly Regex Timecode = new(@"^(?:(?<hour>[0-9]{1,6}):)?(?<min>[0-5]?[0-9]):(?<sec>[0-5][0-9])[,.](?<ms>[0-9]{3})$", RegexOptions.CultureInvariant);
    private static readonly Regex TimingLine = new(@"^\s*(\S+)\s*-->\s*(\S+)(?:\s+.*)?$", RegexOptions.CultureInvariant);

    public static SubtitleImport Parse(string text)
    {
        var lines = text.TrimStart('\uFEFF').ReplaceLineEndings("\n").Split('\n');
        List<SubtitleData> cues = [];
        List<string> errors = [];
        for (int first = 0; first < lines.Length;)
        {
            if (string.IsNullOrWhiteSpace(lines[first]))
            {
                first++;
                continue;
            }
            int end = first + 1;
            while (end < lines.Length && !string.IsNullOrWhiteSpace(lines[end]))
                end++;
            int timing = Regex.IsMatch(lines[first].Trim(), @"^\d+$") ? first + 1 : first;
            var match = timing < end ? TimingLine.Match(lines[timing]) : Match.Empty;
            if (!match.Success || !TryParseTime(match.Groups[1].Value, out var start) ||
                !TryParseTime(match.Groups[2].Value, out var stop) || start >= stop || timing + 1 >= end)
            {
                errors.Add($"第 {first + 1} 行附近的时间码或字幕内容无效");
            }
            else
            {
                cues.Add(new SubtitleData(Guid.NewGuid(), start, stop,
                    string.Join('\n', lines[(timing + 1)..end]).Trim(), ""));
            }
            first = end;
        }
        return new(cues.OrderBy(row => row.StartMs).ToArray(), errors);
    }

    public static bool TryParseTime(string text, out long milliseconds)
    {
        var match = Timecode.Match(text.Trim());
        milliseconds = 0;
        if (!match.Success)
            return false;
        long hours = match.Groups["hour"].Success ? long.Parse(match.Groups["hour"].Value, CultureInfo.InvariantCulture) : 0;
        long minutes = long.Parse(match.Groups["min"].Value, CultureInfo.InvariantCulture);
        long seconds = long.Parse(match.Groups["sec"].Value, CultureInfo.InvariantCulture);
        milliseconds = ((hours * 60 + minutes) * 60 + seconds) * 1000 +
            long.Parse(match.Groups["ms"].Value, CultureInfo.InvariantCulture);
        return true;
    }

    public static string FormatTime(long milliseconds, bool srt = false)
    {
        var hours = milliseconds / 3600000;
        var clock = $"{milliseconds / 60000 % 60:00}:{milliseconds / 1000 % 60:00}{(srt ? ',' : '.')}{milliseconds % 1000:000}";
        return srt || hours > 0 ? $"{hours:00}:{clock}" : clock;
    }

    public static List<string> Validate(IEnumerable<SubtitleData> cues, long durationMs) =>
        cues.Select((row, index) => (row, index))
            .Where(item => item.row.StartMs < 0 || item.row.EndMs <= item.row.StartMs ||
                (durationMs > 0 && item.row.EndMs > durationMs) || string.IsNullOrWhiteSpace(item.row.Original))
            .Select(item => $"第 {item.index + 1} 行的时间或原文需要修正").ToList();

    public static string Write(IEnumerable<SubtitleData> cues, bool bilingual)
    {
        var result = new StringBuilder();
        int index = 0;
        foreach (var cue in cues.OrderBy(row => row.StartMs))
        {
            result.AppendLine((++index).ToString(CultureInfo.InvariantCulture));
            result.AppendLine($"{FormatTime(cue.StartMs, true)} --> {FormatTime(cue.EndMs, true)}");
            result.AppendLine(CleanLines(cue.Original));
            if (bilingual && !string.IsNullOrWhiteSpace(cue.Translation))
                result.AppendLine(CleanLines(cue.Translation));
            result.AppendLine();
        }
        return result.ToString();
    }

    private static string CleanLines(string text) => string.Join(Environment.NewLine,
        text.ReplaceLineEndings("\n").Split('\n').Where(line => !string.IsNullOrWhiteSpace(line)));
}
