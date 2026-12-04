using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;

namespace SubtitleForge;

internal static class LocalSpeechRecognizer
{
    private const int CudaUnavailableExitCode = 3;
    internal const string WhisperModelFolder = "faster-whisper-small";
    internal const string QwenModelFolder = "Qwen3-ASR-1.7B";

    internal static string? MissingQwenComponent()
    {
        var root = AppContext.BaseDirectory;
        foreach (var path in new[]
        {
            $"Models/{QwenModelFolder}/model-00001-of-00002.safetensors",
            $"Models/{QwenModelFolder}/model-00002-of-00002.safetensors",
            "Models/Qwen3-ForcedAligner-0.6B/model.safetensors",
            "SpeechRuntime/QwenPackages/qwen_asr/__init__.py",
            "SpeechRuntime/QwenPackages/torch/__init__.py"
        })
            if (!File.Exists(Path.Combine(root, path)))
                return path;
        return null;
    }

    internal static async Task<SubtitleData[]> RecognizeAsync(
        string video, long durationMs, Action<TimeSpan> reportProgress, CancellationToken token,
        (long StartMs, long EndMs)? clip = null, string device = "auto", Action<string>? reportDevice = null,
        string recognizer = "whisper")
    {
        token.ThrowIfCancellationRequested();
        bool useQwen = recognizer == "qwen";
        if (useQwen && MissingQwenComponent() is { } missing)
            throw new FileNotFoundException($"Qwen3-ASR 组件缺失：{missing}。请安装完整的 Qwen 模型和运行库。");
        bool useCuda = device != "cpu";
        reportDevice?.Invoke(useCuda ? "NVIDIA GPU（CUDA）" : "CPU");
        try
        {
            return await RunAsync(video, durationMs, reportProgress, token, clip, useCuda, useQwen);
        }
        catch (CudaUnavailableException error)
        {
            token.ThrowIfCancellationRequested();
            if (device == "cuda")
                throw new IOException($"{error.Message}。可在「设置 → 本地模型」选择 CPU，或检查 NVIDIA 驱动和 CUDA 运行库。");
            reportDevice?.Invoke($"CPU（GPU 不可用：{error.Message}）");
            return await RunAsync(video, durationMs, reportProgress, token, clip, false, useQwen);
        }
    }

    private static async Task<SubtitleData[]> RunAsync(
        string video, long durationMs, Action<TimeSpan> reportProgress, CancellationToken token,
        (long StartMs, long EndMs)? clip, bool useCuda, bool useQwen)
    {
        var directory = Path.Combine(AppContext.BaseDirectory, "SpeechRuntime");
        var python = Path.Combine(directory, "python.exe");
        var script = Path.Combine(directory, useQwen ? "recognize_qwen.py" : "recognize.py");
        var model = Path.Combine(AppContext.BaseDirectory, "Models", useQwen ? QwenModelFolder : WhisperModelFolder);
        if (!File.Exists(python) || !File.Exists(script) || (!useQwen && !File.Exists(Path.Combine(model, "model.bin"))))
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
        start.Environment["KOECUE_SPEECH_DEVICE"] = useCuda ? "cuda" : "cpu";
        var cudaRuntime = Path.Combine(directory, "CudaRuntime");
        if (useCuda && !useQwen && Directory.Exists(cudaRuntime))
            start.Environment["PATH"] = cudaRuntime + Path.PathSeparator + start.Environment["PATH"];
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
            {
                var message = string.IsNullOrWhiteSpace(diagnostic)
                    ? "语音识别未完成。"
                    : diagnostic.Trim().Split('\n')[^1];
                if (useCuda && process.ExitCode == CudaUnavailableExitCode)
                    throw new CudaUnavailableException(message);
                throw new IOException(message);
            }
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

    private sealed class CudaUnavailableException(string message) : IOException(message);
}
