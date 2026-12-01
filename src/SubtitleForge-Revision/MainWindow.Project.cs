using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace SubtitleForge;

public partial class MainWindow
{
    private long _savedPosition;

    private void ShowProjectMenu(object sender, RoutedEventArgs args)
    {
        CommitEditor();
        var button = (Button)sender;
        UndoMenuItem.IsEnabled = _editor.CanUndo;
        RedoMenuItem.IsEnabled = _editor.CanRedo;
        button.ContextMenu.PlacementTarget = button;
        button.ContextMenu.Placement = PlacementMode.Bottom;
        button.ContextMenu.IsOpen = true;
    }

    private void SetDocument(SubtitleData[] cues, string? project, string? video, long duration, long position, string mode)
    {
        _translationJob?.Cancel();
        _documentRevision++;
        _unlinkedTasks.Clear();
        _unlinkedExport = null;
        _loadingDocument = true;
        _autosave.Stop();
        _projectPath = project;
        _videoPath = video;
        _durationMs = duration;
        _activeCue = null;
        _editor.Reset(cues);
        SetPreviewMode(mode is "Original" or "Translation" ? mode : "Bilingual");
        Playhead.Value = position / 1000.0;
        RefreshAtPlayhead();
        _loadingDocument = false;
        _dirty = false;
        _savedPosition = PositionMs;
        RefreshProjectTitle();
        SaveStatus.Text = project is null ? "" : "已保存";
    }

    private void RefreshProjectTitle()
    {
        ProjectTitle.Text = _projectPath is not null
            ? Path.GetFileName(_projectPath).Replace(".subtitleforge.json", "", StringComparison.OrdinalIgnoreCase)
            : _videoPath is not null ? Path.GetFileNameWithoutExtension(_videoPath) : "未命名项目";
    }

    private void ClearMedia()
    {
        if (_recognizingSpeech)
            _translationJob?.Cancel();
        _videoLoaded = null;
        PausePlayback();
        _videoReady = false;
        Player.Close();
        Player.Source = null;
        Player.Visibility = Visibility.Collapsed;
        PlayButton.IsEnabled = false;
        ShowMediaEntry("导入视频开始校对", "也可以把 MP4 拖到这里", "打开视频");
        VideoFileName.Text = "";
        RefreshTranslateAction();
    }

    private void ShowMediaEntry(string title, string hint, string? button)
    {
        MediaPlaceholderPanel.Visibility = Visibility.Visible;
        MediaPlaceholder.Text = title;
        MediaPlaceholderHint.Text = hint;
        EmptyOpenButton.Content = button;
        EmptyOpenButton.Visibility = button is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void EmptyOpenVideo(object sender, RoutedEventArgs args)
    {
        if (_videoPath is not null || _projectPath is not null || _editor.Rows.Count != 0)
            RelinkVideo(sender, args);
        else
            OpenVideo(sender, args);
    }

    private static OpenFileDialog VideoDialog() => new()
    {
        Filter = "视频文件|*.mp4;*.wmv;*.avi;*.mov;*.m4v|所有文件|*.*",
        Multiselect = false
    };

    private void OpenVideo(object sender, RoutedEventArgs args)
    {
        var dialog = VideoDialog();
        if (dialog.ShowDialog(this) == true)
            OpenVideoFile(dialog.FileName);
    }

    private void OpenVideoFile(string path)
    {
        if (_videoLoaded is not null || !MayCloseDocument())
            return;
        ShowWorkspace("Editor");
        LoadVideo(path, duration =>
        {
            SetDocument([], null, path, duration, 0, _workspace.PreviewMode);
            StatusText.Text = "视频已打开 · 可识别并翻译日语音频，或导入 SRT";
        });
    }

    private void LoadVideo(string path, Action<long> loaded)
    {
        ClearMedia();
        _videoLoaded = loaded;
        SubtitleTable.IsEnabled = false;
        ShowMediaEntry("正在打开视频…", "", null);
        StatusText.Text = "正在打开视频…";
        Player.Visibility = Visibility.Visible;
        Player.Source = new Uri(path);
        Player.Play();
    }

    private void VideoOpened(object sender, RoutedEventArgs args)
    {
        if (_videoLoaded is not { } loaded)
            return;
        _videoLoaded = null;
        var path = Player.Source.LocalPath;
        var duration = VideoDuration.ReadMp4Milliseconds(path) ??
            (Player.NaturalDuration.HasTimeSpan ? (long)Math.Round(Player.NaturalDuration.TimeSpan.TotalMilliseconds) : 0);
        _videoReady = true;
        PlayButton.IsEnabled = true;
        Player.Pause();
        MediaPlaceholderPanel.Visibility = Visibility.Collapsed;
        SubtitleTable.IsEnabled = true;
        VideoFileName.Text = Path.GetFileName(path);
        loaded(duration);
        RefreshTranslateAction();
        if (_videoReady)
            Player.Position = TimeSpan.FromMilliseconds(PositionMs);
    }

    private void VideoFailed(object sender, ExceptionRoutedEventArgs args)
    {
        ClearMedia();
        SubtitleTable.IsEnabled = true;
        ShowMediaEntry("视频无法预览", "可以尝试 H.264 编码的 MP4。", _videoPath is null ? "打开视频" : "重新定位视频");
        StatusText.Text = "无法播放这个视频 · 建议试用 H.264 编码的 MP4";
    }

    private void RelinkVideo(object sender, RoutedEventArgs args)
    {
        if (_videoLoaded is not null)
            return;
        CommitEditor();
        var dialog = VideoDialog();
        if (dialog.ShowDialog(this) != true)
            return;
        var path = dialog.FileName;
        var restoredPosition = PositionMs;
        LoadVideo(path, duration =>
        {
            if (_durationMs > 0 && duration > 0 && Math.Abs(_durationMs - duration) > 1000 &&
                ShowAppMessage("这个视频的时长与原项目相差超过一秒。仍要关联这个视频吗？",
                    "核对视频", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            {
                ClearMedia();
                StatusText.Text = "视频关联未更改";
                return;
            }
            _videoPath = path;
            _durationMs = duration;
            UpdateTimeline();
            Playhead.Value = restoredPosition / 1000.0;
            RefreshProjectTitle();
            MarkChanged();
            StatusText.Text = "视频已关联";
        });
    }

    private void OpenProjectClick(object sender, RoutedEventArgs args)
    {
        var dialog = new OpenFileDialog { Filter = "SubtitleForge 项目|*.subtitleforge.json|JSON 文件|*.json" };
        if (dialog.ShowDialog(this) == true)
            OpenProjectFile(dialog.FileName);
    }

    private void OpenProjectFile(string path)
    {
        if (_videoLoaded is not null || !MayCloseDocument())
            return;
        ProjectDocument state;
        string? video;
        bool recovered = false;
        try
        {
            try { state = ProjectFiles.Load(path); }
            catch (Exception error) when (error is IOException or JsonException or InvalidDataException)
            {
                if (!File.Exists(path + ".bak") || ShowAppMessage("项目文件读取失败。打开上一次保存的备份？",
                        "恢复项目", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                    throw;
                state = ProjectFiles.Load(path + ".bak");
                recovered = true;
            }
            video = ProjectFiles.ResolveVideoReference(path, state.Video);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or ArgumentException or InvalidDataException)
        {
            ShowProblem("无法打开项目", error.Message);
            return;
        }
        ShowWorkspace("Editor");
        ClearMedia();
        SetDocument(state.Cues, recovered ? null : path, video, state.DurationMs, state.PositionMs, state.PreviewMode);
        if (!recovered)
            RememberProject(path);
        var opened = recovered ? "已打开备份 · 保存时请选择项目路径" : "项目已打开";
        if (recovered)
            MarkChanged();
        if (video is not null && File.Exists(video))
        {
            LoadVideo(video, duration =>
            {
                if (duration > 0)
                    _durationMs = duration;
                UpdateTimeline();
                Playhead.Value = state.PositionMs / 1000.0;
                StatusText.Text = opened;
            });
        }
        else
        {
            if (video is null)
                ShowMediaEntry("为项目关联视频", "字幕可以继续编辑和导出。", "关联视频");
            else
                ShowMediaEntry("找不到原视频", "字幕可以继续编辑和导出。", "重新定位视频");
            StatusText.Text = opened;
        }
    }

    private void SaveCommand(object sender, ExecutedRoutedEventArgs args)
    {
        if (EditorPage.Visibility == Visibility.Visible)
            SaveProject(false);
    }
    private void SaveProjectClick(object sender, RoutedEventArgs args) => SaveProject(false);
    private void SaveProjectAsClick(object sender, RoutedEventArgs args) => SaveProject(true);

    private bool SaveProject(bool choosePath)
    {
        CommitEditor();
        if (!choosePath && _projectPath is not null)
            return WriteProject(_projectPath, true);
        var basename = _videoPath is null ? "字幕项目" : Path.GetFileNameWithoutExtension(_videoPath);
        var dialog = new SaveFileDialog
        {
            Filter = "SubtitleForge 项目|*.subtitleforge.json", DefaultExt = ".subtitleforge.json",
            AddExtension = true, FileName = basename + ".subtitleforge.json",
            InitialDirectory = _projectPath is null ? ProjectSaveFolder() : Path.GetDirectoryName(_projectPath)
        };
        return dialog.ShowDialog(this) == true && WriteProject(dialog.FileName, true);
    }

    private bool WriteProject(string path, bool reportError)
    {
        try
        {
            var state = new ProjectDocument(1, ProjectFiles.MakeVideoReference(path, _videoPath), _durationMs,
                PositionMs, _previewMode, _editor.Snapshot());
            ProjectFiles.Save(path, state);
            bool firstSave = _projectPath is null;
            bool newPath = !string.Equals(path, _projectPath, StringComparison.OrdinalIgnoreCase);
            _projectPath = path;
            _dirty = false;
            _savedPosition = PositionMs;
            RefreshProjectTitle();
            SaveStatus.Text = "已保存";
            if (newPath)
                RememberProject(path, firstSave);
            if (reportError)
                StatusText.Text = $"已保存 {Path.GetFileName(path)}";
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            SaveStatus.Text = "保存失败";
            if (reportError)
                ShowProblem("无法保存项目", error.Message);
            return false;
        }
    }

    private bool MayCloseDocument()
    {
        CommitEditor();
        if (!_dirty && (_projectPath is null || _savedPosition == PositionMs))
            return true;
        if (_projectPath is not null && WriteProject(_projectPath, true))
            return true;
        var choice = ShowAppMessage("当前项目有未保存的修改。要先保存吗？", "保存项目",
            MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        return choice == MessageBoxResult.No || (choice == MessageBoxResult.Yes && SaveProject(true));
    }

    private void ImportSrtClick(object sender, RoutedEventArgs args)
    {
        var dialog = new OpenFileDialog { Filter = "SRT 字幕|*.srt" };
        if (dialog.ShowDialog(this) == true)
            ImportSrt(dialog.FileName);
    }

    private void ImportSrt(string path)
    {
        if (_videoLoaded is not null)
            return;
        CommitEditor();
        try
        {
            var result = SubtitleFile.Parse(File.ReadAllText(path, new UTF8Encoding(false, true)));
            if (result.Cues.Length == 0)
            {
                ShowProblem("没有可导入的字幕", result.Errors.FirstOrDefault() ?? "SRT 文件是空的。");
                return;
            }
            var problems = result.Errors.Count == 0 ? "" :
                $"\n有 {result.Errors.Count} 条格式有误，会跳过。\n" + string.Join("\n", result.Errors.Take(4));
            var replacement = _editor.Rows.Count > 0 ? "\n将替换当前字幕，可以撤销。" : "";
            if (ShowAppMessage($"导入 {result.Cues.Length} 条作为原文，译文留空。{replacement}{problems}",
                    "导入 SRT", MessageBoxButton.OKCancel, MessageBoxImage.Information) != MessageBoxResult.OK)
                return;
            ShowWorkspace("Editor");
            ApplyImportedSubtitles(result.Cues);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or DecoderFallbackException)
        {
            ShowProblem("无法读取 SRT", error.Message);
        }
    }

    private void ApplyImportedSubtitles(SubtitleData[] cues)
    {
        _editor.Rows.Clear();
        foreach (var cue in cues)
        {
            var row = SubtitleRow.FromData(cue);
            _editor.Track(row);
            _editor.Rows.Add(row);
        }
        _editor.Record();
        SelectCue(_editor.Rows[0]);
        if (!_videoReady && _videoPath is null)
            ShowMediaEntry("为字幕关联视频", "关联后可点击字幕定位到画面。", "关联视频");
        StatusText.Text = $"已导入 {cues.Length} 条 · 双击原文或译文即可编辑";
    }

    private void DropFiles(object sender, DragEventArgs args)
    {
        if (args.Data.GetData(DataFormats.FileDrop) is not string[] { Length: 1 } files || _videoLoaded is not null)
            return;
        var path = files[0];
        if (path.EndsWith(".srt", StringComparison.OrdinalIgnoreCase))
        {
            if (EditorPage.Visibility == Visibility.Visible)
                ImportSrt(path);
        }
        else if (path.EndsWith(".subtitleforge.json", StringComparison.OrdinalIgnoreCase))
            OpenProjectFile(path);
        else if (File.Exists(path))
            OpenVideoFile(path);
    }

    private void ExportSrt(object sender, RoutedEventArgs args)
    {
        CommitEditor();
        var cues = _editor.Snapshot();
        if (cues.Length == 0)
        {
            StatusText.Text = "导入或新增字幕后即可导出";
            return;
        }
        var problems = SubtitleFile.Validate(cues, _durationMs);
        if (problems.Count > 0)
        {
            ShowProblem("有字幕需要修正", string.Join("\n", problems.Take(6)));
            return;
        }
        var missing = cues.Count(row => string.IsNullOrWhiteSpace(row.Translation));
        if (missing > 0 && ShowAppMessage($"有 {missing} 条字幕缺少译文。这些行将仅导出原文，是否继续？",
                "检查缺译字幕", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;
        var basename = _videoPath is null ? "SubtitleForge" : Path.GetFileNameWithoutExtension(_videoPath);
        var dialog = new SaveFileDialog
        {
            Filter = "字幕文件|*.srt", FileName = basename + "-双语.srt",
            InitialDirectory = _projectPath is null ? (_videoPath is null ? null : Path.GetDirectoryName(_videoPath)) :
                Path.GetDirectoryName(_projectPath)
        };
        if (dialog.ShowDialog(this) != true)
            return;
        try
        {
            WriteSrtFile(dialog.FileName, cues);
            RememberExport(dialog.FileName);
            StatusText.Text = $"已导出 {cues.Length} 条字幕 · {Path.GetFileName(dialog.FileName)}";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            ShowProblem("无法写入字幕", error.Message);
        }
    }

    private static void WriteSrtFile(string path, SubtitleData[] cues)
    {
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, SubtitleFile.Write(cues, true));
            File.Move(temporary, path, true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private void ShowProblem(string title, string message) =>
        ShowAppMessage(message, title, MessageBoxButton.OK, MessageBoxImage.Warning);
}
