using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SubtitleForge;
using System.IO;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        var app = new Application();
        app.Resources.MergedDictionaries.Add(new Wpf.Ui.Markup.ThemesDictionary());
        app.Resources.MergedDictionaries.Add(new Wpf.Ui.Markup.ControlsDictionary());
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var runFolder = Path.Combine(AppContext.BaseDirectory, "qa", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(runFolder);
        var window = (MainWindow)Activator.CreateInstance(typeof(MainWindow), flags, null,
            [Path.Combine(runFolder, "workspace.json"), runFolder], null)!;
        var table = (DataGrid)window.FindName("SubtitleTable");
        var status = (TextBlock)window.FindName("StatusText");
        var jobLabel = (TextBlock)window.FindName("TranslateActionLabel");
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
        var stage = 0;
        var pendingStop = new TaskCompletionSource<string[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        var cues = new[]
        {
            new SubtitleData(Guid.NewGuid(), 0, 1000, "会議のことだけど。", "人工译文一"),
            new SubtitleData(Guid.NewGuid(), 1000, 2000, "彼が会議に来るとは", "旧译二"),
            new SubtitleData(Guid.NewGuid(), 2000, 3300, "思わなかった。", "旧译三"),
            new SubtitleData(Guid.NewGuid(), 3400, 5000, "後で電話するね。", "人工译文四")
        };

        SubtitleData[] Snapshot() => table.Items.Cast<SubtitleRow>().Select(row => row.Snapshot()).ToArray();
        void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        void Retranslate(int index)
        {
            table.ScrollIntoView(table.Items[index]);
            table.UpdateLayout();
            var row = (DataGridRow)table.ItemContainerGenerator.ContainerFromIndex(index)!;
            var menu = row.ContextMenu;
            menu.PlacementTarget = row;
            menu.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
            var action = menu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "重新翻译此行"));
            Ensure(action.IsEnabled, "The clicked subtitle row offers retranslation");
            action.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        }
        Button RowButton(int index, string name)
        {
            table.ScrollIntoView(table.Items[index]);
            table.UpdateLayout();
            var row = (DataGridRow)table.ItemContainerGenerator.ContainerFromIndex(index)!;
            return Visuals<Button>(row).Single(button => button.Name == name);
        }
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
                if (clock.Elapsed > TimeSpan.FromSeconds(100) || status.Text.StartsWith("未生成候选译文"))
                    throw new TimeoutException($"Stage {stage}: {status.Text}");
                var preview = app.Windows.Cast<Window>().FirstOrDefault(item => item.Title == "译文预览");
                if (stage == 0)
                {
                    ((RadioButton)window.FindName("EditorNav")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                    typeof(MainWindow).GetMethod("ApplyImportedSubtitles", flags)!.Invoke(window, [cues]);
                    typeof(MainWindow).GetField("_translationModel", flags)!.SetValue(window, args[0]);
                    var group = window.FindName("RevisionRangeButton") as Button;
                    Ensure(group is { IsEnabled: true }, "Group action is available in the subtitle panel");
                    Click(group!);
                    Click(RowButton(2, "RevisionNumberButton"));
                    Click(RowButton(1, "RevisionNumberButton"));
                    Ensure(Equals(group!.Content, "合译 2 行"), "Reverse endpoints select a contiguous range");
                    Ensure(table.Items.Cast<SubtitleRow>().Where(row => row.IsRevisionSelected)
                        .Select(row => row.Id).SequenceEqual(cues[1..3].Select(row => row.Id)), "Both target rows are highlighted");
                    Capture(window, Path.Combine(runFolder, "revision-range-preview.png"));
                    Click(group);
                    stage++;
                }
                else if (stage == 1 && preview is not null)
                {
                    var proposals = Visuals<TextBox>(preview).Where(item => item.IsVisible).ToArray();
                    Ensure(proposals.Length == 2 && Snapshot().SequenceEqual(cues), "Group preview leaves existing data intact");
                    var joined = string.Concat(proposals.Select(proposal => proposal.Text));
                    Console.WriteLine(joined);
                    Ensure(joined.Contains("没想到") && joined.Contains("会"), "Context recovers the sentence spanning both lines");
                    var generate = preview.FindName("GenerateNaturalButton") as Button;
                    Ensure(generate is { IsEnabled: true }, "Natural generation is available in the revision preview");
                    proposals[0].Text = "普通候选手改";
                    Click(generate!);
                    Ensure(!((Button)preview.FindName("ApplyRevisionButton")).IsEnabled, "Pending polish prevents an accidental apply");
                    stage = 10;
                }
                else if (stage == 10 && preview is not null)
                {
                    var applyNatural = (Button)preview.FindName("ApplyNaturalButton");
                    if (!applyNatural.IsVisible)
                    {
                        var warning = (TextBlock)preview.FindName("Warning");
                        if (warning.Text.StartsWith("自然字幕生成失败"))
                            throw new InvalidOperationException(warning.Text);
                        return;
                    }
                    var natural = Visuals<TextBox>(preview).Where(item =>
                        item.IsVisible && AutomationProperties.GetName(item) == "自然字幕").ToArray();
                    Ensure(natural.Length == 2 && Snapshot().SequenceEqual(cues), "Both natural rows stay in preview until apply");
                    Ensure(string.Concat(natural.Select(item => item.Text)).Contains("没想到"), "Natural translation keeps the meaning across both source rows");
                    Ensure(Visuals<TextBox>(preview).Any(item => item.IsVisible && item.Text == "普通候选手改"),
                        "Natural generation preserves the edited ordinary candidate");
                    Capture(preview, Path.Combine(runFolder, "revision-translation-preview.png"));
                    natural[0].Text = "已核对译文二";
                    Click(applyNatural);
                    stage = 2;
                }
                else if (stage == 2)
                {
                    var after = Snapshot();
                    Ensure(after[0] == cues[0] && after[3] == cues[3] && after[1].Translation == "已核对译文二" &&
                        after[2].Translation != cues[2].Translation, "Apply replaces only the selected translations");
                    Ensure(after.Zip(cues).All(pair => pair.First with { Translation = pair.Second.Translation } == pair.Second),
                        "Apply keeps source text, row identities and timestamps");
                    var export = Path.Combine(runFolder, "natural-revision.srt");
                    typeof(MainWindow).GetMethod("WriteSrtFile", BindingFlags.Static | BindingFlags.NonPublic)!
                        .Invoke(null, [export, after]);
                    var srt = File.ReadAllText(export);
                    Ensure(srt.Contains("00:00:01,000 --> 00:00:02,000") &&
                        srt.Contains("已核对译文二"), "Export keeps the original timestamps and applied natural text");
                    ApplicationCommands.Undo.Execute(null, window);
                    Ensure(Snapshot().SequenceEqual(cues), "One Undo restores the entire group");
                    table.SelectedIndex = 1;
                    table.UpdateLayout();
                    Retranslate(1);
                    stage++;
                }
                else if (stage == 3 && preview is not null)
                {
                    Ensure(Visuals<TextBox>(preview).Count(item => item.IsVisible) == 1, "Single retranslation previews only the chosen row");
                    Ensure(Snapshot().SequenceEqual(cues), "Single preview leaves existing data intact");
                    var generate = (Button)preview.FindName("GenerateNaturalButton");
                    Click(generate);
                    Click(generate);
                    stage = 30;
                }
                else if (stage == 30 && preview is not null)
                {
                    if (!((Button)preview.FindName("ApplyRevisionButton")).IsEnabled)
                        return;
                    Ensure(((TextBlock)preview.FindName("Warning")).Text == "已停止生成自然字幕" &&
                        Snapshot().SequenceEqual(cues), "Stopping the natural candidate allows continued review without writes");
                    // Simulate a native model load that finishes after its cancellation request.
                    typeof(RevisionPreviewWindow).GetField("_generateNatural", flags)!
                        .SetValue(preview, (Func<CancellationToken, Task<string[]>>)(_ => pendingStop.Task));
                    Click((Button)preview.FindName("GenerateNaturalButton"));
                    preview.Close();
                    stage = 31;
                }
                else if (stage == 31)
                {
                    Ensure(jobLabel.Text == "停止翻译" && Snapshot().SequenceEqual(cues),
                        "Closing a busy preview keeps the job slot until its worker exits");
                    pendingStop.SetResult(["不应写回的测试译文"]);
                    stage = 4;
                }
                else if (stage == 4 && jobLabel.Text != "停止翻译")
                {
                    Ensure(Snapshot().SequenceEqual(cues), "Dismissing a proposal preserves existing work");
                    Retranslate(1);
                    var changed = (SubtitleRow)table.Items[1];
                    changed.BeginEdit();
                    changed.Translation = "生成期间手改的译文";
                    changed.EndEdit();
                    stage++;
                }
                else if (stage == 5 && status.Text.StartsWith("字幕已改动"))
                {
                    Ensure(Snapshot()[1].Translation == "生成期间手改的译文" && preview is null,
                        "A newer edit invalidates the pending candidate");
                    Retranslate(1);
                    Ensure(jobLabel.Text == "停止翻译", "A candidate is generating when a different video begins opening");
                    typeof(MainWindow).GetField("_videoLoaded", flags)!.SetValue(window, (Action<long>)(_ => { }));
                    stage++;
                }
                else if (stage == 6)
                {
                    if (preview is not null)
                        throw new InvalidOperationException("A loading video allowed a stale preview");
                    if (jobLabel.Text == "停止翻译")
                        return;
                    Ensure(Snapshot()[1].Translation == "生成期间手改的译文", "A loading video leaves old subtitles intact");
                    Finish(0);
                }
            }
            catch (Exception error) { Console.Error.WriteLine(error); Finish(1); }
        };
        window.Loaded += (_, _) => timer.Start();
        return app.Run(window);
    }

    private static void Capture(Window window, string destination)
    {
        window.UpdateLayout();
        var visual = (FrameworkElement)window.Content;
        var size = visual.RenderSize;
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(size.Width), (int)Math.Ceiling(size.Height), 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(destination);
        encoder.Save(stream);
    }

    private static IEnumerable<T> Visuals<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is T item)
                yield return item;
            foreach (var itemBelow in Visuals<T>(child))
                yield return itemBelow;
        }
    }

    private static void Ensure(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
        Console.WriteLine(message);
    }
}
