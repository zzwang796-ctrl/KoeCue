using System.ComponentModel;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace SubtitleForge;

public partial class MainWindow
{
    private readonly string _workspacePath;
    private WorkspaceData _workspace;
    private readonly Dictionary<string, Task<BitmapSource?>> _covers = new(StringComparer.OrdinalIgnoreCase);
    private ProjectCardInfo[] _libraryProjects = [];
    private string? _activeTaskTitle;
    private string? _activeTaskProject;
    private string? _activeTaskKind;
    private bool _skipTaskDeletionConfirmation;
    private int _activeTaskRevision;
    private readonly List<Guid> _unlinkedTasks = [];
    private WorkspaceExport? _unlinkedExport;
    private bool _refreshingSettings;

    private void NavigateWorkspace(object sender, RoutedEventArgs args)
    {
        if (sender is RadioButton { Tag: string page })
            ShowWorkspace(page);
    }

    private void ShowWorkspace(string page)
    {
        if (page != "Editor" && EditorPage.Visibility == Visibility.Visible)
        {
            CommitEditor();
            PausePlayback();
        }
        LibraryNav.IsChecked = page == "Library";
        EditorNav.IsChecked = page == "Editor";
        TasksNav.IsChecked = page == "Tasks";
        SettingsNav.IsChecked = page == "Settings";
        LibraryPage.Visibility = LibraryNav.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        EditorPage.Visibility = EditorNav.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        TasksPage.Visibility = TasksNav.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        SettingsPage.Visibility = SettingsNav.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        WorkspaceLocation.Text = page switch
        {
            "Editor" => "制作",
            "Tasks" => "任务",
            "Settings" => "设置",
            _ => "作品库"
        };
        if (page == "Library")
        {
            _openSeriesId = null;
            LibraryView.SelectedIndex = 0;
            RefreshLibrary();
        }
        else if (page == "Settings")
            RefreshWorkspaceSettings();
        else if (page == "Tasks")
            RefreshTaskPage();
    }

    private void NewWorkspaceProject(object sender, RoutedEventArgs args)
    {
        if (_videoLoaded is not null || !MayCloseDocument())
            return;
        ClearMedia();
        SetDocument([], null, null, 0, 0, _workspace.PreviewMode);
        StatusText.Text = "打开视频或导入 SRT 开始制作";
        ShowWorkspace("Editor");
    }

    private void OpenLibraryProject(object sender, RoutedEventArgs args)
    {
        if (sender is FrameworkElement { DataContext: ProjectCardInfo project })
            OpenWorkspaceProject(project.Path);
    }

    private void ToggleLibraryFavorite(object sender, RoutedEventArgs args)
    {
        if (sender is not FrameworkElement { DataContext: ProjectCardInfo project })
            return;

        var previousFavorites = _workspace.FavoriteProjects;
        var saved = SaveWorkspace(state =>
        {
            previousFavorites = state.FavoriteProjects;
            state.FavoriteProjects = previousFavorites.FindAll(path =>
                !string.Equals(path, project.Path, StringComparison.OrdinalIgnoreCase));
            if (!project.IsFavorite)
                state.FavoriteProjects.Add(project.Path);
        });
        if (!saved)
        {
            _workspace.FavoriteProjects = previousFavorites;
            ShowProblem("无法更新收藏", WorkspaceNotice.Text);
        }
        RefreshLibrary();
    }

    private void DeleteLibraryProject(object sender, RoutedEventArgs args)
    {
        if (sender is not FrameworkElement { DataContext: ProjectCardInfo project })
            return;

        var path = project.Path;
        bool current = string.Equals(path, _projectPath, StringComparison.OrdinalIgnoreCase);
        if ((current && _videoLoaded is not null) ||
            (_activeTaskKind is not null && string.Equals(path, _activeTaskProject, StringComparison.OrdinalIgnoreCase)))
        {
            ShowProblem("暂时无法删除作品", "请等此作品加载或处理完成后再删除。");
            return;
        }

        var message = $"删除「{project.Title}」？\n{path}\n\n项目文件将从磁盘删除。源视频、已导出的 SRT 和现有项目备份会保留。";
        if (current && _dirty)
            message += "\n当前未保存的修改会丢失。";
        if (ShowAppMessage(message, "删除作品", MessageBoxButton.OKCancel, MessageBoxImage.Warning,
                MessageBoxResult.Cancel) != MessageBoxResult.OK)
            return;

        try
        {
            File.Delete(path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            ShowProblem("无法删除作品", error.Message);
            return;
        }

        if (current)
        {
            ClearMedia();
            SetDocument([], null, null, 0, 0, _workspace.PreviewMode);
            StatusText.Text = "打开视频或导入 SRT 开始制作";
        }
        var saved = SaveWorkspace(state =>
        {
            state.RecentProjects.RemoveAll(item => string.Equals(item, path, StringComparison.OrdinalIgnoreCase));
            state.FavoriteProjects.RemoveAll(item => string.Equals(item, path, StringComparison.OrdinalIgnoreCase));
            state.Exports.RemoveAll(item => string.Equals(item.ProjectPath, path, StringComparison.OrdinalIgnoreCase));
            foreach (var series in state.Series)
                series.Episodes.RemoveAll(episode => SameProject(episode, path));
            for (int index = 0; index < state.Tasks.Count; index++)
            {
                var task = state.Tasks[index];
                if (string.Equals(task.ProjectPath, path, StringComparison.OrdinalIgnoreCase))
                    state.Tasks[index] = task with { ProjectPath = null };
            }
        });
        RefreshLibrary();
        RefreshTaskPage();
        if (!saved)
            ShowProblem("作品已删除", WorkspaceNotice.Text);
    }

    private void OpenTaskProject(object sender, RoutedEventArgs args)
    {
        if (sender is FrameworkElement { DataContext: WorkspaceTask { ProjectPath: { } path } })
            OpenWorkspaceProject(path);
    }

    private void OpenWorkspaceProject(string path)
    {
        if (string.Equals(path, _projectPath, StringComparison.OrdinalIgnoreCase))
            ShowWorkspace("Editor");
        else
            OpenProjectFile(path);
    }

    private void RefreshLibrary()
    {
        string[] localFiles;
        try { localFiles = Directory.GetFiles(_workspace.ProjectFolder, "*.subtitleforge.json"); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            localFiles = [];
        }
        var episodes = _workspace.Series.SelectMany(series => series.Episodes)
            .ToLookup(episode => episode.ProjectPath, StringComparer.OrdinalIgnoreCase);
        var favorites = _workspace.FavoriteProjects.ToHashSet(StringComparer.OrdinalIgnoreCase);
        _libraryProjects = _workspace.RecentProjects.Concat(localFiles).Concat(episodes.Select(group => group.Key)).Concat(favorites)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(File.Exists)
            .Select(ReadProjectCard)
            .OrderByDescending(project => project.Modified)
            .ToArray();
        foreach (var project in _libraryProjects)
        {
            var episode = episodes[project.Path].FirstOrDefault();
            project.InSeries = episode is not null;
            project.EpisodeNumber = episode?.Number;
            project.IsFavorite = favorites.Contains(project.Path);
        }
        var recentPath = _workspace.RecentProjects.FirstOrDefault();
        var featured = _libraryProjects.FirstOrDefault(project =>
            string.Equals(project.Path, recentPath, StringComparison.OrdinalIgnoreCase) && project.IsReadable)
            ?? _libraryProjects.FirstOrDefault(project => project.IsReadable);
        ResumeProject.DataContext = featured;
        ApplyLibraryFilter();
        _ = LoadCoversAsync(featured, _libraryProjects);
    }

    private ProjectCardInfo ReadProjectCard(string path)
    {
        var title = Path.GetFileName(path);
        const string extension = ".subtitleforge.json";
        title = title.EndsWith(extension, StringComparison.OrdinalIgnoreCase) ? title[..^extension.Length] :
            Path.GetFileNameWithoutExtension(title);
        var timestamp = File.GetLastWriteTime(path);
        try
        {
            var content = ProjectFiles.Load(path);
            var video = ProjectFiles.ResolveVideoReference(path, content.Video);
            var trackedExport = _workspace.Exports.FirstOrDefault(export =>
                string.Equals(export.ProjectPath, path, StringComparison.OrdinalIgnoreCase));
            var status = trackedExport is not null && File.Exists(trackedExport.FilePath) && trackedExport.CueHash == CueHash(content.Cues) ? "已导出 SRT" :
                content.Cues.Length > 0 && content.Cues.All(cue => !string.IsNullOrWhiteSpace(cue.Translation)) ? "已翻译" : "编辑中";
            long position = string.Equals(path, _projectPath, StringComparison.OrdinalIgnoreCase) ? PositionMs : content.PositionMs;
            return new(path, title, timestamp, status, content.DurationMs, position, video, true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or ArgumentException or InvalidDataException)
        {
            return new(path, title, timestamp, "待读取", 0, 0, null, false);
        }
    }

    private void FilterLibrary(object sender, RoutedEventArgs args)
    {
        if (_ready)
            ApplyLibraryFilter();
    }

    private void ApplyLibraryFilter()
    {
        var query = LibrarySearch.Text.Trim();
        var status = LibraryFilter.SelectedIndex > 0 ? (string?)((ComboBoxItem)LibraryFilter.SelectedItem).Content : null;
        var activeSeries = FindOpenSeries();
        var favoritesOnly = activeSeries is null && LibraryView.SelectedItem is ComboBoxItem { Tag: "Favorites" };
        var grouped = activeSeries is null && LibraryView.SelectedIndex == 0;
        var byPath = _libraryProjects.ToDictionary(project => project.Path, StringComparer.OrdinalIgnoreCase);
        ProjectCardInfo? SeriesCover(LibrarySeries series) =>
            series.OrderedEpisodes().FirstOrDefault() is { } first ? byPath.GetValueOrDefault(first.ProjectPath) : null;
        var seriesCards = grouped ? _workspace.Series
            .Where(series => series.Name.Contains(query, StringComparison.OrdinalIgnoreCase) &&
                (status is null || series.Episodes.Any(episode => byPath.GetValueOrDefault(episode.ProjectPath)?.Status == status)))
            .OrderBy(series => series.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(series => new LibrarySeriesCard(series.Id, series.Name, series.Episodes.Count, SeriesCover(series)))
            .ToArray() : [];
        IEnumerable<ProjectCardInfo> projects = _libraryProjects;
        if (activeSeries is not null)
            projects = activeSeries.OrderedEpisodes().Select(episode => byPath.GetValueOrDefault(episode.ProjectPath)).OfType<ProjectCardInfo>();
        else if (favoritesOnly)
            projects = projects.Where(project => project.IsFavorite);
        else if (grouped && query.Length == 0)
        {
            var filed = _workspace.Series.SelectMany(series => series.Episodes).Select(episode => episode.ProjectPath)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            projects = projects.Where(project => !filed.Contains(project.Path));
        }

        var matches = projects.Where(project => project.DisplayTitle.Contains(query, StringComparison.OrdinalIgnoreCase) &&
            (status is null || project.Status == status)).ToArray();
        LibrarySeriesCards.ItemsSource = seriesCards;
        LibrarySeriesSection.Visibility = seriesCards.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        LibraryCards.ItemsSource = matches;
        LibraryProjectsLabel.Visibility = matches.Length == 0 || seriesCards.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        LibraryProjectsLabel.Text = query.Length == 0 ? "未归类项目" : "匹配的项目";

        LibraryOverviewHeader.Visibility = activeSeries is null ? Visibility.Visible : Visibility.Collapsed;
        LibrarySeriesDetail.Visibility = activeSeries is null ? Visibility.Collapsed : Visibility.Visible;
        LibrarySeriesBackdrop.DataContext = activeSeries is null ? null : SeriesCover(activeSeries);
        var seriesTag = activeSeries is null ? null : "Series";
        if (!Equals(LibraryPage.Tag, seriesTag))
        {
            LibraryPage.Tag = seriesTag;
            AutomationProperties.SetName(LibrarySearch, activeSeries is null ? "搜索系列或项目" : "搜索本系列");
            LibraryFilter.SetResourceReference(StyleProperty, activeSeries is null ? "DefaultComboBoxStyle" : "SeriesGlassFilter");
        }
        LibrarySeriesTitle.Text = activeSeries?.Name ?? "";
        LibrarySeriesSummary.Text = activeSeries is null ? "" : $"已收录 {activeSeries.Episodes.Count} 个项目";
        LibraryView.Visibility = activeSeries is null ? Visibility.Visible : Visibility.Collapsed;
        ResumeProject.Visibility = activeSeries is null && !favoritesOnly && ResumeProject.DataContext is not null ? Visibility.Visible : Visibility.Collapsed;
        LibraryCount.Visibility = activeSeries is not null && query.Length == 0 && status is null ? Visibility.Collapsed : Visibility.Visible;
        LibraryCount.Text = activeSeries is not null ? $"找到 {matches.Length} 个项目" :
            seriesCards.Length == 0 ? $"{matches.Length} 个项目" : $"{seriesCards.Length} 个系列 · {matches.Length} 个项目";
        LibraryEmpty.Visibility = matches.Length == 0 && seriesCards.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        LibraryEmptyTitle.Text = activeSeries is not null && query.Length == 0 && status is null ? "系列中没有可显示的项目" :
            favoritesOnly && query.Length == 0 && status is null ? "还没有收藏的项目" :
            _libraryProjects.Length == 0 ? "作品库里还没有项目" : "没有匹配的项目";
        LibraryEmptyHint.Text = activeSeries is not null && query.Length == 0 && status is null ? "点击「添加项目」收录已有项目。" :
            favoritesOnly && query.Length == 0 && status is null ? "右键点击作品卡片，选择「收藏作品」。" :
            _libraryProjects.Length == 0 ? "新建并保存项目，或打开已有的 KoeCue 项目。" : "试试其他搜索词，或切回所有状态。";
    }

    private async Task LoadCoversAsync(ProjectCardInfo? featured, ProjectCardInfo[] projects)
    {
        foreach (var project in projects.OrderByDescending(project => ReferenceEquals(project, featured)))
        {
            if (!ReferenceEquals(projects, _libraryProjects))
                return;
            if (project.Video is not { } path || !File.Exists(path))
                continue;
            if (!_covers.TryGetValue(path, out var cover))
            {
                cover = Task.Run(() => ProjectThumbnail.Read(path));
                _covers[path] = cover;
            }
            project.Cover = await cover;
        }
    }

    private void RememberProject(string path, bool firstSave = false)
    {
        if (firstSave && _activeTaskRevision == _documentRevision && _activeTaskKind is not null)
            _activeTaskProject = path;
        SaveWorkspace(state =>
        {
            state.RecentProjects.RemoveAll(item => string.Equals(item, path, StringComparison.OrdinalIgnoreCase));
            state.RecentProjects.Insert(0, path);
            if (!firstSave)
                return;
            for (int index = 0; index < state.Tasks.Count; index++)
            {
                var task = state.Tasks[index];
                if (_unlinkedTasks.Contains(task.Id))
                    state.Tasks[index] = task with { ProjectPath = path };
            }
            if (_unlinkedExport is { } export)
                SetTrackedExport(state, export with { ProjectPath = path });
        });
        if (firstSave)
        {
            _unlinkedTasks.Clear();
            _unlinkedExport = null;
            RefreshTaskPage();
        }
        if (LibraryPage.Visibility == Visibility.Visible)
            RefreshLibrary();
    }

    private void RememberExport(string path)
    {
        var export = new WorkspaceExport(_projectPath ?? "", path, CueHash(_editor.Snapshot()));
        if (_projectPath is null)
        {
            _unlinkedExport = export;
            return;
        }
        SaveWorkspace(state => SetTrackedExport(state, export));
    }

    private static string CueHash(SubtitleData[] cues) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(cues.Select(cue => new { cue.Id, cue.StartMs, cue.EndMs, cue.Original, cue.Translation }))));

    private static void SetTrackedExport(WorkspaceData state, WorkspaceExport export)
    {
        state.Exports.RemoveAll(item => string.Equals(item.ProjectPath, export.ProjectPath, StringComparison.OrdinalIgnoreCase));
        state.Exports.Insert(0, export);
    }

    private string ProjectSaveFolder()
    {
        try
        {
            Directory.CreateDirectory(_workspace.ProjectFolder);
            return _workspace.ProjectFolder;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        }
    }

    private void ChooseProjectFolder(object sender, RoutedEventArgs args)
    {
        var dialog = new OpenFolderDialog { Title = "选择项目文件夹", InitialDirectory = _workspace.ProjectFolder };
        if (dialog.ShowDialog(this) != true)
            return;
        SaveWorkspace(state => state.ProjectFolder = dialog.FolderName);
        RefreshWorkspaceSettings();
    }

    private void RefreshWorkspaceSettings()
    {
        SettingsProjectFolder.Text = _workspace.ProjectFolder;
        _refreshingSettings = true;
        SettingsPreview.SelectedIndex = _previewMode switch { "Original" => 1, "Translation" => 2, _ => 0 };
        _refreshingSettings = false;
        RefreshSpeechModelStatus();
        var translationModel = _translationModel ?? Path.Combine(AppContext.BaseDirectory, "Models", LocalSubtitleTranslator.ModelFileName);
        SettingsTranslationModel.Text = File.Exists(translationModel) ? translationModel : "未找到本地翻译模型";
    }

    private void RefreshSpeechModelStatus()
    {
        if (SettingsSpeechRecognizer.SelectedValue is "qwen")
        {
            SettingsSpeechModel.Text = LocalSpeechRecognizer.MissingQwenComponent() is { } missing
                ? $"Qwen3-ASR-1.7B 尚未安装完整。缺少 {missing}"
                : "Qwen3-ASR-1.7B 和时间戳对齐模型已安装。";
            return;
        }
        var model = Path.Combine(AppContext.BaseDirectory, "Models", LocalSpeechRecognizer.WhisperModelFolder);
        SettingsSpeechModel.Text = File.Exists(Path.Combine(model, "model.bin")) ? model : "未找到 Whisper Small 模型";
    }

    private void ChangeWorkspacePreview(object sender, SelectionChangedEventArgs args)
    {
        if (!_ready || _refreshingSettings || SettingsPreview.SelectedItem is not ComboBoxItem { Tag: string mode })
            return;
        if (_previewMode != mode)
        {
            SetPreviewMode(mode);
            if (_projectPath is not null || _editor.Rows.Count > 0)
                MarkChanged();
        }
        SaveWorkspace(state => state.PreviewMode = mode);
    }

    private void BeginWorkspaceTask(string kind)
    {
        _activeTaskTitle = ProjectTitle.Text;
        _activeTaskProject = _projectPath;
        _activeTaskKind = kind;
        _activeTaskRevision = _documentRevision;
        ActiveTaskTitle.Text = $"{_activeTaskTitle} · {kind}";
        UpdateWorkspaceTask("准备中");
        RefreshTaskPage();
    }

    private void UpdateWorkspaceTask(string detail, double? progress = null)
    {
        ActiveTaskDetail.Text = detail;
        ActiveTaskProgress.IsIndeterminate = progress is null;
        ActiveTaskProgress.Value = Math.Clamp(progress ?? 0, 0, 100);
    }

    private void FinishWorkspaceTask(string result)
    {
        var task = new WorkspaceTask(Guid.NewGuid(), _activeTaskTitle!, _activeTaskKind!, result, _activeTaskProject, DateTime.Now);
        if (task.ProjectPath is null && _activeTaskRevision == _documentRevision)
            _unlinkedTasks.Add(task.Id);
        _activeTaskKind = null;
        SaveWorkspace(state =>
        {
            state.Tasks.Insert(0, task);
            if (state.Tasks.Count > 30)
                state.Tasks.RemoveAt(30);
        });
        RefreshTaskPage();
    }

    private void RefreshTaskPage()
    {
        bool running = _activeTaskKind is not null;
        TaskBadge.Visibility = ActiveTaskPanel.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
        NoActiveTask.Visibility = !running ? Visibility.Visible : Visibility.Collapsed;
        NoTaskHistory.Visibility = _workspace.Tasks.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        TaskHistoryList.ItemsSource = _workspace.Tasks.ToArray();
    }

    private void DeleteTaskHistory(object sender, RoutedEventArgs args)
    {
        if (sender is not FrameworkElement { DataContext: WorkspaceTask task })
            return;

        if (!_skipTaskDeletionConfirmation)
        {
            var skipOption = new CheckBox { Content = "本次打开期间不再提示" };
            var result = ShowAppMessage($"删除「{task.Title}」的处理记录？\n{task.Summary}", "删除处理记录",
                MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel, skipOption);
            if (result != MessageBoxResult.OK)
                return;

            _skipTaskDeletionConfirmation = skipOption.IsChecked == true;
        }

        var previousTasks = _workspace.Tasks;
        var saved = SaveWorkspace(state =>
        {
            previousTasks = state.Tasks;
            state.Tasks = state.Tasks.FindAll(item => item.Id != task.Id);
        });
        if (!saved)
        {
            _workspace.Tasks = previousTasks;
            RefreshTaskPage();
            ShowProblem("无法删除处理记录", WorkspaceNotice.Text);
            return;
        }

        _unlinkedTasks.Remove(task.Id);
        RefreshTaskPage();
    }

    private void StopWorkspaceTask(object sender, RoutedEventArgs args)
    {
        if (_translationJob is not null)
            TranslateSubtitles(sender, args);
    }

    private static WorkspaceData ReadWorkspace(string path, string defaultFolder)
    {
        try
        {
            if (File.Exists(path) && JsonSerializer.Deserialize<WorkspaceData>(File.ReadAllText(path)) is { } state &&
                !string.IsNullOrWhiteSpace(state.ProjectFolder) && state.RecentProjects is not null &&
                state.Exports is not null && state.Tasks is not null)
            {
                state.Series ??= [];
                state.FavoriteProjects ??= [];
                return state;
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            // Workspace preferences can be recreated without touching the project files.
        }
        return new() { ProjectFolder = defaultFolder };
    }

    private bool SaveWorkspace(Action<WorkspaceData> update)
    {
        var pending = _workspacePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        var mutexKey = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(_workspacePath.ToUpperInvariant())));
        bool applied = false;
        try
        {
            using var gate = new Mutex(false, $"Local\\SubtitleForge-{mutexKey}");
            try
            {
                if (!gate.WaitOne(TimeSpan.FromSeconds(2)))
                    throw new IOException("工作区正在由另一个窗口更新。");
            }
            catch (AbandonedMutexException)
            {
                // The previous process exited. The atomic file still holds the last complete state.
            }
            try
            {
                if (File.Exists(_workspacePath))
                    _workspace = ReadWorkspace(_workspacePath, _workspace.ProjectFolder);
                update(_workspace);
                applied = true;
                Directory.CreateDirectory(Path.GetDirectoryName(_workspacePath)!);
                try
                {
                    File.WriteAllText(pending, JsonSerializer.Serialize(_workspace));
                    File.Move(pending, _workspacePath, true);
                }
                finally
                {
                    File.Delete(pending);
                }
            }
            finally
            {
                gate.ReleaseMutex();
            }
            WorkspaceNotice.Text = "";
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            if (!applied)
                update(_workspace);
            WorkspaceNotice.Text = "无法保存工作区设置。请检查文件夹权限。";
            return false;
        }
    }

    private sealed class WorkspaceData
    {
        public string ProjectFolder { get; set; } = "";
        public string PreviewMode { get; set; } = "Bilingual";
        public bool AsmrMode { get; set; }
        public string SpeechRecognizer { get; set; } = "whisper";
        public string SpeechDevice { get; set; } = "auto";
        public string TranslationDevice { get; set; } = "auto";
        public List<string> RecentProjects { get; set; } = [];
        public List<string> FavoriteProjects { get; set; } = [];
        public List<WorkspaceExport> Exports { get; set; } = [];
        public List<WorkspaceTask> Tasks { get; set; } = [];
        public List<LibrarySeries> Series { get; set; } = [];
    }

    private sealed record WorkspaceExport(string ProjectPath, string FilePath, string CueHash);

    private sealed record WorkspaceTask(Guid Id, string Title, string Kind, string Result, string? ProjectPath, DateTime Finished)
    {
        public string Summary => $"{Kind} · {Result} · {Finished:M 月 d 日 HH:mm}";
        public bool CanOpen => ProjectPath is not null && File.Exists(ProjectPath);
    }

    private sealed class ProjectCardInfo(string path, string title, DateTime modified, string status,
        long duration, long position, string? video, bool readable) : INotifyPropertyChanged
    {
        public string Path { get; } = path;
        public string Title { get; } = title;
        public bool InSeries { get; set; }
        public bool IsFavorite { get; set; }
        public string FavoriteAction => IsFavorite ? "取消收藏" : "收藏作品";
        public int? EpisodeNumber { get; set; }
        public string DisplayTitle => EpisodeNumber is { } number ? $"第 {number} 集 · {Title}" : Title;
        public DateTime Modified { get; } = modified;
        public string Status { get; } = status;
        public bool IsReadable { get; } = readable;
        public string? Video { get; } = video;
        public string DateLabel => Modified.Date == DateTime.Today ? "今天" : Modified.ToString("M 月 d 日");
        public string DurationLabel { get; } = duration > 0 ? DisplayTime(duration) : "无时长";
        public string ResumeDetail { get; } = $"日语 → 简体中文　·　上次看到 {DisplayTime(position)}";
        public BitmapSource? Cover
        {
            get;
            set
            {
                field = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Cover)));
            }
        }
        public event PropertyChangedEventHandler? PropertyChanged;

        private static string DisplayTime(long milliseconds)
        {
            long seconds = milliseconds / 1000;
            return seconds >= 3600 ? $"{seconds / 3600}:{seconds / 60 % 60:00}:{seconds % 60:00}" : $"{seconds / 60:00}:{seconds % 60:00}";
        }
    }
}
