using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace SubtitleForge;

public partial class MainWindow
{
    private Guid? _openSeriesId;

    private LibrarySeries? FindOpenSeries() => _workspace.Series.Find(series => series.Id == _openSeriesId);

    private LibrarySeries? FindProjectSeries(string path) =>
        _workspace.Series.Find(series => series.Episodes.Exists(episode => SameProject(episode, path)));

    private static bool SameProject(SeriesEpisode episode, string path) =>
        string.Equals(episode.ProjectPath, path, StringComparison.OrdinalIgnoreCase);

    private void OpenLibrarySeries(object sender, RoutedEventArgs args)
    {
        if (sender is FrameworkElement { DataContext: LibrarySeriesCard card })
        {
            _openSeriesId = card.Id;
            ResetLibrarySeriesView();
        }
    }

    private void BackFromLibrarySeries(object sender, RoutedEventArgs args)
    {
        _openSeriesId = null;
        ResetLibrarySeriesView();
    }

    private void ResetLibrarySeriesView()
    {
        LibrarySearch.Clear();
        LibraryFilter.SelectedIndex = 0;
        ApplyLibraryFilter();
        LibraryPage.ScrollToTop();
    }

    private void ShowLibraryProjectMenu(object sender, RoutedEventArgs args)
    {
        if (sender is ButtonBase { ContextMenu: { } menu, DataContext: ProjectCardInfo project } button)
        {
            menu.DataContext = project;
            menu.PlacementTarget = button;
            menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
        }
    }

    private void OpenLibraryProjectMenu(object sender, RoutedEventArgs args)
    {
        if (sender is ContextMenu { PlacementTarget: FrameworkElement target } menu)
            menu.DataContext = target.DataContext;
    }

    private void CloseLibraryProjectMenu(object sender, RoutedEventArgs args)
    {
        var menu = (ContextMenu)sender;
        menu.ClearValue(ContextMenu.PlacementTargetProperty);
        menu.ClearValue(ContextMenu.PlacementProperty);
    }

    private void CreateLibrarySeries(object sender, RoutedEventArgs args)
    {
        var dialog = new LibrarySeriesDialog("新建系列", "", ProjectChoices()) { Owner = this };
        if (dialog.ShowDialog() == true)
            SaveSeries(null, dialog.SeriesName, dialog.Episodes);
    }

    private void AddLibrarySeriesProjects(object sender, RoutedEventArgs args)
    {
        if (FindOpenSeries() is not { } series)
            return;
        var dialog = new LibrarySeriesDialog("添加项目", null, ProjectChoices(series.Id)) { Owner = this };
        if (dialog.ShowDialog() == true)
            SaveSeries(series.Id, null, dialog.Episodes);
    }

    private void MoveLibraryProject(object sender, RoutedEventArgs args)
    {
        if (sender is not FrameworkElement { DataContext: ProjectCardInfo project })
            return;
        var current = FindProjectSeries(project.Path);
        var targets = _workspace.Series.Where(series => series.Id != current?.Id)
            .OrderBy(series => series.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(series => new SeriesTarget(series.Id, series.Name))
            .Append(new SeriesTarget(null, "新建系列…")).ToArray();
        var dialog = new LibrarySeriesDialog("加入或移到系列", "", [Choice(project, current, true)], targets) { Owner = this };
        if (dialog.ShowDialog() == true)
            SaveSeries(dialog.TargetId, dialog.SeriesName, dialog.Episodes);
    }

    private void RenameLibrarySeries(object sender, RoutedEventArgs args)
    {
        if (FindOpenSeries() is not { } series)
            return;
        var dialog = new LibrarySeriesDialog("重命名系列", series.Name) { Owner = this };
        if (dialog.ShowDialog() == true)
            SaveSeries(series.Id, dialog.SeriesName, []);
    }

    private void EditLibraryEpisode(object sender, RoutedEventArgs args)
    {
        if (sender is not FrameworkElement { DataContext: ProjectCardInfo project } || FindProjectSeries(project.Path) is not { } series)
            return;
        var dialog = new LibrarySeriesDialog("编辑集数", null, [Choice(project, series, true)]) { Owner = this };
        if (dialog.ShowDialog() == true)
            EditSeriesEpisode(series.Id, dialog.Episodes.Single());
    }

    private void RemoveLibraryEpisode(object sender, RoutedEventArgs args)
    {
        if (sender is FrameworkElement { DataContext: ProjectCardInfo project } && FindProjectSeries(project.Path) is { } series)
            RemoveSeriesEpisode(series.Id, project.Path);
    }

    private void DeleteLibrarySeries(object sender, RoutedEventArgs args)
    {
        if (FindOpenSeries() is not { } series ||
            ShowAppMessage($"删除「{series.Name}」？系列里的项目将回到作品库首页。", "删除系列",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;

        _openSeriesId = null;
        LibrarySearch.Clear();
        LibraryFilter.SelectedIndex = 0;
        DeleteSeries(series.Id);
    }

    private void RemoveSeriesEpisode(Guid id, string path) => ChangeLibrarySeries(state =>
    {
        state.Series.Find(series => series.Id == id)?.Episodes.RemoveAll(episode => SameProject(episode, path));
        return null;
    });

    private void DeleteSeries(Guid id) => ChangeLibrarySeries(state =>
    {
        state.Series.RemoveAll(series => series.Id == id);
        return null;
    });

    private void EditSeriesEpisode(Guid id, SeriesEpisode episode) => ChangeLibrarySeries(state =>
    {
        var target = state.Series.Find(series => series.Id == id);
        int index = target?.Episodes.FindIndex(current => SameProject(current, episode.ProjectPath)) ?? -1;
        if (target is null || index < 0)
            return "这个项目的系列归属已变更，请重新选择。";
        target.Episodes[index] = episode;
        return null;
    });

    private SeriesProjectChoice[] ProjectChoices(Guid? exclude = null) =>
        _libraryProjects.Select(project => (Project: project, Series: FindProjectSeries(project.Path)))
            .Where(item => exclude is null || item.Series?.Id != exclude)
            .Select(item => Choice(item.Project, item.Series)).ToArray();

    private static SeriesProjectChoice Choice(ProjectCardInfo project, LibrarySeries? series, bool selected = false) =>
        new(project.Path, project.Title, series?.Name, selected, project.EpisodeNumber);

    private void SaveSeries(Guid? id, string? name, IReadOnlyList<SeriesEpisode> episodes) => ChangeLibrarySeries(state =>
    {
        var target = state.Series.Find(series => series.Id == id);
        if (id is not null && target is null)
            return "这个系列已被删除，请重新选择。";
        if (name is not null && state.Series.Exists(series => series.Id != id &&
            string.Equals(series.Name, name, StringComparison.OrdinalIgnoreCase)))
            return "已有同名系列，请换个名称。";

        if (target is null)
        {
            target = new LibrarySeries(Guid.NewGuid(), name!, []);
            state.Series.Add(target);
        }
        else if (name is not null)
        {
            target = target with { Name = name };
            state.Series[state.Series.FindIndex(series => series.Id == id)] = target;
        }

        foreach (var episode in episodes)
        {
            foreach (var other in state.Series.Where(series => series.Id != target.Id))
                other.Episodes.RemoveAll(current => SameProject(current, episode.ProjectPath));

            var index = target.Episodes.FindIndex(current => SameProject(current, episode.ProjectPath));
            if (index < 0)
                target.Episodes.Add(episode);
            else
                target.Episodes[index] = episode;
        }
        return null;
    });

    private void ChangeLibrarySeries(Func<WorkspaceData, string?> change)
    {
        string? message = null;
        SaveWorkspace(state => message = change(state));
        RefreshLibrary();
        LibrarySeriesNotice.Text = message ?? WorkspaceNotice.Text;
        LibrarySeriesNotice.Visibility = LibrarySeriesNotice.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private sealed record LibrarySeries(Guid Id, string Name, List<SeriesEpisode> Episodes)
    {
        public IOrderedEnumerable<SeriesEpisode> OrderedEpisodes() =>
            Episodes.OrderBy(episode => episode.Number is null).ThenBy(episode => episode.Number);
    }

    private sealed record LibrarySeriesCard(Guid Id, string Name, int EpisodeCount, ProjectCardInfo? CoverProject);
}
