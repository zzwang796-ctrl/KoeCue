using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using SubtitleForge;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        var app = new Application();
        app.Resources.MergedDictionaries.Add(new Wpf.Ui.Markup.ThemesDictionary());
        app.Resources.MergedDictionaries.Add(new Wpf.Ui.Markup.ControlsDictionary());
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var projectFolder = Path.GetDirectoryName(Path.GetFullPath(args[1]))!;
        Directory.CreateDirectory(projectFolder);
        var workspacePath = Path.Combine(projectFolder, $"video-qa-{Guid.NewGuid():N}.json");
        var window = (MainWindow)Activator.CreateInstance(typeof(MainWindow), flags, null, [workspacePath, projectFolder], null)!;
        var table = (DataGrid)window.FindName("SubtitleTable");
        var button = (Button)window.FindName("TranslateAction");
        var label = (TextBlock)window.FindName("TranslateActionLabel");
        var status = (TextBlock)window.FindName("StatusText");
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        var clock = Stopwatch.StartNew();
        var stage = 0;
        var mode = args.Length > 2 ? args[2] : "";

        void Finish(int code)
        {
            timer.Stop();
            typeof(MainWindow).GetField("_dirty", flags)!.SetValue(window, false);
            app.Shutdown(code);
        }

        timer.Tick += (_, _) =>
        {
            try
            {
                if (clock.Elapsed > TimeSpan.FromMinutes(3))
                    throw new TimeoutException(status.Text);
                if (stage == 0)
                {
                    Ensure(table.Items.Count == 0 && !button.IsEnabled, "Startup starts empty without a video");
                    typeof(MainWindow).GetMethod("OpenVideoFile", flags)!.Invoke(window, [Path.GetFullPath(args[0])]);
                    stage++;
                }
                else if (stage == 1 && status.Text.StartsWith("视频已打开"))
                {
                    Ensure(table.Items.Count == 0 && button.IsEnabled,
                        $"Video alone enables the translation action ({table.Items.Count} rows, {status.Text})");
                    Ensure(label.Text == "识别并翻译", "Toolbar tells the user that recognition runs first");
                    var emptyAction = (Button)window.FindName("EmptyRecognizeAction");
                    Ensure(emptyAction.IsVisible, "Empty state offers the same action");
                    emptyAction.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                    Ensure(label.Text == "停止识别", "Click starts recognition in the background");
                    ((RadioButton)window.FindName("TasksNav")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                    window.UpdateLayout();
                    var badge = (FrameworkElement)window.FindName("TaskBadge");
                    var activeTask = (FrameworkElement)window.FindName("ActiveTaskPanel");
                    Ensure(badge.IsVisible && activeTask.IsVisible,
                        $"Recognition stays active when switching to the tasks page (badge {badge.Visibility}/{badge.IsVisible}, task {activeTask.Visibility}/{activeTask.IsVisible})");
                    var saved = Path.Combine(projectFolder, "识别中的项目.subtitleforge.json");
                    Ensure(typeof(MainWindow).GetMethod("WriteProject", flags)!.Invoke(window, [saved, false]) is true,
                        "Saving an untitled project during recognition succeeds");
                    if (mode == "cancel")
                        ((Button)window.FindName("StopWorkspaceTaskButton")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                    stage++;
                }
                else if (stage == 2 && label.Text is not ("停止识别" or "停止翻译"))
                {
                    Console.WriteLine(status.Text);
                    Ensure(!((FrameworkElement)window.FindName("TaskBadge")).IsVisible &&
                        ((ItemsControl)window.FindName("TaskHistoryList")).Items.Count == 1,
                        "Ending a real task clears the badge and records its result");
                    var record = ((ItemsControl)window.FindName("TaskHistoryList")).Items[0];
                    Ensure(record.GetType().GetProperty("CanOpen")?.GetValue(record) is true,
                        "History links back to the project first saved while recognition was running");
                    var rows = table.Items.Cast<SubtitleRow>().ToArray();
                    if (mode is "silent" or "cancel")
                    {
                        string expectedStatus = mode == "silent" ? "未识别到人声" : "已停止识别";
                        Ensure(rows.Length == 0 && status.Text.Contains(expectedStatus) && button.IsEnabled,
                            "An empty result keeps the action retryable");
                        Finish(0);
                        return;
                    }
                    foreach (var row in rows)
                        Console.WriteLine($"{row.StartMs} {row.EndMs}: {row.Original} -> {row.Translation}");
                    Ensure(status.Text.Contains("自然字幕"), "Video recognition automatically fills natural subtitles");
                    Ensure(rows.Length > 0 && rows.All(row => row.StartMs >= 0 && row.EndMs > row.StartMs),
                        "Recognition yields editable timed subtitle rows");
                    Ensure(rows.All(row => !string.IsNullOrWhiteSpace(row.Original) && !string.IsNullOrWhiteSpace(row.Translation)),
                        "Each row has both original and translation");
                    Ensure(rows.Any(row => row.Original.Contains("駅") && row.Translation.Contains("站")),
                        "Japanese speech becomes a Chinese subtitle about a station");
                    typeof(MainWindow).GetMethod("WriteSrtFile", BindingFlags.Static | BindingFlags.NonPublic)!
                        .Invoke(null, [Path.GetFullPath(args[1]), rows.Select(row => row.Snapshot()).ToArray()]);
                    Ensure(File.ReadAllText(args[1]).Contains("站"), "Export contains translated subtitles");
                    ((RadioButton)window.FindName("EditorNav")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                    var clip = new SubtitleData(Guid.NewGuid(), 0, 2600, "駅に着いたよ 明日の朝", "现有译文")
                        { RecognitionReview = "待复核" };
                    typeof(MainWindow).GetMethod("ApplyImportedSubtitles", flags)!.Invoke(window, [new[] { clip }]);
                    table.SelectedIndex = 0;
                    var listen = (Button)window.FindName("ListenCueButton");
                    var repeat = (Button)window.FindName("RecognizeCueButton");
                    Ensure(listen.IsEnabled && repeat.IsEnabled, "Linked video enables cue review actions");
                    listen.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                    Ensure(status.Text.Contains("正在回听") &&
                        typeof(MainWindow).GetField("_reviewEndMs", flags)!.GetValue(window) is 2600L,
                        "Relistening plays the selected time interval");
                    var cueHash = typeof(MainWindow).GetMethod("CueHash", BindingFlags.Static | BindingFlags.NonPublic)!;
                    var withoutFlag = clip with { RecognitionReview = null };
                    Ensure(Equals(cueHash.Invoke(null, [new[] { clip }]), cueHash.Invoke(null, [new[] { withoutFlag }])),
                        "Review flags do not change the hash of exported subtitles");
                    stage = 3;
                }
                else if (stage == 3 && status.Text == "已结束回听")
                {
                    var repeat = (Button)window.FindName("RecognizeCueButton");
                    repeat.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                    Ensure(status.Text.StartsWith("正在重识别"), "Cue-level recognition runs as a background task");
                    stage = 4;
                }
                else if (stage == 4 && label.Text != "停止识别")
                {
                    var reviewed = table.Items.Cast<SubtitleRow>().Single();
                    Ensure(status.Text.Contains("已标为核对") && reviewed.ReviewReason is null,
                        "A matching live clip transcript clears the review flag");
                    Ensure(reviewed.StartMs == 0 && reviewed.EndMs == 2600 && reviewed.Translation == "现有译文",
                        "Reviewing an unchanged transcript preserves timing and translation");
                    Finish(0);
                }
            }
            catch (Exception error) { Console.Error.WriteLine(error); Finish(1); }
        };
        window.Loaded += (_, _) => timer.Start();
        return app.Run(window);
    }

    private static void Ensure(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
        Console.WriteLine(message);
    }
}
