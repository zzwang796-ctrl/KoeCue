using System.Windows;

namespace SubtitleForge;

public partial class MainWindow
{
    private long? _reviewEndMs;

    private void EndReviewPlayback()
    {
        if (_reviewEndMs is null)
            return;
        _reviewEndMs = null;
        if (StatusText.Text.StartsWith("正在回听", StringComparison.Ordinal))
            StatusText.Text = "已结束回听";
    }

    private void RefreshReviewActions()
    {
        bool canListen = SubtitleTable.SelectedItem is SubtitleRow row && CanListenToCue(row);
        ListenCueButton.IsEnabled = canListen;
        RecognizeCueButton.IsEnabled = canListen && _translationJob is null;
    }

    private bool CanListenToCue(SubtitleRow row) => _videoReady && _videoLoaded is null &&
        row.StartMs >= 0 && row.EndMs > row.StartMs && (_durationMs <= 0 || row.StartMs < _durationMs);

    private void ListenToCue(object sender, RoutedEventArgs args)
    {
        if (GetActionCue(sender) is not { } row || !CanListenToCue(row))
            return;
        CommitEditor();
        PausePlayback();
        SelectCue(row);
        _reviewEndMs = row.EndMs;
        TogglePlayback(sender, args);
        StatusText.Text = $"正在回听第 {row.Number} 行";
    }

    private async void RecognizeCue(object sender, RoutedEventArgs args)
    {
        if (_translationJob is not null || !_videoReady || _videoLoaded is not null ||
            _videoPath is not { } video || GetActionCue(sender) is not { } row)
            return;
        CommitEditor();
        PausePlayback();
        var target = row.Snapshot();
        var end = _durationMs > 0 ? Math.Min(target.EndMs, _durationMs) : target.EndMs;
        if (end <= target.StartMs)
            return;

        using var job = new CancellationTokenSource();
        int revision = _documentRevision;
        string outcome = "已取消";
        string? speechDevice = null;
        _translationJob = job;
        _recognizingSpeech = true;
        BeginWorkspaceTask("重识别字幕片段");
        RefreshTranslateAction();
        StatusText.Text = $"正在重识别第 {row.Number} 行…";
        UpdateWorkspaceTask(StatusText.Text);

        try
        {
            var segments = await LocalSpeechRecognizer.RecognizeAsync(video, _durationMs, _ => { }, job.Token,
                (target.StartMs, end), (string)SettingsSpeechDevice.SelectedValue, device =>
                {
                    speechDevice = device;
                    StatusText.Text = $"正在重识别第 {row.Number} 行 · {device}";
                    UpdateWorkspaceTask(StatusText.Text);
                }, recognizer: (string)SettingsSpeechRecognizer.SelectedValue);
            while (_editingCell)
                await Task.Delay(120, job.Token);
            job.Token.ThrowIfCancellationRequested();
            if (revision != _documentRevision || _videoLoaded is not null)
                return;
            if (!_editor.Rows.Contains(row) || row.Snapshot() != target)
            {
                outcome = StatusText.Text = "字幕已变更，请重新选择后再识别";
                return;
            }
            var original = string.Join(" ", segments.Select(segment => segment.Original)).Trim();
            if (original.Length == 0)
            {
                outcome = StatusText.Text = "这段时间内未识别到对白";
                return;
            }

            bool lowConfidence = segments.Any(segment => segment.RecognitionReview is not null);
            if (original == target.Original && lowConfidence)
            {
                outcome = StatusText.Text = "两次识别结果一致，建议回听确认";
                return;
            }

            if (original != target.Original)
            {
                var answer = ShowAppMessage(
                    $"当前原文\n{target.Original}\n\n重识别原文\n{original}\n\n应用后会清空本行的旧译文，方便重新翻译。",
                    "核对语音识别", MessageBoxButton.YesNo, MessageBoxImage.Question);
                job.Token.ThrowIfCancellationRequested();
                if (answer != MessageBoxResult.Yes)
                {
                    StatusText.Text = "已取消重识别候选";
                    return;
                }
                if (revision != _documentRevision || _videoLoaded is not null ||
                    !_editor.Rows.Contains(row) || row.Snapshot() != target)
                    return;
                row.Original = original;
                row.Translation = "";
            }

            row.MarkSpeechReviewed();
            _editor.Record();
            outcome = StatusText.Text = original == target.Original ? "重识别原文一致 · 已标为核对" :
                "已更新原文 · 点击「翻译字幕」生成新译文";
        }
        catch (OperationCanceledException) when (job.IsCancellationRequested)
        {
            if (revision == _documentRevision)
                StatusText.Text = "已停止重识别";
        }
        catch (Exception error)
        {
            outcome = "片段重识别失败";
            if (revision == _documentRevision)
            {
                StatusText.Text = outcome;
                ShowProblem("无法重识别字幕片段", error.GetBaseException().Message);
            }
        }
        finally
        {
            _recognizingSpeech = false;
            _translationJob = null;
            RefreshTranslateAction();
            FinishWorkspaceTask(speechDevice is null ? outcome : $"{outcome} · 语音识别 {speechDevice}");
        }
    }
}
