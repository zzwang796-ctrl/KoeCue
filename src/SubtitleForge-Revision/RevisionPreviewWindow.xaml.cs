using System.ComponentModel;
using System.Windows;

namespace SubtitleForge;

public partial class RevisionPreviewWindow : Wpf.Ui.Controls.FluentWindow
{
    private readonly RevisionProposal[] _proposals;
    private readonly Func<CancellationToken, Task<string[]>> _generateNatural;
    private readonly CancellationToken _sessionToken;
    private CancellationTokenSource? _naturalJob;
    private bool _closed;

    internal RevisionPreviewWindow(int first, SubtitleData[] targets, string[] translations,
        Func<CancellationToken, Task<string[]>> generateNatural, CancellationToken sessionToken)
    {
        InitializeComponent();
        _generateNatural = generateNatural;
        _sessionToken = sessionToken;
        RangeTitle.Text = targets.Length == 1 ? $"第 {first} 行 · 重译" : $"第 {first}～{first + targets.Length - 1} 行 · 合译";
        _proposals = targets.Select((row, index) => new RevisionProposal(first + index, row.Original,
            string.IsNullOrWhiteSpace(row.Translation) ? "—" : row.Translation, translations[index])).ToArray();
        Proposals.ItemsSource = _proposals;
        Closed += (_, _) =>
        {
            _closed = true;
            _naturalJob?.Cancel();
        };
    }

    internal string[] Translations { get; private set; } = [];
    internal Task NaturalCompletion { get; private set; } = Task.CompletedTask;

    private void GenerateNatural(object sender, RoutedEventArgs args)
    {
        if (_naturalJob is { } running)
        {
            running.Cancel();
            GenerateNaturalButton.IsEnabled = false;
            Warning.Text = "正在停止生成…";
            return;
        }

        NaturalCompletion = GenerateNaturalAsync();
    }

    private async Task GenerateNaturalAsync()
    {
        using var job = CancellationTokenSource.CreateLinkedTokenSource(_sessionToken);
        _naturalJob = job;
        ApplyRevisionButton.IsEnabled = false;
        GenerateNaturalButton.Content = "停止生成";
        Warning.Text = "正在生成自然字幕…";
        try
        {
            var translations = await _generateNatural(job.Token);
            job.Token.ThrowIfCancellationRequested();
            for (int index = 0; index < _proposals.Length; index++)
                _proposals[index].Natural = translations[index];
            ApplyNaturalButton.Visibility = Visibility.Visible;
            GenerateNaturalButton.Visibility = Visibility.Collapsed;
            Warning.Text = "";
        }
        catch (OperationCanceledException) when (job.IsCancellationRequested)
        {
            if (!_closed)
                Warning.Text = "已停止生成自然字幕";
        }
        catch (Exception error)
        {
            if (!_closed)
                Warning.Text = $"自然字幕生成失败 · {error.GetBaseException().Message}";
        }
        finally
        {
            _naturalJob = null;
            if (!_closed)
            {
                ApplyRevisionButton.IsEnabled = true;
                GenerateNaturalButton.IsEnabled = true;
                GenerateNaturalButton.Content = "生成自然版";
            }
        }
    }

    private void ApplyRevision(object sender, RoutedEventArgs args) =>
        Apply(_proposals.Select(item => item.Candidate));

    private void ApplyNatural(object sender, RoutedEventArgs args) =>
        Apply(_proposals.Select(item => item.Natural));

    private void Apply(IEnumerable<string?> candidates)
    {
        if (_naturalJob is not null)
            return;
        var translations = candidates.Select(text => text?.Trim() ?? "").ToArray();
        if (translations.Any(string.IsNullOrWhiteSpace))
        {
            Warning.Text = "请填好每行的候选译文，再应用。";
            return;
        }
        Translations = translations;
        DialogResult = true;
    }
}

internal sealed class RevisionProposal(int number, string original, string previous, string candidate) : INotifyPropertyChanged
{
    private string? _natural;

    public int Number { get; } = number;
    public string Original { get; } = original;
    public string Previous { get; } = previous;
    public string Candidate { get; set; } = candidate;

    public string? Natural
    {
        get => _natural;
        set
        {
            if (_natural == value)
                return;
            _natural = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Natural)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}
