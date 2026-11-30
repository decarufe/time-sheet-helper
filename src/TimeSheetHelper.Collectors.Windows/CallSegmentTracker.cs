using TimeSheetHelper.Core.Activities;

namespace TimeSheetHelper.Collectors.Windows;

/// <summary>
/// Turns the polled title of the Teams call in progress (null when there is none) into persisted
/// <see cref="ActivitySource.TeamsCall"/> segments. Same rules as <see cref="SegmentAggregator"/>: segments shorter than
/// <see cref="MinDuration"/> are dropped, a call that resumes within <see cref="MergeGap"/> extends the previous row, and
/// every returned event must be upserted by the caller (the same instance comes back each time it grows).
/// </summary>
public sealed class CallSegmentTracker(TimeSpan minDuration, TimeSpan mergeGap)
{
    public const string CallKind = "call";
    public const string TeamsProcessName = "ms-teams";

    private string? _title;
    private DateTime _startUtc;
    private ActivityEvent? _last;

    public TimeSpan MinDuration { get; } = minDuration;
    public TimeSpan MergeGap { get; } = mergeGap;

    /// <summary>Title of the call in progress, null when there is none.</summary>
    public string? CurrentTitle => _title;

    /// <summary>When the call in progress started (including the part already persisted by checkpoints).</summary>
    public DateTime? CurrentSinceUtc { get; private set; }

    public IReadOnlyList<ActivityEvent> Observe(string? title, DateTime atUtc)
    {
        if (string.Equals(_title, title, StringComparison.Ordinal))
            return [];

        var written = Close(atUtc);
        if (title is not null)
        {
            _title = title;
            _startUtc = atUtc;
            CurrentSinceUtc = _last is not null && Resumes(_last, title, atUtc) ? _last.StartUtc : atUtc;
        }
        else
        {
            CurrentSinceUtc = null;
        }
        return written;
    }

    /// <summary>Persists the call in progress without ending it, so a crash loses at most one checkpoint interval.</summary>
    public IReadOnlyList<ActivityEvent> Checkpoint(DateTime nowUtc)
    {
        if (_title is null || nowUtc - _startUtc < MinDuration)
            return [];

        var title = _title;
        var written = Close(nowUtc);
        _title = title;
        _startUtc = nowUtc;
        return written;
    }

    public IReadOnlyList<ActivityEvent> Flush(DateTime nowUtc)
    {
        CurrentSinceUtc = null;
        return Close(nowUtc);
    }

    private bool Resumes(ActivityEvent last, string title, DateTime startUtc) =>
        string.Equals(last.Subject, title, StringComparison.Ordinal) && startUtc - last.EndUtc!.Value <= MergeGap;

    private IReadOnlyList<ActivityEvent> Close(DateTime endUtc)
    {
        var title = _title;
        _title = null;
        if (title is null)
            return [];

        if (endUtc < _startUtc)
            endUtc = _startUtc;

        if (_last is not null && Resumes(_last, title, _startUtc))
        {
            _last.EndUtc = endUtc;
            return [_last];
        }

        if (endUtc - _startUtc < MinDuration)
            return [];

        _last = new ActivityEvent
        {
            Source = ActivitySource.TeamsCall,
            Kind = CallKind,
            StartUtc = _startUtc,
            EndUtc = endUtc,
            ProcessName = TeamsProcessName,
            Title = title,
            Subject = title,
        };
        return [_last];
    }
}
