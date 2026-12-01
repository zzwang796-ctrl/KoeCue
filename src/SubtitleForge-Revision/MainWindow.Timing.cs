using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace SubtitleForge;

public partial class MainWindow
{
    private void AddCue(object sender, RoutedEventArgs args)
    {
        if (_videoLoaded is not null)
            return;
        CommitEditor();
        long start = _durationMs > 0 ? Math.Min(PositionMs, Math.Max(0, _durationMs - 1000)) : PositionMs;
        long end = _durationMs > 0 ? Math.Min(start + 1800, _durationMs) : start + 1800;
        if (end <= start)
            return;
        var row = new SubtitleRow(Guid.NewGuid(), start, end, "", "");
        _editor.Track(row);
        InsertInTimeOrder(row);
        _editor.Record();
        SelectCue(row);
        SubtitleTable.ScrollIntoView(row, SubtitleTable.Columns[2]);
        SubtitleTable.UpdateLayout();
        SubtitleTable.CurrentCell = new DataGridCellInfo(row, SubtitleTable.Columns[2]);
        SubtitleTable.Focus();
        SubtitleTable.BeginEdit();
    }

    private void RemoveCue(object sender, RoutedEventArgs args)
    {
        CommitEditor();
        if (_videoLoaded is not null || GetActionCue(sender) is not { } row)
            return;
        var index = _editor.Rows.IndexOf(row);
        _editor.Rows.Remove(row);
        _editor.Record();
        if (_editor.Rows.Count > 0)
            SelectCue(_editor.Rows[Math.Min(index, _editor.Rows.Count - 1)]);
        StatusText.Text = "字幕已删除 · Ctrl+Z 可撤销";
    }

    private void InsertInTimeOrder(SubtitleRow row)
    {
        int index = 0;
        while (index < _editor.Rows.Count && _editor.Rows[index].StartMs <= row.StartMs)
            index++;
        _editor.Rows.Insert(index, row);
    }

    private void EditTiming(object sender, RoutedEventArgs args)
    {
        CommitEditor();
        if (_videoLoaded is not null || GetActionCue(sender) is not { } row)
            return;
        PausePlayback();
        var form = new StackPanel { Margin = new Thickness(22) };
        var dialog = CreateWorkspaceDialog("修改字幕时间", 410, form);
        TextBox AddField(string label, long timestamp)
        {
            form.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 0, 0, 5) });
            var box = new TextBox
            {
                Text = SubtitleFile.FormatTime(timestamp, true), Padding = new Thickness(7, 5, 7, 5),
                Margin = new Thickness(0, 0, 0, 12), FontFamily = new FontFamily("Consolas")
            };
            form.Children.Add(box);
            return box;
        }
        var start = AddField("开始时间", row.StartMs);
        var end = AddField("结束时间", row.EndMs);
        var errorText = new TextBlock
        {
            Foreground = (Brush)FindResource("Accent"), TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 12), Visibility = Visibility.Collapsed
        };
        form.Children.Add(errorText);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var buttonStyle = (Style)FindResource("ActionButton");
        var cancel = new Button { Content = "取消", IsCancel = true, Style = buttonStyle, Margin = new Thickness(0, 0, 8, 0) };
        var save = new Button { Content = "确定", IsDefault = true, Style = buttonStyle };
        actions.Children.Add(cancel);
        actions.Children.Add(save);
        form.Children.Add(actions);
        save.Click += (_, _) =>
        {
            if (!SubtitleFile.TryParseTime(start.Text, out var first) || !SubtitleFile.TryParseTime(end.Text, out var last) ||
                last <= first || (_durationMs > 0 && last > _durationMs))
            {
                errorText.Text = "请输入有效的时间码，例如 00:00:03,500。结束时间需晚于开始时间，且在视频范围内。";
                errorText.Visibility = Visibility.Visible;
                return;
            }
            if (row.StartMs != first || row.EndMs != last)
            {
                _editor.Rows.Remove(row);
                row.SetTiming(first, last);
                InsertInTimeOrder(row);
                _editor.Record();
                SelectCue(row);
            }
            dialog.DialogResult = true;
        };
        dialog.Loaded += (_, _) => { Keyboard.Focus(start); start.SelectAll(); };
        dialog.ShowDialog();
    }
}
