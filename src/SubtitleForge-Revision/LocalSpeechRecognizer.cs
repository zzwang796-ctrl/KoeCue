using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;

namespace SubtitleForge;

internal static class LocalSpeechRecognizer
{
    internal static async Task<SubtitleData[]> RecognizeAsync(
        string video, long durationMs, Action<TimeSpan> reportProgress, CancellationToken token,
        (long StartMs, long EndMs)? clip = null)
    {
        var directory = Path.Combine(AppContext.BaseDirectory, "SpeechRuntime");
        var python = Path.Combine(directory, "python.exe");
        var script = Path.Combine(directory, "recognize.py");
        var model = Path.Combine(AppContext.BaseDirectory, "Models", "faster-whisper-small");
        if (!File.Exists(python) || !File.Exists(script) || !File.Exists(Path.Combine(model, "model.bin")))
            throw new FileNotFoundException("语音识别需要 SpeechRuntime 和 Models 文件夹。请从完整的发行文件夹启动程序。");

        var start = new ProcessStartInfo(python)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var argument in new[] { "-B", "-u", script, video, model })
            start.ArgumentList.Add(argument);
        if (clip is { } range)
        {
            start.ArgumentList.Add(range.StartMs.ToString(CultureInfo.InvariantCulture));
            start.ArgumentList.Add(range.EndMs.ToString(CultureInfo.InvariantCulture));
        }
        start.Environment["HF_HUB_OFFLINE"] = "1";
        token.ThrowIfCancellationRequested();
        using var process = Process.Start(start) ?? throw new IOException("无法启动语音识别进程。");
        using var cancel = token.Register(() =>
        {
            try { process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
        });
        var errors = process.StandardError.ReadToEndAsync();
        var cues = new List<SubtitleData>();
        try
        {
            while (await process.StandardOutput.ReadLineAsync(token) is { } line)
            {
                using var json = JsonDocument.Parse(line);
                var segment = json.RootElement;
                long startMs = segment.GetProperty("startMs").GetInt64();
                long endMs = segment.GetProperty("endMs").GetInt64();
                if (durationMs > 0)
                    endMs = Math.Min(endMs, durationMs);
                if (clip is { } bounds)
                {
                    startMs = Math.Max(startMs, bounds.StartMs);
                    endMs = Math.Min(endMs, bounds.EndMs);
                }
                var original = segment.GetProperty("text").GetString();
                if (startMs >= 0 && endMs > startMs && !string.IsNullOrWhiteSpace(original))
                {
                    bool needsReview = segment.TryGetProperty("needsReview", out var review) && review.ValueKind == JsonValueKind.True;
                    cues.Add(new SubtitleData(Guid.NewGuid(), startMs, endMs, original, "")
                    {
                        RecognitionReview = needsReview ? "识别把握较低，建议回听" : null
                    });
                    reportProgress(TimeSpan.FromMilliseconds(endMs));
                }
            }
            await process.WaitForExitAsync(token);
            var diagnostic = await errors;
            token.ThrowIfCancellationRequested();
            if (process.ExitCode != 0)
                throw new IOException(string.IsNullOrWhiteSpace(diagnostic)
                    ? "语音识别未完成。"
                    : diagnostic.Trim().Split('\n')[^1]);
            return cues.ToArray();
        }
        finally
        {
            if (!process.HasExited)
            {
                try { process.Kill(entireProcessTree: true); }
                catch (InvalidOperationException) { }
                catch (System.ComponentModel.Win32Exception) { }
                await process.WaitForExitAsync();
            }
            await errors;
        }
    }
}
