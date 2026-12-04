using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace SubtitleForge;

public partial class MainWindow : Wpf.Ui.Controls.FluentWindow
{
    private readonly EditorSession _editor = new();
    private readonly Dictionary<Guid, Rectangle> _cueBars = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(45) };
    private readonly DispatcherTimer _autosave = new() { Interval = TimeSpan.FromMilliseconds(900) };
    private readonly Stopwatch _playClock = new();
    private double _playStart;
    private SubtitleRow? _activeCue;
    private bool _ready;
    private bool _syncingSelection;
    private bool _ticking;
    private bool _videoReady;
    private bool _editingCell;
    private bool _loadingDocument;
    private bool _dirty;
    private string? _videoPath;
    private string? _projectPath;
    private long _durationMs;
    private string _previewMode = "Bilingual";
    private Action<long>? _videoLoaded;
    private long PositionMs => (long)Math.Round(Playhead.Value * 1000);

    public MainWindow() : this(
        System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SubtitleForge", "workspace.json"),
        System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "SubtitleForge"))
    {
    }

    internal MainWindow(string workspacePath, string defaultProjectFolder)
    {
        _workspacePath = workspacePath;
        _workspace = ReadWorkspace(workspacePath, defaultProjectFolder);
        InitializeComponent();
        SettingsTranslationMode.SelectedIndex = _workspace.AsmrMode ? 1 : 0;
        SettingsSpeechRecognizer.SelectedValue = _workspace.SpeechRecognizer == "qwen" ? "qwen" : "whisper";
        SettingsSpeechDevice.SelectedValue = _workspace.SpeechDevice is "cpu" or "cuda" ? _workspace.SpeechDevice : "auto";
        SettingsTranslationDevice.SelectedValue = _workspace.TranslationDevice is "cpu" or "cuda" ? _workspace.TranslationDevice : "auto";
        SubtitleTable.ItemsSource = _editor.Rows;
        _editor.Rows.CollectionChanged += (_, args) =>
        {
            if (args.NewItems is not null)
                foreach (SubtitleRow row in args.NewItems)
                    row.PropertyChanged += (_, change) =>
                    {
                        if (change.PropertyName != nameof(SubtitleRow.IsRevisionSelected))
                            UpdateCaption();
                    };
        };
        _editor.Changed += (_, _) => RowsChanged();
        SubtitleTable.BeginningEdit += (_, _) => PausePlayback();
        SubtitleTable.PreparingCellForEdit += (_, args) =>
        {
            _editingCell = true;
            if (args.EditingElement is ContentPresenter presenter)
            {
                presenter.ApplyTemplate();
                (presenter.ContentTemplate?.FindName("CueEditor", presenter) as TextBox)?.Focus();
            }
        };
        SubtitleTable.CellEditEnding += (_, _) =>
        {
            _editingCell = false;
            if (_dirty && _projectPath is not null)
                _autosave.Start();
        };
        Player.MediaEnded += (_, _) => PausePlayback();
        _timer.Tick += PlaybackTick;
        _autosave.Tick += (_, _) =>
        {
            _autosave.Stop();
            if (_dirty && _projectPath is not null && !_editingCell)
                WriteProject(_projectPath, false);
        };
        Closing += (_, args) => args.Cancel = !MayCloseDocument();
        Closed += (_, _) => { _translationJob?.Cancel(); _timer.Stop(); _autosave.Stop(); Player.Close(); };
        _ready = true;
        ClearMedia();
        SetDocument([], null, null, 0, 0, _workspace.PreviewMode);
        UpdateRowActions();
        RefreshLibrary();
        RefreshTaskPage();
    }

    private void RowsChanged()
    {
        ResetRevisionRange();
        int count = _editor.Rows.Count;
        int untranslated = _editor.Rows.Count(row => string.IsNullOrWhiteSpace(row.Translation));
        CueCount.Text = untranslated == 0 ? $"{count} 条字幕" : $"{count} 条字幕 · {untranslated} 条缺译";
        UpdateTimeline();
        RefreshAtPlayhead();
        RefreshTranslateAction();
        if (!_loadingDocument)
            MarkChanged();
    }

    private void MarkChanged()
    {
        _dirty = true;
        SaveStatus.Text = "未保存";
        if (_projectPath is not null)
        {
            _autosave.Stop();
            _autosave.Start();
        }
    }

    private void CueSelected(object sender, SelectionChangedEventArgs args)
    {
        UpdateRowActions();
        if (!_ready || _syncingSelection || _loadingDocument || _revisionSelecting || SubtitleTable.SelectedItem is not SubtitleRow cue)
            return;
        Playhead.Value = cue.StartMs / 1000.0;
    }

    private void UpdateRowActions()
    {
        TimingButton.IsEnabled = DeleteButton.IsEnabled = SubtitleTable.SelectedItem is SubtitleRow;
        RefreshReviewActions();
    }

    private void OpenCueMenu(object sender, RoutedEventArgs args)
    {
        var menu = (ContextMenu)sender;
        var row = (menu.PlacementTarget as DataGridRow)?.Item as SubtitleRow;
        menu.DataContext = row;
        foreach (var action in menu.Items.OfType<MenuItem>())
        {
            action.IsEnabled = row is not null && _videoLoaded is null && (action.Tag switch
            {
                "Translate" => _translationJob is null && !string.IsNullOrWhiteSpace(row.Original),
                "Listen" => CanListenToCue(row),
                "Recognize" => _translationJob is null && CanListenToCue(row),
                _ => true
            });
        }
    }

    private SubtitleRow? GetActionCue(object sender)
    {
        if (sender is not MenuItem item)
            return SubtitleTable.SelectedItem as SubtitleRow;
        return item.DataContext is SubtitleRow row && _editor.Rows.Contains(row) ? row : null;
    }

    private void PlayheadChanged(object sender, RoutedPropertyChangedEventArgs<double> args)
    {
        if (!_ready)
            return;
        if (!_ticking)
        {
            EndReviewPlayback();
            if (_videoReady)
                Player.Position = TimeSpan.FromMilliseconds(PositionMs);
            _playStart = Playhead.Value;
            _playClock.Restart();
        }
        RefreshAtPlayhead();
    }

    private void RefreshAtPlayhead()
    {
        var active = _editor.Rows.LastOrDefault(row => row.StartMs <= PositionMs && PositionMs < row.EndMs);
        if (active != _activeCue)
        {
            if (_activeCue is not null && _cueBars.TryGetValue(_activeCue.Id, out var previous))
                previous.Fill = Brushes.SlateGray;
            _activeCue = active;
            if (!_editingCell && active is not null && active != SubtitleTable.SelectedItem)
            {
                _syncingSelection = true;
                SubtitleTable.SelectedItem = active;
                SubtitleTable.ScrollIntoView(active);
                _syncingSelection = false;
            }
            if (active is not null && _cueBars.TryGetValue(active.Id, out var current))
                current.Fill = (Brush)FindResource("Accent");
        }
        TimeReadout.Text = Playhead.IsEnabled
            ? $"{SubtitleFile.FormatTime(PositionMs)} / {SubtitleFile.FormatTime((long)Math.Round(Playhead.Maximum * 1000))}"
            : "00:00.000 / --:--.---";
        CurrentCueLabel.Text = active is null ? "" : $"第 {active.Number} 行";
        UpdateCaption();
    }

    private void UpdateCaption()
    {
        var active = _editor.Rows.Where(row => row.StartMs <= PositionMs && PositionMs < row.EndMs).ToArray();
        PreviewOriginal.Text = _previewMode == "Translation" ? "" :
            string.Join("\n", active.Select(row => row.Original).Where(text => !string.IsNullOrWhiteSpace(text)));
        PreviewTranslation.Text = _previewMode == "Original" ? "" :
            string.Join("\n", active.Select(row => row.Translation).Where(text => !string.IsNullOrWhiteSpace(text)));
        PreviewOriginal.Visibility = string.IsNullOrEmpty(PreviewOriginal.Text) ? Visibility.Collapsed : Visibility.Visible;
        PreviewTranslation.Visibility = string.IsNullOrEmpty(PreviewTranslation.Text) ? Visibility.Collapsed : Visibility.Visible;
        PreviewCaption.Visibility = PreviewOriginal.Visibility == Visibility.Visible || PreviewTranslation.Visibility == Visibility.Visible
            ? Visibility.Visible : Visibility.Collapsed;
    }

    private void PreviewModeClicked(object sender, RoutedEventArgs args)
    {
        if (sender is not RadioButton { Tag: string mode } || _previewMode == mode)
            return;
        SetPreviewMode(mode);
        MarkChanged();
    }

    private void SetPreviewMode(string mode)
    {
        _previewMode = mode;
        BilingualChoice.IsChecked = mode == "Bilingual";
        OriginalChoice.IsChecked = mode == "Original";
        TranslationChoice.IsChecked = mode == "Translation";
        UpdateCaption();
    }

    private void UpdateTimeline()
    {
        var end = _durationMs > 0 ? _durationMs : Math.Max(1000, _editor.Rows.Select(row => row.EndMs).DefaultIfEmpty().Max());
        Playhead.Maximum = end / 1000.0;
        Playhead.IsEnabled = _videoReady || _editor.Rows.Count != 0;
        DrawCueTrack();
    }

    private void TimelineResized(object sender, SizeChangedEventArgs args) => DrawCueTrack();

    private void DrawCueTrack()
    {
        if (!_ready || CueTrack.ActualWidth == 0)
            return;
        CueTrack.Children.Clear();
        _cueBars.Clear();
        var length = Playhead.Maximum * 1000;
        var scale = CueTrack.ActualWidth / length;
        foreach (var cue in _editor.Rows.Where(row => row.StartMs < length))
        {
            var span = new Rectangle
            {
                Height = CueTrack.Height,
                Width = Math.Max(1, (Math.Min(cue.EndMs, length) - cue.StartMs) * scale - 1),
                Fill = cue == _activeCue ? (Brush)FindResource("Accent") : Brushes.SlateGray,
                RadiusX = 1,
                RadiusY = 1
            };
            Canvas.SetLeft(span, cue.StartMs * scale);
            CueTrack.Children.Add(span);
            _cueBars.Add(cue.Id, span);
        }
    }

    private void TogglePlayback(object sender, RoutedEventArgs args)
    {
        if (_timer.IsEnabled)
        {
            PausePlayback();
            return;
        }
        if (!_videoReady)
            return;
        if (Playhead.Value >= Playhead.Maximum)
            Playhead.Value = 0;
        _playStart = Playhead.Value;
        _playClock.Restart();
        if (_videoReady)
            Player.Play();
        PlayIcon.Data = Geometry.Parse("M 0,0 L 3,0 3,13 0,13 Z M 7,0 L 10,0 10,13 7,13 Z");
        _timer.Start();
    }

    private void PausePlayback()
    {
        EndReviewPlayback();
        _timer.Stop();
        _playClock.Stop();
        if (_videoReady)
            Player.Pause();
        PlayIcon.Data = Geometry.Parse("M 0,0 L 0,13 11,6.5 Z");
    }

    private void PlaybackTick(object? sender, EventArgs args)
    {
        var position = _videoReady ? Player.Position.TotalSeconds : _playStart + _playClock.Elapsed.TotalSeconds;
        _ticking = true;
        var stop = _reviewEndMs is long end ? Math.Min(Playhead.Maximum, end / 1000.0) : Playhead.Maximum;
        Playhead.Value = Math.Min(position, stop);
        _ticking = false;
        if (position >= stop)
            PausePlayback();
    }

    private void PreviousCue(object sender, RoutedEventArgs args) => JumpCue(-1);
    private void NextCue(object sender, RoutedEventArgs args) => JumpCue(1);

    private void JumpCue(int offset)
    {
        if (_editor.Rows.Count == 0)
            return;
        var index = Math.Clamp(SubtitleTable.SelectedIndex + offset, 0, _editor.Rows.Count - 1);
        SelectCue(_editor.Rows[index]);
    }

    private void SelectCue(SubtitleRow row)
    {
        SubtitleTable.SelectedItem = row;
        SubtitleTable.ScrollIntoView(row);
        Playhead.Value = row.StartMs / 1000.0;
    }

    private void CommitEditor()
    {
        SubtitleTable.CommitEdit(DataGridEditingUnit.Cell, true);
        SubtitleTable.CommitEdit(DataGridEditingUnit.Row, true);
    }

    private void SubtitleTableKeyDown(object sender, KeyEventArgs args)
    {
        if (_editingCell && args.Key == Key.Enter && !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        {
            CommitEditor();
            args.Handled = true;
        }
    }

    private void WindowKeyDown(object sender, KeyEventArgs args)
    {
        if (EditorPage.Visibility != Visibility.Visible)
            return;
        if (_revisionSelecting && args.Key == Key.Escape)
        {
            CancelRevisionRange(sender, args);
            args.Handled = true;
            return;
        }
        if (args.Key == Key.Space && Keyboard.Modifiers == ModifierKeys.None &&
            Keyboard.FocusedElement is not (TextBoxBase or ButtonBase or Slider or ComboBox))
        {
            TogglePlayback(sender, args);
            args.Handled = true;
        }
    }

    private void UndoCommand(object sender, ExecutedRoutedEventArgs args)
    {
        if (EditorPage.Visibility == Visibility.Visible)
            UndoMenuClick(sender, args);
    }

    private void UndoMenuClick(object sender, RoutedEventArgs args)
    {
        CommitEditor();
        _editor.Undo();
    }

    private void RedoCommand(object sender, ExecutedRoutedEventArgs args)
    {
        if (EditorPage.Visibility == Visibility.Visible)
            RedoMenuClick(sender, args);
    }

    private void RedoMenuClick(object sender, RoutedEventArgs args)
    {
        CommitEditor();
        _editor.Redo();
    }

    private void TasksNav_Checked(object sender, RoutedEventArgs e)
    {

    }
}
