using System.Collections.ObjectModel;
using System.ComponentModel;

namespace SubtitleForge;

public sealed record SubtitleData(Guid Id, long StartMs, long EndMs, string Original, string Translation)
{
    public string? RecognitionReview { get; init; }
}

public sealed class SubtitleRow(Guid id, long startMs, long endMs, string original, string translation)
    : INotifyPropertyChanged, IEditableObject
{
    private SubtitleData? _beforeEdit;
    private string _original = original;
    private string _translation = translation;
    private int _number;
    private bool _isRevisionSelected;
    private string? _recognitionReview;

    public Guid Id { get; } = id;
    public long StartMs { get; private set; } = startMs;
    public long EndMs { get; private set; } = endMs;
    public string StartLabel => SubtitleFile.FormatTime(StartMs);
    public string EndLabel => SubtitleFile.FormatTime(EndMs);
    public string? ReviewReason => _recognitionReview is not null
        ? (_recognitionReview.Length == 0 ? null : _recognitionReview)
        : EndMs - StartMs >= 10000 && Original.Trim().Length <= 12 ? "少量文字占用较长的时间段，建议回听" : null;

    public int Number
    {
        get => _number;
        internal set { _number = value; Notify(nameof(Number)); }
    }

    public string Original
    {
        get => _original;
        set { if (_original != value) { _original = value; Notify(nameof(Original)); Notify(nameof(ReviewReason)); } }
    }

    public string Translation
    {
        get => _translation;
        set { if (_translation != value) { _translation = value; Notify(nameof(Translation)); } }
    }

    public bool IsRevisionSelected
    {
        get => _isRevisionSelected;
        internal set
        {
            if (_isRevisionSelected == value)
                return;
            _isRevisionSelected = value;
            Notify(nameof(IsRevisionSelected));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public event EventHandler? EditCommitted;

    public void SetTiming(long start, long end)
    {
        StartMs = start;
        EndMs = end;
        Notify(nameof(StartLabel));
        Notify(nameof(EndLabel));
        Notify(nameof(ReviewReason));
    }

    internal void MarkSpeechReviewed()
    {
        _recognitionReview = "";
        Notify(nameof(ReviewReason));
    }

    public SubtitleData Snapshot() => new(Id, StartMs, EndMs, Original, Translation)
    {
        RecognitionReview = _recognitionReview
    };

    public static SubtitleRow FromData(SubtitleData row) =>
        new(row.Id, row.StartMs, row.EndMs, row.Original, row.Translation) { _recognitionReview = row.RecognitionReview };

    public void BeginEdit() => _beforeEdit ??= Snapshot();

    public void EndEdit()
    {
        var previous = _beforeEdit;
        _beforeEdit = null;
        if (previous is not null && previous != Snapshot())
            EditCommitted?.Invoke(this, EventArgs.Empty);
    }

    public void CancelEdit()
    {
        if (_beforeEdit is not { } previous)
            return;
        _beforeEdit = null;
        Original = previous.Original;
        Translation = previous.Translation;
    }

    private void Notify(string property) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
}

public sealed class EditorSession
{
    private readonly List<SubtitleData[]> _undo = [];
    private readonly Stack<SubtitleData[]> _redo = new();
    private SubtitleData[] _committed = [];

    public ObservableCollection<SubtitleRow> Rows { get; } = [];
    public bool CanUndo => _undo.Count != 0;
    public bool CanRedo => _redo.Count != 0;
    public event EventHandler? Changed;

    public SubtitleData[] Snapshot() => Rows.Select(row => row.Snapshot()).ToArray();

    public void Reset(SubtitleData[] cues)
    {
        _undo.Clear();
        _redo.Clear();
        Apply(cues);
    }

    public void Record()
    {
        var current = Snapshot();
        if (current.SequenceEqual(_committed))
            return;
        Remember(_committed);
        _redo.Clear();
        _committed = current;
        RefreshNumbers();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public bool Undo()
    {
        if (!CanUndo)
            return false;
        _redo.Push(_committed);
        var previous = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        Apply(previous);
        return true;
    }

    public bool Redo()
    {
        if (!_redo.TryPop(out var next))
            return false;
        Remember(_committed);
        Apply(next);
        return true;
    }

    public void Track(SubtitleRow item) => item.EditCommitted += (_, _) => Record();

    private void Remember(SubtitleData[] state)
    {
        _undo.Add(state);
        if (_undo.Count > 40)
            _undo.RemoveAt(0);
    }

    private void Apply(SubtitleData[] cues)
    {
        Rows.Clear();
        foreach (var cue in cues)
        {
            var row = SubtitleRow.FromData(cue);
            Track(row);
            Rows.Add(row);
        }
        _committed = cues;
        RefreshNumbers();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void RefreshNumbers()
    {
        for (int index = 0; index < Rows.Count; index++)
            Rows[index].Number = index + 1;
    }
}
