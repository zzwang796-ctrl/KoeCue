using System.Windows;
using System.Windows.Controls;

namespace SubtitleForge;

public partial class MainWindow
{
    private bool _revisionSelecting;
    private SubtitleRow? _revisionStart;
    private SubtitleRow? _revisionEnd;

    private void RefreshRevisionActions()
    {
        bool available = _translationJob is null && _videoLoaded is null;
        RevisionRangeButton.IsEnabled = available && _editor.Rows.Count >= 2 &&
            (!_revisionSelecting || _revisionEnd is not null);
        RevisionRangeButton.Content = _revisionEnd is not null && _revisionStart is not null
            ? $"合译 {Math.Abs(_revisionEnd.Number - _revisionStart.Number) + 1} 行" : "选段合译";
        RevisionRangeCancelButton.Visibility = _revisionSelecting ? Visibility.Visible : Visibility.Collapsed;
        RevisionRangeBanner.Visibility = RevisionRangeCancelButton.Visibility;
        if (_revisionStart is { } start && _revisionEnd is { } end)
        {
            var first = Math.Min(start.Number, end.Number);
            var last = Math.Max(start.Number, end.Number);
            RevisionRangeHint.Text = $"已选第 {first}～{last} 行（共 {last - first + 1} 行）";
        }
        else
        {
            RevisionRangeHint.Text = _revisionStart is { } anchor
                ? $"已标记第 {anchor.Number} 行，请点击另一端的行号。"
                : "选段合译：点击起止两行的行号。";
        }
    }

    private async void RevisionRangeClick(object sender, RoutedEventArgs args)
    {
        if (_translationJob is not null || _videoLoaded is not null)
            return;
        CommitEditor();
        if (!_revisionSelecting)
        {
            PausePlayback();
            _revisionSelecting = true;
            StatusText.Text = "点击选段起止两行的行号";
            RefreshRevisionActions();
            return;
        }

        if (_revisionStart is not { } start || _revisionEnd is not { } end)
            return;
        int left = Math.Min(start.Number, end.Number) - 1;
        int count = Math.Abs(start.Number - end.Number) + 1;
        ResetRevisionRange();
        RefreshRevisionActions();
        await RequestRevisionAsync(left, count);
    }

    private void PickRevisionNumber(object sender, RoutedEventArgs args)
    {
        if (sender is not Button { DataContext: SubtitleRow row })
            return;
        if (!_revisionSelecting)
        {
            SelectCue(row);
            return;
        }
        if (_revisionStart is null || _revisionEnd is not null)
        {
            _revisionStart = row;
            _revisionEnd = null;
            StatusText.Text = $"已标记第 {row.Number} 行 · 点击另一端的行号";
        }
        else if (_revisionStart != row)
        {
            _revisionEnd = row;
            int first = Math.Min(_revisionStart.Number, row.Number);
            int last = Math.Max(_revisionStart.Number, row.Number);
            StatusText.Text = $"已选第 {first}～{last} 行 · 点击「合译 {last - first + 1} 行」";
        }
        int left = Math.Min(_revisionStart.Number, _revisionEnd?.Number ?? _revisionStart.Number);
        int right = Math.Max(_revisionStart.Number, _revisionEnd?.Number ?? _revisionStart.Number);
        foreach (var cue in _editor.Rows)
            cue.IsRevisionSelected = cue.Number >= left && cue.Number <= right;
        RefreshRevisionActions();
    }

    private void CancelRevisionRange(object sender, RoutedEventArgs args)
    {
        ResetRevisionRange();
        RefreshRevisionActions();
        StatusText.Text = "已取消选段";
    }

    private void ResetRevisionRange()
    {
        if (!_revisionSelecting)
            return;
        _revisionSelecting = false;
        _revisionStart = _revisionEnd = null;
        foreach (var row in _editor.Rows)
            row.IsRevisionSelected = false;
    }

    private async void RetranslateRow(object sender, RoutedEventArgs args)
    {
        if (GetActionCue(sender) is not { } row || _translationJob is not null || _videoLoaded is not null)
            return;
        CommitEditor();
        ResetRevisionRange();
        RefreshRevisionActions();
        int index = _editor.Rows.IndexOf(row);
        if (index >= 0)
            await RequestRevisionAsync(index, 1);
    }

    private async Task RequestRevisionAsync(int index, int count)
    {
        var targets = _editor.Rows.Skip(index).Take(count).Select(row => row.Snapshot()).ToArray();
        if (targets.Any(row => string.IsNullOrWhiteSpace(row.Original)))
        {
            StatusText.Text = "选中的字幕有空白原文，请先补上原文";
            return;
        }
        var model = FindTranslationModel();
        if (model is null)
            return;

        var originals = targets.Select(row => row.Original).ToArray();
        var asmrContext = SettingsTranslationMode.SelectedIndex == 1
            ? AsmrContext.Around(_editor.Rows, index, count) : null;
        var before = index > 0 ? _editor.Rows[index - 1].Original : "";
        var after = index + count < _editor.Rows.Count ? _editor.Rows[index + count].Original : "";
        int revision = _documentRevision;
        using var job = new CancellationTokenSource();
        _translationJob = job;
        BeginWorkspaceTask(count == 1 ? "单行重译" : "选段合译");
        string outcome = "已取消";
        string? translationDevice = null;
        var device = (string)SettingsTranslationDevice.SelectedValue;
        RefreshTranslateAction();
        StatusText.ToolTip = null;
        StatusText.Text = count == 1 ? $"正在重译第 {index + 1} 行…" : $"正在合译第 {index + 1}～{index + count} 行…";
        UpdateWorkspaceTask(StatusText.Text);

        async Task<string[]> GenerateAsync(bool natural, CancellationToken token)
        {
            var contextSize = natural ? LocalSubtitleTranslator.NaturalContextSize : LocalSubtitleTranslator.RevisionContextSize;
            using var translator = await LocalSubtitleTranslator.OpenAsync(model, contextSize, device, token);
            translationDevice = translator.DeviceStatus;
            token.ThrowIfCancellationRequested();
            UpdateWorkspaceTask($"{(natural ? "正在生成自然版" : StatusText.Text)} · {translationDevice}");
            return await Task.Run(() => natural
                ? translator.ReviseNaturallyAsync(originals, token, asmrContext: asmrContext)
                : translator.ReviseAsync(originals, before, after, token), token);
        }


        try
        {
            var translations = await GenerateAsync(false, job.Token);
            job.Token.ThrowIfCancellationRequested();
            if (revision != _documentRevision || _videoLoaded is not null)
                return;
            CommitEditor();
            var current = FindRevisionTargets(targets);
            if (current.Length == 0)
            {
                StatusText.Text = "字幕已改动 · 请重新生成候选译文";
                return;
            }

            PausePlayback();
            UpdateWorkspaceTask($"候选译文已生成，等待确认 · {translationDevice}", 100);
            var preview = new RevisionPreviewWindow(current[0].Number, targets, translations,
                token => GenerateAsync(true, token), job.Token)
            {
                Owner = this
            };
            bool applied = preview.ShowDialog() == true;
            await preview.NaturalCompletion;
            if (!applied)
            {
                StatusText.Text = "已取消预览";
                return;
            }
            job.Token.ThrowIfCancellationRequested();
            if (revision != _documentRevision || _videoLoaded is not null)
                return;
            current = FindRevisionTargets(targets);
            if (current.Length == 0)
            {
                StatusText.Text = "字幕已改动 · 请重新生成候选译文";
                return;
            }
            var accepted = preview.Translations;
            for (int row = 0; row < current.Length; row++)
                current[row].Translation = accepted[row];
            _editor.Record();
            StatusText.Text = count == 1 ? "已应用新译文" : $"已应用 {count} 行新译文 · 可一次撤销";
            outcome = StatusText.Text;
        }
        catch (OperationCanceledException) when (job.IsCancellationRequested)
        {
            if (revision == _documentRevision)
                StatusText.Text = "已停止生成候选译文";
        }
        catch (Exception error)
        {
            outcome = "未生成候选译文";
            if (revision == _documentRevision)
            {
                StatusText.Text = $"未生成候选译文 · {error.GetBaseException().Message}";
                StatusText.ToolTip = StatusText.Text;
            }
        }
        finally
        {
            _translationJob = null;
            RefreshTranslateAction();
            FinishWorkspaceTask(translationDevice is null ? outcome : $"{outcome} · 字幕翻译 {translationDevice}");
        }
    }

    private SubtitleRow[] FindRevisionTargets(SubtitleData[] targets)
    {
        var first = _editor.Rows.FirstOrDefault(row => row.Id == targets[0].Id);
        if (first is null)
            return [];
        var current = _editor.Rows.Skip(_editor.Rows.IndexOf(first)).Take(targets.Length).ToArray();
        return current.Select(row => row.Snapshot()).SequenceEqual(targets) ? current : [];
    }
}
