using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using SubtitleForge;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        var model = Path.GetFullPath(args[0]);
        var output = Path.GetFullPath(args[1]);
        Directory.CreateDirectory(output);
        var imported = SubtitleFile.Parse("1\n00:00:00,100 --> 00:00:02,000\n駅に着いたよ。\n\n" +
            "2\n00:00:02,200 --> 00:00:05,000\n予約をキャンセルしないでください。\n\n" +
            "3\n00:00:05,100 --> 00:00:07,000\n明日の朝、駅の前で待っていてください。\n\n" +
            "4\n00:00:07,100 --> 00:00:09,000\n田中さんに会ったよ。\n\n" +
            "5\n00:00:09,100 --> 00:00:11,000\nまた来るって。").Cues;
        imported[2] = imported[2] with { Translation = "这是已经校对的人工译文。" };
        var protectedRow = SubtitleRow.FromData(imported[0]);
        protectedRow.Translation = "人工修改";
        Ensure(!SubtitleTranslation.TryApply(protectedRow, imported[0], "待写入的机器译文"), "Prompt result cannot overwrite manual text");
        var changedRow = SubtitleRow.FromData(imported[0]);
        changedRow.Original = "変更した文";
        Ensure(!SubtitleTranslation.TryApply(changedRow, imported[0], "待写入的机器译文"), "Prompt result cannot overwrite changed source");
        var replacedRow = SubtitleRow.FromData(imported[2]);
        Ensure(!SubtitleTranslation.TryApply(replacedRow, imported[2], " ", replaceExisting: true) &&
            replacedRow.Translation == imported[2].Translation, "An empty retranslation result leaves the old translation intact");
        Ensure(SubtitleTranslation.TryApply(replacedRow, imported[2], "新的译文", replaceExisting: true),
            "Bulk retranslation replaces only a translation that still matches the task snapshot");
        Ensure(!SubtitleTranslation.TryApply(replacedRow, imported[2], "延迟结果", replaceExisting: true) &&
            replacedRow.Translation == "新的译文", "A later retranslation result cannot overwrite edits made during translation");

        var parseNumbered = typeof(LocalSubtitleTranslator).GetMethod("ParseNumbered",
            BindingFlags.Static | BindingFlags.NonPublic)!;
        try
        {
            parseNumbered.Invoke(null, ["1. 你好\n2. 再见\n以上是译文。", 2, false, true]);
            throw new InvalidOperationException("Automatic writeback accepted extra model commentary");
        }
        catch (TargetInvocationException error) when (error.InnerException is InvalidDataException)
        {
            Console.WriteLine("Automatic writeback rejects extra model commentary");
        }

        bool asmr = args.Contains("asmr");
        var existingAsmr = new[]
        {
            "そう、それ。", "もしかしなくても", "また逃げようとしたの", "あ、そっか。",
            "喋れないか", "早く答えて"
        };
        if (asmr)
            imported = existingAsmr.Select((text, index) =>
                new SubtitleData(Guid.NewGuid(), index * 2000, (index + 1) * 2000, text, "")).ToArray();

        var longCue = new SubtitleRow(Guid.NewGuid(), 0, 16000, "おいで", "");
        Ensure(longCue.ReviewReason is not null, "A short subtitle across a long span is flagged for listening");

        var boundary = new[] { "そうだね。", "でも、疲れた。", "今日はもういいや。", "お仕置きは", "また明日にしよっか" };
        var boundaryCues = boundary.Select((text, index) =>
            new SubtitleData(Guid.NewGuid(), index * 2000, (index + 1) * 2000, text, "")).ToArray();
        var batchMethod = typeof(MainWindow).GetMethod("GetNaturalSubtitleBatches", BindingFlags.Static | BindingFlags.NonPublic)!;
        var asmrBatches = (IEnumerable<SubtitleData[]>)batchMethod.Invoke(null, [boundaryCues, true, false])!;
        var generalBatches = (IEnumerable<SubtitleData[]>)batchMethod.Invoke(null, [boundaryCues, false, false])!;
        Ensure(asmrBatches.First().Length == 5 && generalBatches.First().Length == 4,
            "ASMR keeps a trailing topic marker with the continuation in the same batch");

        var app = new Application();
        app.Resources.MergedDictionaries.Add(new Wpf.Ui.Markup.ThemesDictionary());
        app.Resources.MergedDictionaries.Add(new Wpf.Ui.Markup.ControlsDictionary());
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var workspacePath = Path.Combine(output, $"srt-qa-{Guid.NewGuid():N}.json");
        var window = (MainWindow)Activator.CreateInstance(typeof(MainWindow), flags, null, [workspacePath, output], null)!;
        var table = (DataGrid)window.FindName("SubtitleTable");
        var button = (Button)window.FindName("TranslateAction");
        var label = (TextBlock)window.FindName("TranslateActionLabel");
        var status = (TextBlock)window.FindName("StatusText");
        var wait = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        var clock = System.Diagnostics.Stopwatch.StartNew();
        bool retranslated = false;
        void Finish(int code)
        {
            wait.Stop();
            window.GetType().GetField("_dirty", flags)!.SetValue(window, false);
            app.Shutdown(code);
        }
        void Guard(Action action)
        {
            try { action(); }
            catch (Exception ex) { Console.Error.WriteLine(ex); Finish(1); }
        }
        void ChooseTranslation(string caption)
        {
            Exception? failure = null;
            var pending = window.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                var dialog = window.OwnedWindows.Cast<Window>().Single(item => item.IsVisible);
                try
                {
                    dialog.UpdateLayout();
                    Descendants(dialog).OfType<Button>().Single(option => Equals(option.Content, caption))
                        .RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                }
                catch (Exception error) { failure = error; }
                finally { if (dialog.IsVisible) dialog.Close(); }
            }));
            button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Ensure(!pending.Abort() && failure is null, $"The translation dialog offers and accepts {caption}");
        }
        wait.Tick += (_, _) => Guard(() =>
        {
            if (clock.Elapsed > TimeSpan.FromSeconds(150))
                throw new TimeoutException(status.Text);
            if (label.Text == "停止翻译")
                return;
            var rows = table.Items.Cast<SubtitleRow>().ToArray();
            Console.WriteLine(status.Text);
            foreach (var row in rows)
                Console.WriteLine($"{row.Original} -> {row.Translation}");
            if (asmr)
            {
                Ensure(rows.All(row => row.Translation.Length > 0 &&
                    !System.Text.RegularExpressions.Regex.IsMatch(row.Translation, @"[\u3041-\u3096\u30a1-\u30fa]")),
                    "ASMR default translation fills every target cue in Chinese");
                Ensure((rows[2].Translation.Contains("逃") || rows[2].Translation.Contains("跑")) &&
                    !new[] { "他", "她" }.Any(rows[2].Translation.Contains),
                    "ASMR binds an omitted listener subject to the ongoing address");
                Ensure((rows[4].Translation.Contains("说话") || rows[4].Translation.Contains("说不了话")) &&
                    new[] { "不", "没", "无法" }.Any(rows[4].Translation.Contains),
                    "ASMR preserves the negative question across the batch boundary");
                Finish(0);
                return;
            }

            if (retranslated)
            {
                Ensure(status.Text.Contains("已重译 5 条") && rows.All(row => !string.IsNullOrWhiteSpace(row.Translation)) &&
                    rows[2].Translation != imported[2].Translation && rows[2].Translation.Contains("明天"),
                    "Bulk retranslation regenerated all five subtitles, including an existing manual translation");
                Ensure(rows.Select(row => row.Snapshot() with { Translation = "" })
                    .SequenceEqual(imported.Select(row => row with { Translation = "" })),
                    "Bulk retranslation preserves source text and timecodes");
                Finish(0);
                return;
            }

            Ensure(rows[0].Translation.Contains("到") && (rows[0].Translation.Contains("站") || rows[0].Translation.Contains("车站")),
                "Real model translated the first Japanese cue");
            Ensure(rows[1].Translation.Contains("取消") && new[] { "不", "勿", "别" }.Any(rows[1].Translation.Contains),
                "Real model retained negation on the second cue");
            Ensure(rows[2].Translation == imported[2].Translation, "The existing manual translation was preserved");
            Ensure(rows[3].Translation.Contains("田中") && rows[4].Translation.Contains("他说") &&
                rows[4].Translation.Contains("再来"), "Bulk natural translation uses the previous cue to resolve the speaker");
            Ensure(status.Text.Contains("自然字幕"), "The default bulk action reports natural subtitles");
            Ensure(rows.Zip(imported).All(pair => pair.First.Id == pair.Second.Id &&
                pair.First.Original == pair.Second.Original && pair.First.StartMs == pair.Second.StartMs &&
                pair.First.EndMs == pair.Second.EndMs), "Default translation preserves source and timecodes");
            Ensure(button.IsEnabled && label.Text == "全部重译", "A completed project offers bulk retranslation");
            typeof(MainWindow).GetMethod("WriteSrtFile", BindingFlags.Static | BindingFlags.NonPublic)!
                .Invoke(null, [Path.Combine(output, "离线实际翻译.srt"), rows.Select(row => row.Snapshot()).ToArray()]);
            wait.Stop();
            ChooseTranslation("全部重译");
            retranslated = true;
            Ensure(label.Text == "停止翻译", "Confirming bulk retranslation starts a cancellable job");
            wait.Start();
        });
        window.Loaded += (_, _) => window.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => Guard(() =>
        {
            var mode = (ComboBox)window.FindName("SettingsTranslationMode");
            Ensure(mode.SelectedIndex == 0, "General translation is selected on a fresh workspace");
            mode.SelectedIndex = asmr ? 1 : 0;
            Ensure(table.Items.Count == 0 && !button.IsEnabled, "The startup remains empty");
            window.GetType().GetMethod("ApplyImportedSubtitles", flags)!.Invoke(window, [imported]);
            window.GetType().GetField("_translationModel", flags)!.SetValue(window, model);
            Ensure(button.IsEnabled, "Imported SRT enables the visible Translate button");
            if (asmr)
                button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            else
                ChooseTranslation("补译缺译");
            Ensure(label.Text == "停止翻译", "Click starts a background job and offers cancellation");
            wait.Start();
        }));
        return app.Run(window);
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            yield return child;
            foreach (var descendant in Descendants(child))
                yield return descendant;
        }
    }

    private static void Ensure(bool condition, string name)
    {
        if (!condition) throw new InvalidOperationException(name);
        Console.WriteLine(name);
    }
}
