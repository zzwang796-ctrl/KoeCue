using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace SubtitleForge;

public partial class MainWindow
{
    private CancellationTokenSource? _translationJob;
    private string? _translationModel;
    private bool _recognizingSpeech;
    private int _documentRevision;
    private bool CanRecognizeSpeech => _videoReady && _videoPath is not null && _editor.Rows.Count == 0;

    private void RefreshTranslateAction()
    {
        var running = _translationJob is not null;
        var canRecognize = CanRecognizeSpeech;
        SettingsTranslationMode.IsEnabled = !running;
        TranslateAction.IsEnabled = running || (_videoLoaded is null &&
            (canRecognize || _editor.Rows.Any(SubtitleTranslation.NeedsTranslation)));
        TranslateActionLabel.Text = running ? (_recognizingSpeech ? "停止识别" : "停止翻译") :
            canRecognize ? "识别并翻译" : "翻译字幕";
        TranslateAction.ToolTip = running ? "停止本次任务，保留已生成的字幕和译文" :
            canRecognize ? "从视频音轨识别日语，并生成自然简体中文字幕" : "为缺译的日语字幕生成自然版译文";
        EmptyRecognizeAction.Visibility = canRecognize ? Visibility.Visible : Visibility.Collapsed;
        EmptyRecognizeAction.Content = TranslateActionLabel.Text;
        EmptySubtitleHint.Text = canRecognize ? "可从视频识别日语音频，也可以导入已有 SRT。" :
            "导入已有 SRT，或手动新增第一行。";
        RefreshRevisionActions();
        RefreshReviewActions();
    }

    private async void TranslateSubtitles(object sender, RoutedEventArgs args)
    {
        if (_translationJob is not null)
        {
            _translationJob.Cancel();
            StatusText.Text = _recognizingSpeech ? "正在停止识别…" : "正在停止翻译…";
            UpdateWorkspaceTask("正在停止任务…");
            return;
        }
        if (_videoLoaded is not null)
            return;
        CommitEditor();
        var subtitles = _editor.Snapshot();
        var video = CanRecognizeSpeech ? _videoPath : null;
        if (video is null && !subtitles.Any(SubtitleTranslation.NeedsTranslation))
            return;

        var model = FindTranslationModel();
        if (model is null)
            return;
        await TranslateRowsAsync(subtitles, model, video);
    }

    private string? FindTranslationModel()
    {
        var packaged = Path.Combine(AppContext.BaseDirectory, "Models", LocalSubtitleTranslator.ModelFileName);
        if (_translationModel is not null && File.Exists(_translationModel))
            return _translationModel;
        if (File.Exists(packaged))
            return _translationModel = packaged;

        StatusText.Text = "选择本地翻译模型，或把模型放入程序的 Models 文件夹";
        var dialog = new OpenFileDialog
        {
            Title = "选择混元 Hy-MT3 本地翻译模型",
            Filter = "GGUF 模型|*.gguf",
            FileName = LocalSubtitleTranslator.ModelFileName
        };
        return dialog.ShowDialog(this) == true ? _translationModel = dialog.FileName : null;
    }

    private async Task TranslateRowsAsync(SubtitleData[] subtitles, string model, string? video)
    {
        using var job = new CancellationTokenSource();
        _translationJob = job;
        int revision = _documentRevision;
        bool asmr = SettingsTranslationMode.SelectedIndex == 1;
        int applied = 0, failed = 0, skipped = 0;
        string? failure = null;
        var token = job.Token;
        _recognizingSpeech = video is not null;
        BeginWorkspaceTask(_recognizingSpeech ? "识别并翻译" : "翻译字幕");
        string outcome = "已取消";
        RefreshTranslateAction();
        StatusText.ToolTip = null;
        try
        {
            if (video is not null)
            {
                StatusText.Text = "正在准备本地语音识别 · 长视频可能需要几分钟";
                UpdateWorkspaceTask(StatusText.Text);
                var duration = _durationMs;
                subtitles = await LocalSpeechRecognizer.RecognizeAsync(video, duration, position =>
                {
                    if (revision == _documentRevision && !token.IsCancellationRequested)
                    {
                        StatusText.Text = $"正在识别日语音频 · 已处理到 {position:mm\\:ss}";
                        UpdateWorkspaceTask(StatusText.Text, duration > 0 ? position.TotalMilliseconds / duration * 100 : null);
                    }
                }, token);
                token.ThrowIfCancellationRequested();
                if (revision != _documentRevision)
                    return;
                if (_editor.Rows.Count != 0)
                {
                    outcome = "已结束 · 保留现有字幕";
                    StatusText.Text = "已有字幕 · 保留当前编辑，可点击翻译字幕继续";
                    return;
                }
                if (subtitles.Length == 0)
                {
                    outcome = "未识别到人声";
                    StatusText.Text = "未识别到人声 · 可导入 SRT 或手动新增字幕";
                    return;
                }
                ApplyImportedSubtitles(subtitles);
                _recognizingSpeech = false;
                RefreshTranslateAction();
            }
            var batches = GetNaturalSubtitleBatches(subtitles, asmr).ToArray();
            int total = batches.Sum(batch => batch.Length);
            StatusText.Text = "正在加载本地翻译模型…";
            UpdateWorkspaceTask(StatusText.Text);
            using var translator = await Task.Run(
                () => new LocalSubtitleTranslator(model, LocalSubtitleTranslator.NaturalContextSize), token);

            async Task RetrySmallerBatchesAsync(SubtitleData[] batch)
            {
                if (batch.Length == 1)
                {
                    skipped++;
                    return;
                }

                int middle = batch.Length / 2;
                await TranslateBatchAsync(batch[..middle]);
                await TranslateBatchAsync(batch[middle..]);
            }

            async Task TranslateBatchAsync(SubtitleData[] batch)
            {
                token.ThrowIfCancellationRequested();
                if (revision != _documentRevision || _videoLoaded is not null)
                    return;

                var current = FindCurrentSourceRows(batch);
                if (current is null)
                {
                    await RetrySmallerBatchesAsync(batch);
                    return;
                }
                if (!current.Any(SubtitleTranslation.NeedsTranslation))
                {
                    skipped += batch.Length;
                    return;
                }

                int processed = applied + failed + skipped;
                StatusText.Text = $"正在生成自然字幕 · 第 {processed + 1}～{processed + batch.Length} / {total} 条";
                UpdateWorkspaceTask(StatusText.Text, processed * 100.0 / total);
                var context = asmr ? AsmrContext.Around(_editor.Rows, current[0].Number - 1, batch.Length) : null;
                string[] translations;
                try
                {
                    var originals = batch.Select(row => row.Original).ToArray();
                    translations = await Task.Run(() => translator.ReviseNaturallyAsync(
                        originals, token, requireSingleLine: true, asmrContext: context), token);
                }
                catch (InvalidDataException) when (batch.Length > 1)
                {
                    await RetrySmallerBatchesAsync(batch);
                    return;
                }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    token.ThrowIfCancellationRequested();
                    failed += batch.Length;
                    failure ??= error.GetBaseException().Message;
                    return;
                }

                while (_editingCell)
                    await Task.Delay(120, token);
                token.ThrowIfCancellationRequested();
                if (revision != _documentRevision || _videoLoaded is not null)
                    return;

                current = FindCurrentSourceRows(batch);
                if (current is null || (context is not null &&
                    context != AsmrContext.Around(_editor.Rows, current[0].Number - 1, batch.Length)))
                {
                    await RetrySmallerBatchesAsync(batch);
                    return;
                }

                int previousApplied = applied;
                for (int index = 0; index < batch.Length; index++)
                {
                    if (SubtitleTranslation.TryApply(current[index], batch[index], translations[index]))
                        applied++;
                    else
                        skipped++;
                }

                if (applied != previousApplied)
                    _editor.Record();
            }

            foreach (var batch in batches)
            {
                await TranslateBatchAsync(batch);
                if (revision != _documentRevision || _videoLoaded is not null)
                    return;
            }


            StatusText.Text = $"翻译完成 · 已填 {applied} 条自然字幕" + (failed == 0 ? "" : $" · {failed} 条失败，可再次点击翻译重试") +
                (skipped == 0 ? "" : $" · 跳过 {skipped} 条");
            outcome = StatusText.Text;
            if (failure is not null)
                StatusText.ToolTip = failure;
        }
        catch (OperationCanceledException) when (job.IsCancellationRequested)
        {
            if (revision == _documentRevision)
                StatusText.Text = _recognizingSpeech ? "已停止识别 · 可重新开始" :
                    $"已停止翻译 · 保留已生成的 {applied} 条译文";
        }
        catch (Exception error)
        {
            outcome = _recognizingSpeech ? "语音识别失败" : "字幕翻译失败";
            if (revision == _documentRevision)
            {
                StatusText.Text = _recognizingSpeech ? "语音识别失败 · 可重试或导入 SRT" : "本地翻译未启动 · 请检查模型或推理依赖";
                ShowProblem(_recognizingSpeech ? "无法识别视频音频" : "无法启动本地翻译", error.GetBaseException().Message);
            }
        }
        finally
        {
            _recognizingSpeech = false;
            _translationJob = null;
            RefreshTranslateAction();
            FinishWorkspaceTask(outcome);
        }
    }

    private SubtitleRow[]? FindCurrentSourceRows(SubtitleData[] batch)
    {
        var first = _editor.Rows.FirstOrDefault(row => row.Id == batch[0].Id);
        if (first is null)
            return null;
        var current = _editor.Rows.Skip(_editor.Rows.IndexOf(first)).Take(batch.Length).ToArray();
        return current.Length == batch.Length &&
            !current.Where((row, index) => row.Id != batch[index].Id || row.Original != batch[index].Original).Any()
            ? current : null;
    }


    private void ChangeTranslationMode(object sender, SelectionChangedEventArgs args)
    {
        if (_ready && SettingsTranslationMode.SelectedIndex >= 0)
            SaveWorkspace(state => state.AsmrMode = SettingsTranslationMode.SelectedIndex == 1);
    }

    private static bool EndsWithContinuation(string original)
    {
        var text = original.TrimEnd();
        return new[] { "は", "を", "が", "と", "けど", "から", "ので", "のに", "なら", "たら", "ながら", "って" }
            .Any(suffix => text.EndsWith(suffix, StringComparison.Ordinal));
    }


    private static IEnumerable<SubtitleData[]> GetNaturalSubtitleBatches(SubtitleData[] subtitles, bool asmr)
    {
        const int maxBatchSize = 4;
        var batch = new List<SubtitleData>(maxBatchSize);
        foreach (var subtitle in subtitles)
        {
            bool needsTranslation = SubtitleTranslation.NeedsTranslation(subtitle);
            bool canExtend = asmr && batch.Count >= maxBatchSize && batch.Count < 6 &&
                EndsWithContinuation(batch[^1].Original);
            if (batch.Count > 0 && (!needsTranslation || (batch.Count >= maxBatchSize && !canExtend)))
            {
                yield return batch.ToArray();
                batch.Clear();
            }
            if (needsTranslation)
                batch.Add(subtitle);
        }
        if (batch.Count > 0)
            yield return batch.ToArray();
    }

}
