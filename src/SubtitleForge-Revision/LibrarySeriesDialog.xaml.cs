using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace SubtitleForge;

internal sealed record SeriesEpisode(string ProjectPath, int? Number);
internal sealed record SeriesTarget(Guid? Id, string Name);

internal sealed class SeriesProjectChoice(string path, string title, string? currentSeries, bool selected, int? number)
{
    public string Path { get; } = path;
    public string Title { get; } = title;
    public string? CurrentSeries { get; } = currentSeries;
    public bool IsSelected { get; set; } = selected;
    public string NumberText { get; set; } = number?.ToString(CultureInfo.InvariantCulture) ?? "";
}

public partial class LibrarySeriesDialog : Wpf.Ui.Controls.FluentWindow
{
    private readonly SeriesProjectChoice[]? _projects;
    private readonly bool _projectsRequired;

    internal LibrarySeriesDialog(string title, string? name, SeriesProjectChoice[]? projects = null, SeriesTarget[]? targets = null)
    {
        _projects = projects;
        _projectsRequired = targets is not null || name is null;
        InitializeComponent();
        Title = title;
        NameBox.Text = name ?? "";
        NamePanel.Visibility = name is null ? Visibility.Collapsed : Visibility.Visible;
        TargetPanel.Visibility = targets is null ? Visibility.Collapsed : Visibility.Visible;
        ProjectsPanel.Visibility = projects is null ? Visibility.Collapsed : Visibility.Visible;
        if (targets is not null)
        {
            TargetSeries.ItemsSource = targets;
            TargetSeries.SelectedIndex = 0;
        }
        if (projects is not null)
        {
            ProjectChoices.ItemsSource = projects;
            CollectionViewSource.GetDefaultView(projects).Filter = MatchesSearch;
            SearchProjects.Visibility = projects.Length < 2 ? Visibility.Collapsed : Visibility.Visible;
            MoveHint.Visibility = projects.Length < 2 ? Visibility.Collapsed : Visibility.Visible;
            UpdateEmpty();
        }
    }

    internal string? SeriesName => NamePanel.Visibility == Visibility.Visible ? NameBox.Text.Trim() : null;
    internal Guid? TargetId => (TargetSeries.SelectedItem as SeriesTarget)?.Id;
    internal SeriesEpisode[] Episodes { get; private set; } = [];

    private void ChangeTarget(object sender, SelectionChangedEventArgs args) =>
        NamePanel.Visibility = TargetId is null ? Visibility.Visible : Visibility.Collapsed;

    private bool MatchesSearch(object item)
    {
        var project = (SeriesProjectChoice)item;
        var query = SearchProjects.Text.Trim();
        return project.Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            project.CurrentSeries?.Contains(query, StringComparison.OrdinalIgnoreCase) == true;
    }

    private void FilterProjects(object sender, TextChangedEventArgs args)
    {
        if (ProjectChoices?.ItemsSource is null)
            return;
        CollectionViewSource.GetDefaultView(ProjectChoices.ItemsSource).Refresh();
        UpdateEmpty();
    }

    private void UpdateEmpty()
    {
        NoChoices.Visibility = ProjectChoices.Items.IsEmpty ? Visibility.Visible : Visibility.Collapsed;
        ProjectPicker.Visibility = ProjectChoices.Items.IsEmpty ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Confirm(object sender, RoutedEventArgs args)
    {
        if (SeriesName is "")
        {
            ShowError("请输入系列名称。");
            NameBox.Focus();
            return;
        }
        var chosen = _projects?.Where(project => project.IsSelected).ToArray() ?? [];
        if (chosen.Length == 0 && _projectsRequired)
        {
            ShowError("请至少选择一个项目。");
            return;
        }
        var episodes = new List<SeriesEpisode>(chosen.Length);
        foreach (var project in chosen)
        {
            var text = project.NumberText.Trim();
            int? number = null;
            if (text.Length > 0)
            {
                if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) || parsed < 1)
                {
                    ShowError($"「{project.Title}」的集数必须是正整数，也可以留空。");
                    return;
                }
                number = parsed;
            }
            episodes.Add(new SeriesEpisode(project.Path, number));
        }
        Episodes = episodes.ToArray();
        DialogResult = true;
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
    }
}
