using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace TimeSheetHelper.Storage;

/// <summary>
/// Tells the screens that the timesheet may have changed: new or changed activity, a slot confirmed, rejected or cleared, a rule,
/// a note or a task edited. Raised by <see cref="TimesheetChangeInterceptor"/> for every write that changes observed or confirmed
/// time, whoever made it (a collector, a page, another window). Bursts are coalesced: <see cref="Changed"/> is raised once the
/// writes pause for <see cref="QuietPeriod"/>, and at least every <see cref="MaxDelay"/> while they keep coming.
/// </summary>
/// <remarks>
/// <see cref="Changed"/> is raised on a timer thread: a Blazor component dispatches its refresh with <c>InvokeAsync</c>.
/// Writing the draft is not a change: pages that rebuild it on refresh would otherwise refresh forever.
/// </remarks>
public sealed class TimesheetChangeNotifier(TimeProvider timeProvider, ILogger<TimesheetChangeNotifier>? logger = null) : IDisposable
{
    public static readonly TimeSpan QuietPeriod = TimeSpan.FromSeconds(1);
    public static readonly TimeSpan MaxDelay = TimeSpan.FromSeconds(5);

    private readonly ILogger logger = logger ?? NullLogger<TimesheetChangeNotifier>.Instance;
    private readonly object gate = new();
    private ITimer? timer;
    private DateTimeOffset? firstPending;
    private bool disposed;

    public event Action? Changed;

    /// <summary>Something changed: <see cref="Changed"/> follows shortly, coalesced with the other changes of the burst.</summary>
    public void Publish()
    {
        lock (gate)
        {
            if (disposed)
                return;
            var now = timeProvider.GetUtcNow();
            firstPending ??= now;
            var due = firstPending.Value + MaxDelay - now;
            if (due > QuietPeriod)
                due = QuietPeriod;
            if (due < TimeSpan.Zero)
                due = TimeSpan.Zero;
            timer ??= timeProvider.CreateTimer(_ => Fire(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            timer.Change(due, Timeout.InfiniteTimeSpan);
        }
    }

    private void Fire()
    {
        lock (gate)
        {
            if (disposed || firstPending is null)
                return;
            firstPending = null;
        }

        // One failing subscriber (a closed circuit) must not keep the others from refreshing.
        foreach (var handler in Changed?.GetInvocationList().Cast<Action>() ?? [])
        {
            try
            {
                handler();
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "A timesheet change subscriber failed.");
            }
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            disposed = true;
            timer?.Dispose();
            timer = null;
        }
    }
}
