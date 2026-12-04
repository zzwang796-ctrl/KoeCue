using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using LLama;
using LLama.Abstractions;
using LLama.Common;
using LLama.Exceptions;
using LLama.Native;
using LLama.Sampling;

namespace SubtitleForge;

public sealed class LocalSubtitleTranslator : IDisposable
{
    public const string ModelFileName = "Hy-MT3-1.8B-Q4_K_M.gguf";
    internal const uint NaturalContextSize = 2048;
    internal const uint RevisionContextSize = 1536;
    private readonly uint _contextSize;

    private readonly LLamaWeights _weights;
    private readonly StatelessExecutor _executor;
    internal string DeviceStatus { get; }

    static LocalSubtitleTranslator()
    {
        var cudaBackend = Path.Combine(AppContext.BaseDirectory, "runtimes", "win-x64", "native", "cuda12");
        if (File.Exists(Path.Combine(cudaBackend, "ggml-cuda.dll")))
            NativeLibraryConfig.LLama.WithSelectingPolicy(new PackagedCudaPolicy());
    }

    public LocalSubtitleTranslator(string modelPath) : this(modelPath, RevisionContextSize)
    {
    }

    internal LocalSubtitleTranslator(string modelPath, uint contextSize) : this(modelPath, contextSize, null, "CPU")
    {
    }

    private LocalSubtitleTranslator(string modelPath, uint contextSize, string? cudaDevice, string deviceStatus)
    {
        _contextSize = contextSize;
        DeviceStatus = deviceStatus;
        var parameters = new ModelParams(modelPath)
        {
            ContextSize = _contextSize,
            Devices = cudaDevice is null ? [] : [cudaDevice],
            GpuLayerCount = cudaDevice is null ? 0 : int.MaxValue,
            NoKqvOffload = cudaDevice is null,
            OpOffload = cudaDevice is not null,
            Threads = Math.Clamp(Environment.ProcessorCount / 2, 1, 8)
        };
        _weights = LLamaWeights.LoadFromFile(parameters);
        try
        {
            _executor = new StatelessExecutor(_weights, parameters) { ApplyTemplate = true };
        }
        catch
        {
            _weights.Dispose();
            throw;
        }
    }

    internal static Task<LocalSubtitleTranslator> OpenAsync(
        string modelPath, uint contextSize, string device, CancellationToken token) => Task.Run(() =>
    {
        if (device == "cpu")
            return new LocalSubtitleTranslator(modelPath, contextSize);

        string reason = "未检测到可用的 NVIDIA CUDA 设备";
        for (nuint index = 0; index < NativeApi.ggml_backend_dev_count(); index++)
        {
            var name = Marshal.PtrToStringAnsi(NativeApi.ggml_backend_dev_name(NativeApi.ggml_backend_dev_get(index)));
            if (name is null || !name.StartsWith("CUDA", StringComparison.Ordinal))
                continue;

            token.ThrowIfCancellationRequested();
            try
            {
                return new LocalSubtitleTranslator(modelPath, contextSize, name, $"NVIDIA GPU（{name}）");
            }
            catch (RuntimeError error)
            {
                reason = $"CUDA 无法加载模型或推理上下文：{error.Message}";
                break;
            }
        }

        token.ThrowIfCancellationRequested();
        if (device == "cuda")
            throw new InvalidOperationException($"{reason}。请检查 NVIDIA 驱动、CUDA 运行库和显存，或在设置中选择 CPU。");
        return new LocalSubtitleTranslator(modelPath, contextSize, null, $"CPU（{reason}）");
    }, token);

    private sealed class PackagedCudaPolicy : INativeLibrarySelectingPolicy
    {
        public IEnumerable<INativeLibrary> Apply(NativeLibraryConfig.Description description, SystemInfo systemInfo,
            NativeLogConfig.LLamaLogCallback? logCallback)
        {
            // Reuse the app-local CUDA runtime installed for speech recognition.
            var runtime = Path.Combine(AppContext.BaseDirectory, "SpeechRuntime", "CudaRuntime");
            foreach (var file in new[] { "cudart64_12.dll", "cublasLt64_12.dll", "cublas64_12.dll" })
                NativeLibrary.TryLoad(Path.Combine(runtime, file), out _);
            return new DefaultNativeLibrarySelectingPolicy().Apply(
                description, systemInfo with { CudaMajorVersion = 12 }, logCallback);
        }
    }

    public async Task<string> TranslateAsync(string original, CancellationToken cancellationToken)
    {
        var source = original.Trim();
        var prompt = $"请将下面的日语字幕翻译成自然的简体中文。只输出译文，不要解释。\n\n{source}";
        return await InferAsync(prompt, Math.Clamp(source.Length * 2, 64, 320), cancellationToken).ConfigureAwait(false);
    }

    public async Task<string[]> ReviseAsync(string[] originals, string before, string after, CancellationToken token)
    {
        var numbered = NumberLines(originals);
        var prompt = "根据前后对白，将待译的日语字幕翻译成自然的简体中文。遇到跨行的同一句话，连起来理解，再分配译文。" +
            "上下文仅供参考。只输出待译各行的编号和译文，每个编号恰好出现一次，行首编号格式为「1. 译文」。" +
            $"\n前文：{before.ReplaceLineEndings(" ")}\n后文：{after.ReplaceLineEndings(" ")}\n\n待译：\n{numbered}";
        var outputTokens = Math.Max(64, CountTokens(numbered) * 2);
        CheckRevisionBudget(prompt, outputTokens);

        var output = await InferAsync(prompt, outputTokens, token).ConfigureAwait(false);
        return ParseNumbered(output, originals.Length);
    }

    internal async Task<string[]> ReviseNaturallyAsync(string[] originals, CancellationToken token,
        bool requireSingleLine = false, AsmrContext? asmrContext = null)
    {
        token.ThrowIfCancellationRequested();
        var numbered = NumberLines(originals);
        var dialogue = string.Join("\n", originals.Select(line => line.ReplaceLineEndings(" ")));
        int outputTokens = Math.Max(96, CountTokens(numbered) * 2);
        var context = asmrContext?.Instructions ?? "";
        var draftPrompt = context + "请将这段日语对白连起来理解并翻译成自然简体中文。只输出译文。\n\n" +
            (asmrContext is null ? "" : "【待译】\n") + dialogue;
        CheckRevisionBudget(draftPrompt, outputTokens);
        var draft = await InferAsync(draftPrompt, outputTokens, token).ConfigureAwait(false);

        var polishPrompt = context + "参考整段初译，将【待译】中的每个日语字幕段译成自然简体中文。保留行首编号及原有行数。" +
            "每一行只写该编号的内容。表达简洁顺口，使用常见的日常说法，保留原句的否定、礼貌和语气。" +
            "只输出编号和译文。\n\n" + $"【整段初译】\n{draft}\n\n【待译】\n{numbered}";
        CheckRevisionBudget(polishPrompt, outputTokens);
        var output = await InferAsync(polishPrompt, outputTokens, token).ConfigureAwait(false);
        var translations = ParseNumbered(output, originals.Length, allowUnnumberedSingle: true,
            requireSingleLine: requireSingleLine);
        if (asmrContext is not null && requireSingleLine &&
            translations.Any(text => Regex.IsMatch(text, @"[\u3041-\u3096\u30a1-\u30fa]")))
            throw new InvalidDataException("这一段仍含日语假名，请重试或手动核对。");
        return translations;
    }

    private static string NumberLines(string[] originals) => string.Join("\n", originals.Select((text, index) =>
        $"{index + 1}. {text.ReplaceLineEndings(" ").Trim()}"));

    private int CountTokens(string text) => _weights.Tokenize(text, false, false, Encoding.UTF8).Length;

    private void CheckRevisionBudget(string prompt, int outputTokens)
    {
        if (CountTokens(prompt) + outputTokens + 128 > _contextSize)
            throw new InvalidDataException("这段原文太长，请缩小选段后重试。");
    }

    private static string[] ParseNumbered(string output, int count, bool allowUnnumberedSingle = false,
        bool requireSingleLine = false)
    {
        var markers = Regex.Matches(output, @"(?m)^[ \t]*([0-9]+)[.．、][ \t]*");
        if (allowUnnumberedSingle && count == 1 && markers.Count == 0 && !output.Contains('\n'))
            return [output];
        if (markers.Count != count || markers.Count == 0 || markers[0].Index != 0)
            throw new InvalidDataException("模型没有按字幕行返回译文，请重新生成。");
        var result = new string[count];
        for (int index = 0; index < markers.Count; index++)
        {
            var marker = markers[index];
            int end = index + 1 < markers.Count ? markers[index + 1].Index : output.Length;
            var translation = output[(marker.Index + marker.Length)..end].Trim();
            if (!int.TryParse(marker.Groups[1].Value, out int number) || number < 1 || number > result.Length ||
                result[number - 1] is not null || translation.Length == 0 || (requireSingleLine && translation.Contains('\n')))
                throw new InvalidDataException("模型返回的行号无法和字幕对应，请重新生成。");
            result[number - 1] = translation;
        }
        return result;
    }


    private async Task<string> InferAsync(string prompt, int maxTokens, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var result = new StringBuilder();
        var settings = new InferenceParams
        {
            MaxTokens = maxTokens,
            SamplingPipeline = new GreedySamplingPipeline()
        };
        await foreach (var part in _executor.InferAsync(prompt, settings, cancellationToken).ConfigureAwait(false))
            result.Append(part);
        cancellationToken.ThrowIfCancellationRequested();
        var translation = result.ToString().Trim();
        if (translation.Length == 0)
            throw new InvalidDataException("模型未生成译文。");
        return translation;
    }

    public void Dispose() => _weights.Dispose();
}

internal sealed record AsmrContext(string Before, string After)
{
    internal static AsmrContext Around(IReadOnlyList<SubtitleRow> rows, int start, int count)
    {
        var before = Join(rows.Skip(Math.Max(0, start - 2)).Take(Math.Min(start, 2)));
        var after = Join(rows.Skip(start + count).Take(2));
        return new AsmrContext(before[Math.Max(0, before.Length - 160)..], after[..Math.Min(after.Length, 160)]);

        static string Join(IEnumerable<SubtitleRow> cues) =>
            string.Join("\n", cues.Select(cue => cue.Original.ReplaceLineEndings(" ")));
    }

    internal string Instructions =>
        "场景：一位角色正在对听众说话，角色自称「我」，直接称呼听众为「你」。全部译成简体中文，包括简短应答。" +
        "主语不明确时保留省略。根据前后文判断指代，保留跨行句子的接续与否定。" +
        "能力否定看清词尾，例如「話せないか」译为「说不了话吗？」，「見えない」译为「看不见」。疑问里的否定也保留。只翻译【待译】。" +
        $"\n【参考前文】\n{Before}\n【参考后文】\n{After}\n\n";
}


public static class SubtitleTranslation
{
    public static bool NeedsTranslation(SubtitleRow row) => NeedsTranslation(row.Original, row.Translation);

    internal static bool NeedsTranslation(SubtitleData row) => NeedsTranslation(row.Original, row.Translation);

    private static bool NeedsTranslation(string original, string translation) =>
        !string.IsNullOrWhiteSpace(original) && string.IsNullOrWhiteSpace(translation);

    public static bool TryApply(SubtitleRow? current, SubtitleData requested, string translated, bool replaceExisting = false)
    {
        if (current is null || current.Id != requested.Id || current.Original != requested.Original ||
            string.IsNullOrWhiteSpace(current.Original) || string.IsNullOrWhiteSpace(translated))
            return false;
        if (replaceExisting ? current.Translation != requested.Translation : !string.IsNullOrWhiteSpace(current.Translation))
            return false;
        current.Translation = translated.Trim();
        return true;
    }
}
