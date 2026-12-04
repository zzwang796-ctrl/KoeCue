using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Button = Wpf.Ui.Controls.Button;
using ControlAppearance = Wpf.Ui.Controls.ControlAppearance;
using FluentWindow = Wpf.Ui.Controls.FluentWindow;
using SymbolIcon = Wpf.Ui.Controls.SymbolIcon;
using SymbolRegular = Wpf.Ui.Controls.SymbolRegular;

namespace SubtitleForge;

public partial class MainWindow
{
    private FluentWindow CreateWorkspaceDialog(string title, double width, UIElement content) => new()
    {
        Owner = this,
        WindowStartupLocation = WindowStartupLocation.CenterOwner,
        Title = title,
        Width = width,
        SizeToContent = SizeToContent.Height,
        Style = (Style)FindResource("WorkspaceDialog"),
        Background = (Brush)FindResource("Surface"),
        Foreground = (Brush)FindResource("Ink"),
        BorderBrush = (Brush)FindResource("Rule"),
        Content = content
    };

    private MessageBoxResult ShowAppMessage(string message, string title, MessageBoxButton buttons, MessageBoxImage image,
        MessageBoxResult defaultResult = MessageBoxResult.None, CheckBox? option = null,
        Func<MessageBoxResult, string?>? buttonLabel = null)
    {
        MessageBoxResult[] choices = buttons switch
        {
            MessageBoxButton.YesNo => [MessageBoxResult.Yes, MessageBoxResult.No],
            MessageBoxButton.YesNoCancel => [MessageBoxResult.Yes, MessageBoxResult.No, MessageBoxResult.Cancel],
            MessageBoxButton.OKCancel => [MessageBoxResult.OK, MessageBoxResult.Cancel],
            _ => [MessageBoxResult.OK]
        };
        var dismissal = choices[^1];
        var result = dismissal;
        if (defaultResult == MessageBoxResult.None)
            defaultResult = choices[0];

        var panel = new StackPanel { Margin = new Thickness(24, 20, 24, 18) };
        var body = new DockPanel();
        panel.Children.Add(body);
        var icon = new SymbolIcon
        {
            Symbol = image switch
            {
                MessageBoxImage.Warning => SymbolRegular.Warning24,
                MessageBoxImage.Question => SymbolRegular.QuestionCircle24,
                _ => SymbolRegular.Info24
            },
            Foreground = (Brush)FindResource(image == MessageBoxImage.Warning ? "Quiet" : "Accent"),
            FontSize = 23,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 1, 11, 0)
        };
        DockPanel.SetDock(icon, Dock.Left);
        body.Children.Add(icon);
        body.Children.Add(new ScrollViewer
        {
            MaxHeight = 350,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap }
        });
        if (option is not null)
        {
            option.Margin = new Thickness(34, 14, 0, 0);
            panel.Children.Add(option);
        }

        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 20, 0, 0)
        };
        panel.Children.Add(actions);
        var dialog = CreateWorkspaceDialog(title, 490, panel);
        foreach (var choice in choices)
        {
            var button = new Button
            {
                Content = buttonLabel?.Invoke(choice) ?? (choice switch
                {
                    MessageBoxResult.Yes => "是",
                    MessageBoxResult.No => "否",
                    MessageBoxResult.Cancel => "取消",
                    _ => "确定"
                }),
                IsDefault = choice == defaultResult,
                IsCancel = choice == dismissal,
                Style = (Style)FindResource("WorkspaceButton"),
                Appearance = choice == defaultResult ? ControlAppearance.Primary : ControlAppearance.Secondary,
                MinWidth = 72,
                Margin = new Thickness(8, 0, 0, 0)
            };
            button.Click += (_, _) =>
            {
                result = choice;
                dialog.DialogResult = choice is MessageBoxResult.OK or MessageBoxResult.Yes;
            };
            actions.Children.Add(button);
            if (button.IsDefault)
                dialog.Loaded += (_, _) => button.Focus();
        }
        dialog.ShowDialog();
        return result;
    }
}
