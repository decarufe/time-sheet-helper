using TimeSheetHelper.Storage;

namespace TimeSheetHelper.App.Components.Shared;

/// <summary>
/// Keeps a page's hours live: <paramref name="onChanged"/> runs each time the timesheet changes (<see cref="TimesheetChangeNotifier"/>:
/// new activity, a slot confirmed, rejected or cleared, a rule or a task edited, in this window or another). The callback is raised
/// from a timer thread: the page dispatches it with <c>InvokeAsync</c>, and skips it while one of its own operations runs (it reloads
/// after them anyway).
/// </summary>
public sealed class LiveRefresh : IDisposable
{
    private readonly TimesheetChangeNotifier changes;
    private readonly Action onChanged;

    public LiveRefresh(TimesheetChangeNotifier changes, Action onChanged)
    {
        this.changes = changes;
        this.onChanged = onChanged;
        changes.Changed += onChanged;
    }

    public void Dispose() => changes.Changed -= onChanged;
}
