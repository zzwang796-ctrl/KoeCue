using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SubtitleForge;

internal static class Program
{
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

    [STAThread]
    public static int Main(string[] args)
    {
        try
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.Resources.MergedDictionaries.Add(new Wpf.Ui.Markup.ThemesDictionary());
            app.Resources.MergedDictionaries.Add(new Wpf.Ui.Markup.ControlsDictionary());
            var baseline = new MainWindow();
            Ensure(baseline.FindName("LibraryPage") is FrameworkElement { Visibility: Visibility.Visible },
                "Startup opens the project library");
            Ensure((Window)baseline is Wpf.Ui.Controls.FluentWindow { ExtendsContentIntoTitleBar: true } &&
                baseline.FindName("WorkspaceTitleBar") is Wpf.Ui.Controls.TitleBar,
                "The main window uses WPF UI window chrome and title bar");
            foreach (var name in new[] { "NewProjectButton", "ResumeProjectButton", "OpenVideoAction", "TranslateAction", "ExportAction", "StopWorkspaceTaskButton", "RevisionRangeButton" })
            {
                var action = Control<Button>(baseline, name);
                action.ApplyTemplate();
                Ensure(action is Wpf.Ui.Controls.Button && action.Template.FindName("ContentBorder", action) is Border,
                    $"{name} uses the WPF UI button and its template");
            }
            Ensure(ReferenceEquals(Control<ComboBox>(baseline, "LibraryFilter").Style, app.FindResource("DefaultComboBoxStyle")) &&
                ReferenceEquals(Control<ComboBox>(baseline, "SettingsPreview").Style, app.FindResource("DefaultComboBoxStyle")),
                "Library and settings selectors use the WPF UI combo box template");
            baseline.Show();
            baseline.Dispatcher.Invoke(() => { }, DispatcherPriority.Loaded);
            var titleBar = Control<Wpf.Ui.Controls.TitleBar>(baseline, "WorkspaceTitleBar");
            Ensure(baseline.Title == "KoeCue" && titleBar.Title == "KoeCue" &&
                Descendants(baseline).OfType<TextBlock>().Any(label => label.Text == "KoeCue"),
                "The window title, title bar and sidebar show the KoeCue name");
            titleBar.TemplateButtonCommand.Execute(Wpf.Ui.Controls.TitleBarButtonType.Maximize);
            Ensure(baseline.WindowState == WindowState.Maximized, "The Fluent title bar maximizes the window");
            titleBar.TemplateButtonCommand.Execute(Wpf.Ui.Controls.TitleBarButtonType.Restore);
            Ensure(baseline.WindowState == WindowState.Normal, "The Fluent title bar restores the window");
            foreach (var name in new[] { "LibraryNav", "EditorNav", "TasksNav", "SettingsNav" })
            {
                var navigation = Control<RadioButton>(baseline, name);
                navigation.ApplyTemplate();
                var icon = navigation.Template.FindName("NavIcon", navigation);
                Ensure(icon?.GetType().FullName == "Wpf.Ui.Controls.SymbolIcon" &&
                    icon.GetType().GetProperty("Glyph")?.GetValue(icon) is string { Length: > 0 } glyph &&
                    icon.GetType().GetProperty("FontFamily")?.GetValue(icon) is FontFamily font &&
                    font.GetTypefaces().Any(face => face.TryGetGlyphTypeface(out var typeface) &&
                        typeface.CharacterToGlyphMap.ContainsKey(char.ConvertToUtf32(glyph, 0))),
                    $"{name} uses a WPF UI symbol and has a usable glyph font");
            }
            baseline.Close();

            var root = Path.Combine(Path.GetFullPath(args[0]), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            var workspaceFile = Path.Combine(root, "workspace.json");
            var projectA = Path.Combine(root, "电车.subtitleforge.json");
            var projectB = Path.Combine(root, "陶艺.subtitleforge.json");
            var cue = new SubtitleData(Guid.NewGuid(), 1200, 2400, "駅に着いた", "到站了");
            ProjectFiles.Save(projectA, new(1, null, 10000, 1500, "Bilingual", [cue]));
            ProjectFiles.Save(projectB, new(1, "missing.mp4", 6000, 0, "Bilingual", []));

            var window = CreateWindow(workspaceFile);
            OpenProject(window, projectA);
            Ensure(Page(window, "EditorPage") && Control<DataGrid>(window, "SubtitleTable").Items.Count == 1,
                "Opening a v1 project switches to the editor and loads its subtitles");
            Ensure(Control<Slider>(window, "Playhead").Value == 1.5, "Project restores its saved playback position");
            Control<Slider>(window, "Playhead").Value = 3;
            Click(window, "LibraryNav");
            var featured = Control<Border>(window, "ResumeProject").DataContext;
            Ensure(featured?.GetType().GetProperty("ResumeDetail")?.GetValue(featured) is string detail && detail.EndsWith("00:03"),
                "Continue editing reflects the current playback position before closing the application");
            Ensure(Control<ItemsControl>(window, "LibraryCards").Items.Count == 2,
                "Library includes a pre-existing project in the project folder and the opened project only once");
            Click(window, "EditorNav");
            Control<Slider>(window, "Playhead").Value = 1.5;
            var export = Path.Combine(root, "电车.srt");
            File.WriteAllText(export, SubtitleFile.Write([cue], true));
            typeof(MainWindow).GetMethod("RememberExport", PrivateInstance)!.Invoke(window, [export]);
            Click(window, "LibraryNav");
            Control<ComboBox>(window, "LibraryFilter").SelectedIndex = 3;
            Ensure(Control<ItemsControl>(window, "LibraryCards").Items.Count == 1, "A matching SRT export appears under exported projects");
            ProjectFiles.Save(projectA, new(1, null, 10000, 1500, "Bilingual", [cue with { Translation = "旧导出中没有这段译文" }]));
            Click(window, "EditorNav");
            Click(window, "LibraryNav");
            Ensure(Control<ItemsControl>(window, "LibraryCards").Items.Count == 0, "Changing subtitles invalidates the exported status");
            ProjectFiles.Save(projectA, new(1, null, 10000, 1500, "Bilingual", [cue]));
            Control<ComboBox>(window, "LibraryFilter").SelectedIndex = 0;
            Control<TextBox>(window, "LibrarySearch").Text = "陶艺";
            Ensure(Control<ItemsControl>(window, "LibraryCards").Items.Count == 1, "Project search filters the real list");
            Control<ComboBox>(window, "LibraryFilter").SelectedIndex = 2;
            Ensure(Control<ItemsControl>(window, "LibraryCards").Items.Count == 0, "Status filter combines with search");
            Click(window, "TasksNav");
            Ensure(Page(window, "TasksPage") && !Page(window, "EditorPage"), "Tasks open on a separate page");
            Click(window, "SettingsNav");
            Control<ComboBox>(window, "SettingsPreview").SelectedIndex = 2;
            Click(window, "EditorNav");
            Ensure(Control<RadioButton>(window, "TranslationChoice").IsChecked == true, "Preview setting reaches the editor");
            Ensure(Control<DataGrid>(window, "SubtitleTable").Items.Count == 1, "Switching pages keeps the editor document");
            window.Close();

            window = CreateWindow(workspaceFile);
            Ensure(Control<ItemsControl>(window, "LibraryCards").Items.Count == 2, "Library remembers projects after restart");
            Click(window, "ResumeProjectButton");
            Ensure(Page(window, "EditorPage") && Control<Slider>(window, "Playhead").Value == 1.5,
                "Continue editing reopens the most recently used project at its saved position");
            Click(window, "LibraryNav");
            Click(window, "NewProjectButton");
            Ensure(Page(window, "EditorPage") && Control<DataGrid>(window, "SubtitleTable").Items.Count == 0,
                "New project starts with an empty editor");
            Ensure(ProjectFiles.Load(projectA).Cues.Single() == cue, "Creating a new project preserves saved subtitles");
            if (args.Length >= 2)
            {
                var previews = Path.GetFullPath(args[1]);
                Directory.CreateDirectory(previews);
                RenderPreview(window, Path.Combine(previews, "Editor.png"), 1140, 680);
                Click(window, "LibraryNav");
                RenderPreview(window, Path.Combine(previews, "Library.png"), 1440, 850);
                Click(window, "SettingsNav");
                RenderPreview(window, Path.Combine(previews, "Settings.png"), 1140, 680);
            }
            window.Close();

            var sharedState = Path.Combine(root, "shared.json");
            var emptyFolder = Path.Combine(root, "outside");
            Directory.CreateDirectory(emptyFolder);
            var firstWindow = CreateWindow(sharedState, emptyFolder);
            var secondWindow = CreateWindow(sharedState, emptyFolder);
            OpenProject(firstWindow, projectA);
            OpenProject(secondWindow, projectB);
            firstWindow.Close();
            secondWindow.Close();
            var restarted = CreateWindow(sharedState, emptyFolder);
            Ensure(Control<ItemsControl>(restarted, "LibraryCards").Items.Count == 2,
                "Two windows add their projects to the shared library without overwriting each other");
            restarted.Close();
            VerifySubtitleEditor(root, cue);
            BitmapSource? sampleCover = null;
            if (args.Length > 2)
            {
                var thumbnail = typeof(MainWindow).Assembly.GetType("SubtitleForge.ProjectThumbnail")!
                    .GetMethod("Read", BindingFlags.Static | BindingFlags.NonPublic)!;
                sampleCover = Task.Run(() => (BitmapSource?)thumbnail.Invoke(null, [Path.GetFullPath(args[2])])).GetAwaiter().GetResult();
                Ensure(sampleCover is { PixelWidth: > 0, PixelHeight: > 0, IsFrozen: true },
                    "A real local video yields a thumbnail that can be shown on the UI thread");
            }
            VerifySeries(root, cue, args.Length >= 2 ? Path.GetFullPath(args[1]) : null, sampleCover);
            VerifyProjectActions(root, cue);
            VerifyTaskHistoryDeletion(root, cue);
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }

    private static MainWindow CreateWindow(string path, string? projectFolder = null) =>
        (MainWindow)Activator.CreateInstance(typeof(MainWindow), PrivateInstance, null, [path, projectFolder ?? Path.GetDirectoryName(path)!], null)!;

    private static void VerifySubtitleEditor(string root, SubtitleData cue)
    {
        var folder = Path.Combine(root, "subtitle-editor");
        Directory.CreateDirectory(folder);
        var workspace = Path.Combine(folder, "workspace.json");
        var project = Path.Combine(folder, "range.subtitleforge.json");
        ProjectFiles.Save(project, new(1, null, 10000, 0, "Bilingual",
            [cue, cue with { Id = Guid.NewGuid(), StartMs = 2400, EndMs = 3600 },
             cue with { Id = Guid.NewGuid(), StartMs = 3600, EndMs = 4800 }]));

        var window = CreateWindow(workspace);
        window.Show();
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.Loaded);
        Click(window, "SettingsNav");
        window.UpdateLayout();
        var mode = Control<ComboBox>(window, "SettingsTranslationMode");
        Ensure(Page(window, "SettingsPage") && mode.IsVisible && mode.SelectedIndex == 0,
            "New workspaces start in General translation mode in Settings");
        mode.SelectedIndex = 1;
        var recognizer = Control<ComboBox>(window, "SettingsSpeechRecognizer");
        Ensure(recognizer.IsVisible && recognizer.SelectedValue is "whisper" && recognizer.Items.Count == 2,
            "Existing workspaces can choose Qwen and default to Whisper");
        recognizer.SelectedValue = "qwen";
        Ensure(Control<TextBlock>(window, "SettingsSpeechModel").Text.Contains("Qwen3-ASR-1.7B"),
            "Choosing Qwen updates the local model status");
        var device = Control<ComboBox>(window, "SettingsSpeechDevice");
        Ensure(device.IsVisible && device.SelectedValue is "auto" && device.Items.Count == 3,
            "Existing workspaces default to automatic speech recognition device selection");
        device.SelectedValue = "cpu";
        var translationDevice = Control<ComboBox>(window, "SettingsTranslationDevice");
        Ensure(translationDevice.IsVisible && translationDevice.SelectedValue is "auto" && translationDevice.Items.Count == 3,
            "Existing workspaces default to automatic translation device selection");
        translationDevice.SelectedValue = "cuda";
        window.Close();
        window = CreateWindow(workspace);
        Ensure(Control<ComboBox>(window, "SettingsTranslationMode").SelectedIndex == 1,
            "The ASMR setting survives reopening the workspace");
        Ensure(Control<ComboBox>(window, "SettingsSpeechDevice").SelectedValue is "cpu",
            "The speech recognition device survives reopening the workspace");
        Ensure(Control<ComboBox>(window, "SettingsSpeechRecognizer").SelectedValue is "qwen",
            "The speech recognition model survives reopening the workspace");
        Ensure(Control<ComboBox>(window, "SettingsTranslationDevice").SelectedValue is "cuda",
            "Translation and speech recognition devices persist independently");
        OpenProject(window, project);
        window.Show();
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.Loaded);
        window.UpdateLayout();

        var table = Control<DataGrid>(window, "SubtitleTable");
        var rows = table.Items.Cast<SubtitleRow>().ToArray();
        var translate = Control<Button>(window, "TranslateAction");
        var translateLabel = Control<TextBlock>(window, "TranslateActionLabel");
        Ensure(translate.IsEnabled && translateLabel.Text == "全部重译",
            "Projects with completed translations still offer a bulk retranslation");
        var beforeRetranslation = rows.Select(row => row.Snapshot()).ToArray();
        InspectDialog(window, () => Click(window, "TranslateAction"), dialog =>
        {
            Ensure(dialog.Title == "全部重译" &&
                Descendants(dialog).OfType<Button>().Any(button => Equals(button.Content, "全部重译")) &&
                Descendants(dialog).OfType<Button>().Single(button => button.IsDefault).Content is "取消",
                "Bulk retranslation requires confirmation and defaults to cancel");
        });
        Ensure(rows.Select(row => row.Snapshot()).SequenceEqual(beforeRetranslation),
            "Closing the retranslation confirmation preserves all existing subtitles");
        var first = (DataGridRow)table.ItemContainerGenerator.ContainerFromIndex(0);
        var second = (DataGridRow)table.ItemContainerGenerator.ContainerFromIndex(1);
        var third = (DataGridRow)table.ItemContainerGenerator.ContainerFromIndex(2);
        Click(window, "RevisionRangeButton");
        var hint = Control<TextBlock>(window, "RevisionRangeHint");
        Ensure(hint.IsVisible && hint.Text.Contains("行号"), "Entering range selection shows a prompt beside the table");
        ClickNumber(third);
        ClickNumber(second);
        var rangeFill = window.FindResource("RevisionRangeFill");
        Ensure(hint.Text.Contains("2～3") && rows.Select(row => row.IsRevisionSelected).SequenceEqual(new[] { false, true, true }) &&
            Descendants(second).OfType<DataGridCell>().All(cell => Equals(cell.Background, rangeFill)) &&
            Descendants(third).OfType<DataGridCell>().All(cell => Equals(cell.Background, rangeFill)) &&
            Descendants(first).OfType<DataGridCell>().All(cell => !Equals(cell.Background, rangeFill)),
            "Choosing a range in reverse highlights every cell in exactly those rows and shows the bounds");
        Click(window, "RevisionRangeCancelButton");
        Ensure(!hint.IsVisible && rows.All(row => !row.IsRevisionSelected), "Cancelling clears the range prompt and highlighting");

        table.SelectedItem = rows[0];
        var menu = third.ContextMenu ?? throw new InvalidOperationException("Subtitle rows must expose a context menu");
        menu.PlacementTarget = third;
        menu.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
        var actions = menu.Items.OfType<MenuItem>().ToArray();
        Ensure(actions.Any(item => Equals(item.Header, "重新翻译此行")) &&
            !Descendants(third).OfType<Button>().Any(button => Equals(button.Content, "↻")),
            "The row menu offers retranslation and replaces the inline button");
        actions.Single(item => Equals(item.Header, "删除此行")).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Ensure(table.Items.Count == 2 && table.Items.Contains(rows[0]) && !table.Items.Contains(rows[2]),
            "The menu acts on the right-clicked row even when a different row is selected");

        var before = rows[0].Snapshot();
        table.SelectedItem = rows[0];
        InspectDialog(window, () => Click(window, "TimingButton"), dialog =>
        {
            Ensure(dialog.Title == "修改字幕时间", "The timing editor opens in the shared dialog");
            CloseDialogChrome(dialog);
        });
        Ensure(rows[0].Snapshot() == before, "Closing the timing dialog keeps the original timecodes");

        var preview = (Window)Activator.CreateInstance(typeof(RevisionPreviewWindow), PrivateInstance, null,
            [1, new[] { before }, new[] { "预览译文" }, (Func<CancellationToken, Task<string[]>>)(_ => Task.FromResult(new[] { "自然译文" })),
                CancellationToken.None], null)!;
        preview.Owner = window;
        bool? applied = null;
        InspectDialog(window, () => applied = preview.ShowDialog(), dialog =>
        {
            Ensure(dialog.Title == "译文预览" && dialog.ResizeMode == ResizeMode.CanResize,
                "The revision preview uses the shared dialog and can still be resized");
            CloseDialogChrome(dialog);
        });
        Ensure(applied != true, "Closing the revision preview does not apply a candidate");

        var message = typeof(MainWindow).GetMethod("ShowAppMessage", PrivateInstance)!;
        MessageBoxResult answer = MessageBoxResult.None;
        InspectDialog(window, () => answer = (MessageBoxResult)message.Invoke(window,
            ["删除这个系列？", "删除系列", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No, null, null])!,
            dialog =>
            {
                Ensure(Descendants(dialog).OfType<Button>().Single(button => button.IsDefault).Content is "否",
                    "A delete confirmation gives keyboard focus to the negative choice");
                CloseDialogChrome(dialog);
            });
        Ensure(answer == MessageBoxResult.No, "Closing a delete confirmation returns the negative choice");
        InspectDialog(window, () => answer = (MessageBoxResult)message.Invoke(window,
            ["导入字幕？", "导入 SRT", MessageBoxButton.OKCancel, MessageBoxImage.Information, MessageBoxResult.None, null, null])!,
            dialog => Descendants(dialog).OfType<Button>().Single(button => button.IsDefault)
                .RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)));
        Ensure(answer == MessageBoxResult.OK, "Choosing the default import action confirms the message");
        window.Close();

        static void ClickNumber(DataGridRow row) => Descendants(row).OfType<Button>()
            .Single(button => button.Name == "RevisionNumberButton").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    }

    private static void VerifySeries(string root, SubtitleData cue, string? previews, BitmapSource? sampleCover)
    {
        var folder = Path.Combine(root, "series");
        Directory.CreateDirectory(folder);
        var workspace = Path.Combine(folder, "workspace.json");
        var episode2 = Path.Combine(folder, "第 2 集.subtitleforge.json");
        var episode10 = Path.Combine(folder, "第 10 集.subtitleforge.json");
        var bonus = Path.Combine(folder, "番外.subtitleforge.json");
        var single = Path.Combine(folder, "独立视频.subtitleforge.json");
        foreach (var path in new[] { episode2, episode10, bonus, single })
            ProjectFiles.Save(path, new(1, null, 10000, 1500, "Bilingual", [cue]));
        var originalFiles = new[] { episode2, episode10, bonus, single }.ToDictionary(path => path, File.ReadAllText);
        File.WriteAllText(workspace, JsonSerializer.Serialize(new
        {
            ProjectFolder = folder, RecentProjects = new[] { episode10 }, FavoriteProjects = new[] { episode2 },
            Series = new[]
            {
                new
                {
                    Id = Guid.NewGuid(), Name = "车站系列",
                    Episodes = new[] { new { ProjectPath = episode10, Number = (int?)10 },
                        new { ProjectPath = bonus, Number = (int?)null }, new { ProjectPath = episode2, Number = (int?)2 } }
                }
            }
        }));

        var window = CreateWindow(workspace);
        var projects = Control<ItemsControl>(window, "LibraryCards");
        var groups = Control<ItemsControl>(window, "LibrarySeriesCards");
        var view = Control<ComboBox>(window, "LibraryView");
        var search = Control<TextBox>(window, "LibrarySearch");
        Ensure(view.SelectedIndex == 0 && groups.Items.Count == 1 && projects.Items.Count == 1,
            "Grouped library opens with one series and only unfiled projects visible");
        var group = groups.Items[0];
        var coverProject = group.GetType().GetProperty("CoverProject")?.GetValue(group);
        Ensure(coverProject is not null && ReadPath(coverProject) == episode2,
            "The cover is taken from the first sorted episode");
        search.Text = "车站";
        Ensure(groups.Items.Count == 1, "Search can find a series by name");
        search.Text = "第 10 集";
        Ensure(projects.Items.Count == 1 && ReadPath(projects.Items[0]) == episode10,
            "Search can open an episode directly without opening the series");
        search.Clear();
        view.SelectedIndex = 1;
        Ensure(groups.Items.Count == 0 && projects.Items.Count == 4, "The flat view lists every project once");
        view.SelectedIndex = 0;
        var button = new Button { DataContext = group };
        typeof(MainWindow).GetMethod("OpenLibrarySeries", PrivateInstance)!.Invoke(window, [button, new RoutedEventArgs()]);
        Ensure(projects.Items.Cast<object>().Select(ReadPath).SequenceEqual(new[] { episode2, episode10, bonus }),
            "The series lists episodes numerically, followed by unnumbered projects");
        var overviewHeader = Control<DockPanel>(window, "LibraryOverviewHeader");
        var count = Control<TextBlock>(window, "LibraryCount");
        search.ApplyTemplate();
        var searchHint = (TextBlock)search.Template.FindName("SearchHint", search);
        Ensure(overviewHeader.Visibility == Visibility.Collapsed && count.Visibility == Visibility.Collapsed &&
            Control<TextBlock>(window, "LibrarySeriesSummary").Text == "已收录 3 个项目",
            "Series details show the series title and total without the library header or a duplicate count");
        Ensure(searchHint.Text == "搜索本系列",
            $"The search hint describes the current series (hint: {searchHint.Text}, accessible name: {System.Windows.Automation.AutomationProperties.GetName(search)})");
        var backdrop = Control<Grid>(window, "LibrarySeriesBackdrop");
        var backdropImage = Control<Image>(window, "LibrarySeriesBackdropImage");
        var titleBar = Control<Wpf.Ui.Controls.TitleBar>(window, "WorkspaceTitleBar");
        var breadcrumb = Control<Border>(window, "WorkspaceBreadcrumb");
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.DataBind);
        Ensure(titleBar.Background is SolidColorBrush { Color.A: 0 } &&
            breadcrumb.Background is SolidColorBrush { Color.A: 0 } && breadcrumb.BorderThickness == new Thickness(0),
            $"Series window chrome and breadcrumb are transparent without a divider (cover: {backdrop.Visibility}, title bar: {titleBar.Background}, breadcrumb: {breadcrumb.Background}, divider: {breadcrumb.BorderThickness})");
        Ensure(backdrop.Visibility == Visibility.Visible && ReferenceEquals(backdrop.DataContext, coverProject) &&
            backdropImage.Source is null, "The series background starts with the first episode and a fallback before its cover is ready");
        var cover = sampleCover ?? BitmapSource.Create(2, 2, 96, 96, PixelFormats.Bgra32, null,
            new byte[] { 93, 101, 190, 255, 98, 167, 244, 255, 193, 110, 126, 255, 143, 73, 108, 255 }, 8);
        coverProject!.GetType().GetProperty("Cover")!.SetValue(coverProject, cover);
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.DataBind);
        Ensure(ReferenceEquals(backdropImage.Source, cover), "The backdrop displays the cover when it finishes loading");
        if (previews is not null)
        {
            RenderPreview(window, Path.Combine(previews, "SeriesCover.png"), 1140, 680);
            var favorite = Descendants(projects).OfType<Border>().SingleOrDefault(border =>
                border.Name == "ProjectFavoriteMark" && border.Visibility == Visibility.Visible);
            Ensure(favorite is not null && ReadPath(favorite.DataContext) == episode2,
                "The series shows a favorite star only for the saved favorite episode");
            var episodeBadge = Descendants(projects).OfType<Border>().Single(border =>
                border.Name == "ProjectEpisodeBadge" && ReadPath(border.DataContext) == episode2);
            Ensure(episodeBadge.Visibility == Visibility.Visible &&
                favorite!.TranslatePoint(new Point(favorite.ActualWidth, 0), projects).X <
                episodeBadge.TranslatePoint(new Point(), projects).X,
                "The episode badge sits to the right of the favorite star without overlap");
            Ensure(backdrop.TranslatePoint(new Point(), (UIElement)window.Content).Y == 0,
                "The series cover reaches the top of the window");
            var title = Control<TextBlock>(window, "LibrarySeriesTitle");
            var addProjects = Control<Button>(window, "AddLibrarySeriesProjectsButton");
            var filter = Control<ComboBox>(window, "LibraryFilter");
            var searchBorder = (Border)search.Template.FindName("SearchBorder", search);
            var back = Control<Button>(window, "BackFromLibrarySeriesButton");
            var backSample = BackdropSample(back.Background);
            var actionSample = BackdropSample(addProjects.Background);
            Ensure(ReferenceEquals(backSample.Visual, backdrop) && ReferenceEquals(actionSample.Visual, backdrop) &&
                backSample.Viewbox.X < actionSample.Viewbox.X &&
                ReferenceEquals(BackdropSample(searchBorder.Background).Visual, backdrop) &&
                ReferenceEquals(BackdropSample(filter.Background).Visual, backdrop),
                "Series controls sample different regions of the same cover backdrop");
            var cardBorder = Descendants(projects).OfType<Button>()
                .Select(card => card.Template?.FindName("CardBorder", card)).OfType<Border>().First();
            Ensure(new[] { addProjects.BorderBrush, filter.BorderBrush, searchBorder.BorderBrush, cardBorder.BorderBrush }
                .All(brush => brush is SolidColorBrush { Color.A: 0 }) &&
                cardBorder.Padding == new Thickness(0) && cardBorder.BorderThickness == new Thickness(0),
                "Series actions, inputs and cards have no visible outline at rest");
            Ensure(backdrop.Background is LinearGradientBrush fallback &&
                fallback.GradientStops.All(stop => stop.Color.R >= 210 && stop.Color.G >= 210 && stop.Color.B >= 210) &&
                cardBorder.Background is SolidColorBrush { Color.R: >= 230 } &&
                title.Foreground is SolidColorBrush { Color.R: < 80 },
                "The series uses a light backdrop and frosted cards with dark headings");
            var content = (UIElement)window.Content;
            var priorSample = actionSample.Viewbox;
            content.Measure(new Size(1280, 680));
            content.Arrange(new Rect(0, 0, 1280, 680));
            content.UpdateLayout();
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.Render);
            Ensure(actionSample.Viewbox.X > priorSample.X, "Resizing the series page realigns the glass region");
            content.Measure(new Size(1140, 390));
            content.Arrange(new Rect(0, 0, 1140, 390));
            content.UpdateLayout();
            var scroller = Control<ScrollViewer>(window, "LibraryPage");
            var searchSample = BackdropSample(searchBorder.Background);
            var beforeScroll = searchSample.Viewbox.Y;
            scroller.ScrollToVerticalOffset(32);
            content.UpdateLayout();
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.Render);
            Ensure(scroller.VerticalOffset > 0 && searchSample.Viewbox.Y < beforeScroll,
                "Scrolling realigns the glass sampling region with the visible cover");
            scroller.ScrollToTop();
            content.Measure(new Size(1140, 680));
            content.Arrange(new Rect(0, 0, 1140, 680));
            var shortTitle = title.Text;
            title.Text = string.Concat(Enumerable.Repeat(shortTitle, 20));
            content.UpdateLayout();
            Ensure(title.TranslatePoint(new Point(title.ActualWidth, 0), content).X <=
                   addProjects.TranslatePoint(new Point(), content).X && Equals(title.ToolTip, title.Text),
                "Long series titles leave room for actions and expose the full name");
            title.Text = shortTitle;
        }
        search.Text = "第 10 集";
        Ensure(count.Visibility == Visibility.Visible && count.Text == "找到 1 个项目",
            "Series searches show the matching project count");
        Control<ComboBox>(window, "LibraryFilter").SelectedIndex = 1;
        Ensure(count.Text == "找到 0 个项目", "Series status filters update the matching count");
        Ensure(ReferenceEquals(backdropImage.Source, cover), "Search and status filters keep the series cover fixed");
        Click(window, "BackFromLibrarySeriesButton");
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.DataBind);
        Ensure(overviewHeader.Visibility == Visibility.Visible && count.Visibility == Visibility.Visible &&
            searchHint.Text == "搜索系列或项目", "Returning restores library actions and the library search hint");
        Ensure(backdrop.Visibility == Visibility.Collapsed, "Returning to the library closes the series background");
        Ensure(ReferenceEquals(titleBar.Background, window.FindResource("Deck")) &&
            ReferenceEquals(breadcrumb.Background, window.FindResource("Deck")),
            "Returning restores the standard title bar and breadcrumb");
        typeof(MainWindow).GetMethod("OpenLibrarySeries", PrivateInstance)!.Invoke(window, [button, new RoutedEventArgs()]);
        Click(window, "TasksNav");
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.DataBind);
        Ensure(backdrop.Visibility == Visibility.Collapsed && ReferenceEquals(titleBar.Background, window.FindResource("Deck")),
            "Leaving the library directly restores the normal title bar");
        Click(window, "LibraryNav");
        Click(window, "ResumeProjectButton");
        Ensure(ReadPath(Control<Border>(window, "ResumeProject").DataContext) == episode10 && Page(window, "EditorPage") &&
            Control<Slider>(window, "Playhead").Value == 1.5, "Continue editing still opens the exact recent episode");

        window.Width = 1140;
        window.Height = 680;
        window.Show();
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.Loaded);
        Click(window, "LibraryNav");
        RunSeriesDialog(() => Click(window, "NewLibrarySeriesButton"), dialog =>
        {
            ((TextBox)dialog.FindName("NameBox")).Text = "外拍系列";
            ChooseEpisode(dialog, bonus, "2");
            ChooseEpisode(dialog, single, "");
        });
        Ensure(groups.Items.Count == 2 && projects.Items.Count == 0 && CoverPath("外拍系列") == bonus,
            "Creating a series can collect several projects, including an episode moved from another series");
        var secondSeries = FindGroup("外拍系列");
        var secondSeriesId = (Guid)secondSeries.GetType().GetProperty("Id")!.GetValue(secondSeries)!;
        typeof(MainWindow).GetMethod("OpenLibrarySeries", PrivateInstance)!.Invoke(window, [new Button { DataContext = secondSeries }, new RoutedEventArgs()]);
        window.UpdateLayout();
        var dragPoint = titleBar.PointToScreen(new Point(titleBar.ActualWidth / 2, titleBar.ActualHeight / 2));
        var packedPoint = (ushort)(int)dragPoint.X | (ushort)(int)dragPoint.Y << 16;
        var hwnd = new System.Windows.Interop.WindowInteropHelper(window).Handle;
        Ensure(SendMessage(hwnd, 0x84, 0, packedPoint) == 2, "Windows detects the transparent title bar as draggable caption");
        titleBar.TemplateButtonCommand.Execute(Wpf.Ui.Controls.TitleBarButtonType.Minimize);
        Ensure(window.WindowState == WindowState.Minimized, "The transparent title bar still minimizes the window");
        titleBar.TemplateButtonCommand.Execute(Wpf.Ui.Controls.TitleBarButtonType.Restore);
        titleBar.TemplateButtonCommand.Execute(Wpf.Ui.Controls.TitleBarButtonType.Maximize);
        Ensure(window.WindowState == WindowState.Maximized, "The transparent title bar still maximizes the window");
        titleBar.TemplateButtonCommand.Execute(Wpf.Ui.Controls.TitleBarButtonType.Restore);
        System.Windows.Input.Keyboard.Focus(search);
        Ensure(search.IsKeyboardFocused && ((Border)search.Template.FindName("SearchBorder", search)).BorderBrush
            is SolidColorBrush { Color: var focusColor } && focusColor == Color.FromRgb(117, 106, 96),
            "The series search shows a clear keyboard focus ring");
        RunSeriesDialog(() => Click(window, "AddLibrarySeriesProjectsButton"), dialog => ChooseEpisode(dialog, episode10, "1"));
        Ensure(projects.Items.Cast<object>().Select(ReadPath).SequenceEqual(new[] { episode10, bonus, single }),
            "Adding an earlier episode places it first in the series");
        Ensure(ReadPath(backdrop.DataContext) == episode10, "Changing the first episode updates the series backdrop source");
        var singleCard = projects.Items.Cast<object>().Single(card => ReadPath(card) == single);
        RunSeriesDialog(() => InvokeForProject("EditLibraryEpisode", singleCard), dialog => ChooseEpisode(dialog, single, "1"));
        Ensure(projects.Items.Cast<object>().Select(ReadPath).SequenceEqual(new[] { single, episode10, bonus }),
            "Changing an episode number preserves the original join order for tied numbers");
        InvokeForProject("RemoveLibraryEpisode", projects.Items[0]);
        RunSeriesDialog(() => Click(window, "RenameLibrarySeriesButton"),
            dialog => ((TextBox)dialog.FindName("NameBox")).Text = "外拍合集");
        Click(window, "BackFromLibrarySeriesButton");
        Ensure(projects.Items.Count == 1 && ReadPath(projects.Items[0]) == single && CoverPath("外拍合集") == episode10,
            "Removing an episode returns it to the library and the cover follows the current first episode");
        if (previews is not null)
        {
            RenderPreview(window, Path.Combine(previews, "LibrarySeries.png"), 1140, 680);
            typeof(MainWindow).GetMethod("OpenLibrarySeries", PrivateInstance)!
                .Invoke(window, [new Button { DataContext = FindGroup("外拍合集") }, new RoutedEventArgs()]);
            RenderPreview(window, Path.Combine(previews, "SeriesEpisodes.png"), 1140, 680);
            Click(window, "BackFromLibrarySeriesButton");
        }
        RunSeriesDialog(() =>
        {
            window.UpdateLayout();
            var actions = Descendants(projects).OfType<Button>().Single(control => Equals(control.Content, "⋯"));
            actions.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            var menu = actions.ContextMenu;
            var move = (MenuItem)menu.Items[0];
            menu.IsOpen = false;
            move.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        }, dialog =>
        {
            var target = (ComboBox)dialog.FindName("TargetSeries");
            target.SelectedItem = target.Items.Cast<object>().Single(item =>
                Equals(item.GetType().GetProperty("Name")!.GetValue(item), "外拍合集"));
        });
        Ensure(projects.Items.Count == 0 && CoverPath("外拍合集") == episode10,
            "The project-card menu can file a single project without changing the first episode");
        window.Close();
        window = CreateWindow(workspace);
        groups = Control<ItemsControl>(window, "LibrarySeriesCards");
        projects = Control<ItemsControl>(window, "LibraryCards");
        Ensure(groups.Items.Count == 2 && CoverPath("外拍合集") == episode10, "Series and episode numbers survive reopening");
        typeof(MainWindow).GetMethod("DeleteSeries", PrivateInstance)!.Invoke(window, [secondSeriesId]);
        Ensure(groups.Items.Count == 1 && projects.Items.Count == 3 &&
            originalFiles.All(pair => File.ReadAllText(pair.Key) == pair.Value),
            "Deleting a series keeps every original project and returns its episodes to the library");
        window.Close();

        static string? ReadPath(object card) => (string?)card.GetType().GetProperty("Path")?.GetValue(card);

        static VisualBrush BackdropSample(Brush brush) =>
            brush is DrawingBrush { Drawing: DrawingGroup group } &&
                group.Children.FirstOrDefault() is GeometryDrawing { Brush: VisualBrush sample }
                ? sample : throw new InvalidOperationException("Expected a local visual sample inside the glass brush");

        object FindGroup(string name) => groups.Items.Cast<object>().Single(card =>
            Equals(card.GetType().GetProperty("Name")!.GetValue(card), name));

        string? CoverPath(string name)
        {
            var card = FindGroup(name);
            return card.GetType().GetProperty("CoverProject")!.GetValue(card) is { } cover ? ReadPath(cover) : null;
        }

        void InvokeForProject(string action, object card) => typeof(MainWindow).GetMethod(action, PrivateInstance)!
            .Invoke(window, [new MenuItem { DataContext = card }, new RoutedEventArgs()]);

        static void ChooseEpisode(LibrarySeriesDialog dialog, string path, string number)
        {
            var picker = (ItemsControl)dialog.FindName("ProjectChoices");
            var check = Descendants(picker).OfType<CheckBox>().Single(control => ReadPath(control.DataContext) == path);
            check.SetCurrentValue(ToggleButton.IsCheckedProperty, true);
            var numberBox = Descendants(picker).OfType<TextBox>().Single(control => ReadPath(control.DataContext) == path);
            numberBox.SetCurrentValue(TextBox.TextProperty, number);
        }

        void RunSeriesDialog(Action open, Action<LibrarySeriesDialog> fill)
        {
            InspectDialog(window, open, dialog =>
            {
                if (previews is not null && dialog.Title == "新建系列")
                    SavePreview(dialog, Path.Combine(previews, "SeriesDialog.png"), (int)Math.Ceiling(dialog.ActualWidth),
                        (int)Math.Ceiling(dialog.ActualHeight));
                fill((LibrarySeriesDialog)dialog);
                Descendants(dialog).OfType<Button>().Single(button => button.IsDefault)
                    .RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                if (dialog.IsVisible)
                    throw new InvalidOperationException(((TextBlock)dialog.FindName("ErrorText")).Text);
            });
        }
    }

    private static void InspectDialog(MainWindow owner, Action open, Action<Window> inspect)
    {
        Exception? failure = null;
        var pending = owner.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
        {
            var dialog = owner.OwnedWindows.Cast<Window>().Single(window => window.IsVisible);
            try
            {
                dialog.UpdateLayout();
                VerifyDialogChrome(dialog);
                inspect(dialog);
            }
            catch (Exception error)
            {
                failure = error;
            }
            finally
            {
                if (dialog.IsVisible)
                    dialog.Close();
            }
        }));
        open();
        if (pending.Abort())
            throw new InvalidOperationException("The expected modal dialog did not open");
        if (failure is not null)
            throw new InvalidOperationException("The modal dialog did not behave as expected", failure);
    }

    private static void CloseDialogChrome(Window dialog) =>
        ((Wpf.Ui.Controls.TitleBar)dialog.Template.FindName("DialogTitleBar", dialog))
            .TemplateButtonCommand.Execute(Wpf.Ui.Controls.TitleBarButtonType.Close);

    private static void VerifyDialogChrome(Window dialog)
    {
        Ensure(dialog is Wpf.Ui.Controls.FluentWindow { ExtendsContentIntoTitleBar: true } &&
            dialog.Template.FindName("DialogTitleBar", dialog) is Wpf.Ui.Controls.TitleBar bar &&
            bar.Title == dialog.Title && Equals(bar.Background, dialog.Background) &&
            Equals(bar.Foreground, dialog.Foreground) && bar.ShowClose,
            "Application dialogs use a chrome bar that matches their content and provides a close button");
    }

    private static void VerifyProjectActions(string root, SubtitleData cue)
    {
        var folder = Path.Combine(root, "project-actions");
        Directory.CreateDirectory(folder);
        var workspace = Path.Combine(folder, "workspace.json");
        var project = Path.Combine(folder, "待删除.subtitleforge.json");
        var other = Path.Combine(folder, "保留.subtitleforge.json");
        var export = Path.Combine(folder, "待删除.srt");
        ProjectFiles.Save(project, new(1, null, 10000, 0, "Bilingual", [cue]));
        ProjectFiles.Save(project, ProjectFiles.Load(project));
        ProjectFiles.Save(other, ProjectFiles.Load(project));
        File.WriteAllText(export, SubtitleFile.Write([cue], true));
        File.WriteAllText(workspace, JsonSerializer.Serialize(new
        {
            ProjectFolder = folder,
            Series = new[] { new { Id = Guid.NewGuid(), Name = "测试系列", Episodes = new[] { new { ProjectPath = project } } } }
        }));

        var window = CreateWindow(workspace);
        OpenProject(window, project);
        Click(window, "LibraryNav");
        var view = Control<ComboBox>(window, "LibraryView");
        view.SelectedIndex = 1;
        window.Show();
        window.UpdateLayout();
        var cards = Control<ItemsControl>(window, "LibraryCards");
        var projectButton = Descendants(cards).OfType<Button>().Single(button => AutomationName(button) == "待删除");
        var dots = Descendants(cards).OfType<Button>().Single(button =>
            Equals(button.Content, "⋯") && ReferenceEquals(button.DataContext, projectButton.DataContext));
        Ensure(projectButton.ContextMenu is not null && Control<Border>(window, "ResumeProject").ContextMenu is not null,
            "Project cards and the resume card offer right-click actions");

        dots.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        ClickMenu(dots.ContextMenu, "收藏作品");
        window.UpdateLayout();
        var stars = Descendants(cards).OfType<Border>().Where(border => border.Name == "ProjectFavoriteMark").ToArray();
        Ensure(stars.Length == 2 && stars.Single(star => star.Visibility == Visibility.Visible) is
            { Child: Wpf.Ui.Controls.SymbolIcon { Symbol: Wpf.Ui.Controls.SymbolRegular.Star24, Filled: true,
                Foreground: SolidColorBrush { Color.R: 255, Color.G: 206, Color.B: 81 } } } visibleStar &&
            ReferenceEquals(visibleStar.DataContext, cards.Items.Cast<object>().Single(card =>
                (string?)card.GetType().GetProperty("Path")?.GetValue(card) == project)),
            "Adding a favorite shows a yellow filled star only on its project card");
        view.SelectedItem = view.Items.Cast<ComboBoxItem>().Single(item => Equals(item.Content, "收藏项目"));
        Ensure(cards.Items.Count == 1, "Favorites show only the selected project");
        window.Close();

        window = CreateWindow(workspace);
        OpenProject(window, project);
        Click(window, "LibraryNav");
        window.Show();
        window.UpdateLayout();
        view = Control<ComboBox>(window, "LibraryView");
        view.SelectedIndex = 2;
        cards = Control<ItemsControl>(window, "LibraryCards");
        Ensure(cards.Items.Count == 1, "Favorites survive reopening");
        window.UpdateLayout();
        projectButton = Descendants(cards).OfType<Button>().Single(button => AutomationName(button) == "待删除");
        var menu = projectButton.ContextMenu;
        void OpenCardMenu()
        {
            menu.PlacementTarget = projectButton;
            menu.IsOpen = true;
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        }
        OpenCardMenu();
        Ensure(menu.Items.OfType<MenuItem>().Any(item => Equals(item.Header, "取消收藏")),
            "The project menu reflects its saved favorite state");
        InspectDialog(window, () => ClickMenu(menu, "删除作品"), dialog =>
        {
            Ensure(dialog.Title == "删除作品" && Descendants(dialog).OfType<TextBlock>().Any(text => text.Text.Contains("待删除")) &&
                Descendants(dialog).OfType<Button>().Any(button => button.IsDefault && button.IsCancel),
                "Deletion names the selected project and defaults to cancel");
            CloseDialogChrome(dialog);
        });
        Ensure(File.Exists(project) && cards.Items.Count == 1, "Cancelling keeps the project and its favorite");
        OpenCardMenu();
        InspectDialog(window, () => ClickMenu(menu, "删除作品"), dialog =>
            Descendants(dialog).OfType<Button>().Single(button => Equals(button.Content, "确定"))
                .RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)));
        Ensure(!File.Exists(project) && File.Exists(project + ".bak") && File.Exists(other) && File.Exists(export) &&
            cards.Items.Count == 0 && Control<DataGrid>(window, "SubtitleTable").Items.Count == 0,
            "Deletion removes only the chosen project, closes its editor document, and refreshes favorites");
        using (var saved = JsonDocument.Parse(File.ReadAllText(workspace)))
            Ensure(saved.RootElement.GetProperty("Series")[0].GetProperty("Episodes").GetArrayLength() == 0 &&
                saved.RootElement.GetProperty("FavoriteProjects").GetArrayLength() == 0,
                "Deletion clears the saved series membership and favorite");
        view.SelectedIndex = 1;
        window.UpdateLayout();
        var otherDots = Descendants(cards).OfType<Button>().Single(button => Equals(button.Content, "⋯"));
        otherDots.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        ClickMenu(otherDots.ContextMenu, "收藏作品");
        view.SelectedIndex = 2;
        window.UpdateLayout();
        otherDots = Descendants(cards).OfType<Button>().Single(button => Equals(button.Content, "⋯"));
        otherDots.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        ClickMenu(otherDots.ContextMenu, "取消收藏");
        Ensure(cards.Items.Count == 0 && File.Exists(other), "Unfavoriting returns to the empty favorites view and keeps the project");
        view.SelectedIndex = 1;
        window.UpdateLayout();
        Ensure(Descendants(cards).OfType<Border>().Single(border => border.Name == "ProjectFavoriteMark").Visibility ==
            Visibility.Collapsed, "Removing the favorite hides the star on the project card");
        window.Close();
        Ensure(!File.Exists(project), "Closing the editor does not recreate a deleted project");

        static string AutomationName(Button button) => System.Windows.Automation.AutomationProperties.GetName(button);

        static void ClickMenu(ContextMenu menu, string header)
        {
            var action = menu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, header));
            menu.IsOpen = false;
            action.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        }
    }

    private static void VerifyTaskHistoryDeletion(string root, SubtitleData cue)
    {
        var folder = Path.Combine(root, "task-history");
        Directory.CreateDirectory(folder);
        var workspace = Path.Combine(folder, "workspace.json");
        var project = Path.Combine(folder, "字幕.subtitleforge.json");
        ProjectFiles.Save(project, new(1, null, 10000, 0, "Bilingual", [cue]));
        var projectContents = File.ReadAllText(project);
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var third = Guid.NewGuid();
        File.WriteAllText(workspace, JsonSerializer.Serialize(new
        {
            ProjectFolder = folder,
            Tasks = new[] { first, second, third }.Select(id => new
            {
                Id = id, Title = "同名视频", Kind = "字幕翻译", Result = "已完成", ProjectPath = project, Finished = DateTime.Now
            })
        }));

        var window = OpenTasks();
        InspectDialog(window, () => Delete(second), dialog =>
        {
            ChooseSkipOption(dialog);
            CloseDialogChrome(dialog);
        });
        Ensure(GetIds().SequenceEqual(new[] { first, second, third }), "Cancelling leaves all task records intact");

        InspectDialog(window, () => Delete(second), dialog =>
        {
            ChooseSkipOption(dialog);
            Confirm(dialog);
        });
        Ensure(GetIds().SequenceEqual(new[] { first, third }), "Confirmation deletes only the matching record ID");

        using (var lockedFile = File.Open(workspace, FileMode.Open, FileAccess.Read, FileShare.Read))
            InspectDialog(window, () => Delete(first), dialog =>
            {
                Ensure(dialog.Title == "无法删除处理记录", "A write failure reports that deletion did not save");
                CloseDialogChrome(dialog);
            });
        Ensure(GetIds().SequenceEqual(new[] { first, third }), "A failed save keeps the history rows available for retry");

        var unexpectedDialog = window.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
        {
            window.OwnedWindows.Cast<Window>().Single(dialog => dialog.IsVisible).Close();
        }));
        Delete(first);
        Ensure(unexpectedDialog.Abort() && GetIds().SequenceEqual(new[] { third }),
            "Following deletions in this opening skip the confirmation");
        window.Close();
        window = OpenTasks();
        Ensure(GetIds().SequenceEqual(new[] { third }), "Deleted task records stay deleted after reopening");
        InspectDialog(window, () => Delete(third), dialog => Confirm(dialog));
        Ensure(GetIds().Length == 0 && Control<TextBlock>(window, "NoTaskHistory").Visibility == Visibility.Visible &&
            File.ReadAllText(project) == projectContents, "Deleting the last record shows the empty state and preserves the project file");
        window.Close();

        MainWindow OpenTasks()
        {
            var owner = CreateWindow(workspace);
            owner.Show();
            owner.Dispatcher.Invoke(() => { }, DispatcherPriority.Loaded);
            Click(owner, "TasksNav");
            owner.UpdateLayout();
            return owner;
        }

        Guid[] GetIds() => Control<ItemsControl>(window, "TaskHistoryList").Items.Cast<object>().Select(RecordId).ToArray();
        static Guid RecordId(object record) => (Guid)record.GetType().GetProperty("Id")!.GetValue(record)!;

        void Delete(Guid id)
        {
            window.UpdateLayout();
            var history = Control<ItemsControl>(window, "TaskHistoryList");
            var button = Descendants(history).OfType<Button>()
                .FirstOrDefault(action => Equals(action.Content, "删除") && RecordId(action.DataContext) == id)
                ?? throw new InvalidOperationException("Missing delete action for the selected task history row");
            button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        }

        static void ChooseSkipOption(Window dialog)
        {
            var box = Descendants(dialog).OfType<CheckBox>().Single();
            Ensure(dialog.Title == "删除处理记录" && !box.IsChecked.GetValueOrDefault(),
                "The deletion confirmation starts with the session option off");
            box.IsChecked = true;
        }

        static void Confirm(Window dialog) => Descendants(dialog).OfType<Button>()
            .Single(button => Equals(button.Content, "确定")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var descendant in Descendants(child))
                yield return descendant;
        }
    }

    private static void OpenProject(MainWindow window, string path) =>
        typeof(MainWindow).GetMethod("OpenProjectFile", PrivateInstance)!.Invoke(window, [path]);

    private static bool Page(MainWindow window, string name) =>
        Control<FrameworkElement>(window, name).Visibility == Visibility.Visible;

    private static T Control<T>(MainWindow window, string name) where T : FrameworkElement =>
        (T)(window.FindName(name) ?? throw new InvalidOperationException($"Missing control {name}"));

    private static void Click(MainWindow window, string name) =>
        Control<ButtonBase>(window, name).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

    private static void RenderPreview(MainWindow window, string path, int width, int height)
    {
        var content = (FrameworkElement)window.Content;
        content.Measure(new Size(width, height));
        content.Arrange(new Rect(0, 0, width, height));
        content.UpdateLayout();
        SavePreview(content, path, width, height);
    }

    private static void SavePreview(Visual visual, string path, int width, int height)
    {
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(path);
        encoder.Save(file);
    }

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern nint SendMessage(nint window, uint message, nint wParam, nint lParam);

    private static void Ensure(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
        Console.WriteLine(message);
    }
}
