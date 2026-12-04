using Microsoft.Extensions.Options;
using TimeSheetHelper.App.Components.Shared;
using TimeSheetHelper.Core.Forecast;
using TimeSheetHelper.Core.Timesheets;
using TimeSheetHelper.Engine;
using TimeSheetHelper.Engine.Allocation;

namespace TimeSheetHelper.App.Services;

/// <summary>Settings of the "Sur quoi travaillez-vous ?" question, bound from the "WorkPrompt" section.</summary>
public sealed class WorkPromptOptions
{
    public const string SectionName = "WorkPrompt";

    public bool Enabled { get; set; } = true;

    /// <summary>How often the recent slots are looked at.</summary>
    public TimeSpan CheckInterval { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>Number of finished slots looked at (3 = the last 45 minutes).</summary>
    public int LookBackSlots { get; set; } = 3;

    /// <summary>How many of them must be unclear before asking.</summary>
    public int MinUnclearSlots { get; set; } = 2;

    /// <summary>A predicted slot whose winner has less than this share is unclear.</summary>
    public double UnclearBelow { get; set; } = TimesheetUi.MediumConfidence;

    /// <summary>Minimum time between two questions.</summary>
    public TimeSpan Cooldown { get; set; } = TimeSpan.FromMinutes(60);

    /// <summary>Delay of "Plus tard".</summary>
    public TimeSpan Snooze { get; set; } = TimeSpan.FromMinutes(30);

    /// <summary>Auto: when recent slots are unclear. Fixed: every <see cref="FixedInterval"/>.</summary>
    public WorkPromptFrequency Frequency { get; set; } = WorkPromptFrequency.Auto;

    /// <summary>Period of the <see cref="WorkPromptFrequency.Fixed"/> frequency.</summary>
    public TimeSpan FixedInterval { get; set; } = TimeSpan.FromMinutes(60);

    /// <summary>Hours when the question may be asked, per day of the week (local time). A missing day is inactive.</summary>
    public Dictionary<DayOfWeek, WorkPromptDayHours> Schedule { get; set; } = DefaultSchedule();

    public static readonly TimeSpan MinFixedInterval = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan MaxFixedInterval = TimeSpan.FromHours(8);

    /// <summary>Monday to Friday, 8:00 to 18:00.</summary>
    public static Dictionary<DayOfWeek, WorkPromptDayHours> DefaultSchedule() =>
        Enum.GetValues<DayOfWeek>().ToDictionary(d => d, d => new WorkPromptDayHours
        {
            Enabled = d is not (DayOfWeek.Saturday or DayOfWeek.Sunday),
            Start = TimeSpan.FromHours(8),
            End = TimeSpan.FromHours(18),
        });

    /// <summary>The active window of the day of <paramref name="localNow"/> when it contains that time, else null.</summary>
    public WorkPromptDayHours? ActiveWindowAt(DateTime localNow) =>
        Schedule.GetValueOrDefault(localNow.DayOfWeek) is { Enabled: true } hours
        && hours.Start < hours.End
        && hours.Start <= localNow.TimeOfDay && localNow.TimeOfDay < hours.End
            ? hours
            : null;

    /// <summary>Minimum time between two questions: the fixed period, or the cooldown in auto mode.</summary>
    public TimeSpan EffectiveCooldown => Frequency == WorkPromptFrequency.Fixed ? ClampedFixedInterval : Cooldown;

    public TimeSpan ClampedFixedInterval =>
        FixedInterval < MinFixedInterval ? MinFixedInterval : FixedInterval > MaxFixedInterval ? MaxFixedInterval : FixedInterval;
}

public enum WorkPromptFrequency
{
    /// <summary>Asked when the app cannot tell what the user is working on.</summary>
    Auto,

    /// <summary>Asked at a fixed period, whatever the activity.</summary>
    Fixed,
}

/// <summary>Active hours of one day of the week, local time, end excluded.</summary>
public sealed class WorkPromptDayHours
{
    public bool Enabled { get; set; }

    public TimeSpan Start { get; set; }

    public TimeSpan End { get; set; }
}

/// <summary>A question to ask: the period it covers and the activities that compete for it.</summary>
/// <param name="StartUtc">Start of the first unclear slot; the note will cover it up to the moment of the answer.</param>
/// <param name="Hints">Labels of the candidates sharing the period, most likely first.</param>
public sealed record WorkPrompt(DateTime StartUtc, DateTime AskedUtc, IReadOnlyList<string> Hints);

/// <summary>Decides from the allocated slots of today whether the user should be asked what they are working on. Pure logic.</summary>
public static class WorkPromptPolicy
{
    public const int MaxHints = 3;

    /// <summary>
    /// Auto frequency: asks when enough of the last finished slots are unclear, from the first unclear one (but not
    /// before <paramref name="notBeforeUtc"/>, the start of today's active hours).
    /// </summary>
    public static WorkPrompt? Evaluate(
        IReadOnlyList<SlotAssignment> slots,
        IReadOnlyList<WorkNote> notes,
        IReadOnlyDictionary<int, ForecastTask> tasks,
        DateTime nowUtc,
        WorkPromptOptions options,
        DateTime? notBeforeUtc = null)
    {
        var lookBack = Math.Max(1, options.LookBackSlots);
        var finished = slots.Where(s => s.SlotEndUtc <= nowUtc).OrderBy(s => s.SlotStartUtc).TakeLast(lookBack).ToList();
        if (finished.Count < lookBack || !TimesheetUi.AreConsecutive(finished.Select(s => s.SlotStartUtc).ToList()))
            return null;

        // In a meeting (or a call) right now: what happens on screen does not matter.
        var current = slots.FirstOrDefault(s => s.SlotStartUtc <= nowUtc && nowUtc < s.SlotEndUtc);
        if (current?.Kind == SlotKind.Meeting || finished[^1].Kind == SlotKind.Meeting)
            return null;

        // Away, idle, or the user already decided the last slot: nothing to ask.
        if (finished[^1].Kind != SlotKind.Activity)
            return null;

        var unclear = finished.Where(s => s.Kind == SlotKind.Activity && s.Confidence < options.UnclearBelow).ToList();
        if (unclear.Count < Math.Max(1, options.MinUnclearSlots))
            return null;

        var startUtc = unclear[0].SlotStartUtc;
        if (notBeforeUtc is { } floor && startUtc < floor)
            startUtc = floor;
        if (startUtc >= nowUtc || WorkNotes.Covering(notes, startUtc, nowUtc).Any())
            return null;

        return new WorkPrompt(startUtc, nowUtc, Hints(unclear, tasks));
    }

    /// <summary>A period shorter than this is not worth a question in fixed mode.</summary>
    public static readonly TimeSpan MinFixedPeriod = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Fixed frequency: asks about the last <see cref="WorkPromptOptions.FixedInterval"/>, whatever the confidence, from
    /// the end of the latest note (or <paramref name="notBeforeUtc"/>, the start of today's active hours) at the
    /// earliest. Nothing is asked during a meeting, when the user is away or when the last slot is not work.
    /// </summary>
    public static WorkPrompt? EvaluateFixed(
        IReadOnlyList<SlotAssignment> slots,
        IReadOnlyList<WorkNote> notes,
        IReadOnlyDictionary<int, ForecastTask> tasks,
        DateTime nowUtc,
        WorkPromptOptions options,
        DateTime? notBeforeUtc = null)
    {
        var startUtc = nowUtc - options.ClampedFixedInterval;
        if (notBeforeUtc is { } floor && startUtc < floor)
            startUtc = floor;

        // Already answered for part of the period: only what follows the latest note is asked about.
        var answeredUntil = WorkNotes.Covering(notes, startUtc, nowUtc).Select(n => n.EndUtc).DefaultIfEmpty(startUtc).Max();
        if (answeredUntil > startUtc)
            startUtc = answeredUntil;
        if (nowUtc - startUtc < MinFixedPeriod)
            return null;

        var current = slots.FirstOrDefault(s => s.SlotStartUtc <= nowUtc && nowUtc < s.SlotEndUtc);
        if (current?.Kind == SlotKind.Meeting)
            return null;

        var period = slots.Where(s => s.SlotEndUtc > startUtc && s.SlotStartUtc < nowUtc).OrderBy(s => s.SlotStartUtc).ToList();
        var last = period.LastOrDefault(s => s.SlotEndUtc <= nowUtc);
        if (last is null || last.Kind is not (SlotKind.Activity or SlotKind.Override))
            return null;

        // Arrived during the period: it starts with the first slot that is not empty ("depuis 09:00", not "08:47").
        if (period.FirstOrDefault(s => s.Kind != SlotKind.Empty) is { } first && first.SlotStartUtc > startUtc)
        {
            startUtc = first.SlotStartUtc;
            if (nowUtc - startUtc < MinFixedPeriod)
                return null;
        }

        return new WorkPrompt(startUtc, nowUtc, Hints(period.Where(s => s.Kind == SlotKind.Activity), tasks));
    }

    // Winner and alternatives of the slots, tasks and unclassified groups alike ("Ignoré" left out).
    private static List<string> Hints(IEnumerable<SlotAssignment> slots, IReadOnlyDictionary<int, ForecastTask> tasks) =>
        slots
            .SelectMany(s => s.Alternatives.Prepend(new SlotCandidate(s.TaskId, s.GroupKey, 0, s.Confidence)))
            .Where(c => (c.TaskId is { } id ? tasks.GetValueOrDefault(id)?.IsIgnored != true : c.GroupKey is not null) && c.Share > 0)
            .Select(c => (Label: TimesheetUi.CandidateLabel(c, tasks), c.Share))
            .GroupBy(h => h.Label, StringComparer.Ordinal)
            .OrderByDescending(g => g.Sum(h => h.Share))
            .ThenBy(g => g.Key, StringComparer.Ordinal)
            .Take(MaxHints)
            .Select(g => g.Key)
            .ToList();
}

/// <summary>When the question may be asked again: cooldown after each question, "Plus tard", "Pas aujourd'hui".</summary>
/// <param name="options">Read at each call, so changed settings apply at once.</param>
public sealed class WorkPromptSchedule(Func<WorkPromptOptions> options)
{
    private DateTime? _lastAskedUtc;
    private DateTime? _snoozedUntilUtc;
    private DateOnly? _skippedDay;

    public bool CanAsk(DateTime nowUtc, DateOnly today) =>
        !IsSkipped(today)
        && (_snoozedUntilUtc is not { } until || nowUtc >= until)
        && (_lastAskedUtc is not { } last || nowUtc - last >= options().EffectiveCooldown);

    public bool IsSkipped(DateOnly today) => _skippedDay == today;

    public void MarkAsked(DateTime nowUtc) => _lastAskedUtc = nowUtc;

    public void Snooze(DateTime nowUtc) => _snoozedUntilUtc = nowUtc + options().Snooze;

    public void SkipDay(DateOnly today) => _skippedDay = today;

    /// <summary>Undoes "Pas aujourd'hui", "Plus tard" and the cooldown: the question may come back at the next check.</summary>
    public void Resume()
    {
        _skippedDay = null;
        _snoozedUntilUtc = null;
        _lastAskedUtc = null;
    }
}

/// <summary>
/// Looks at today's recent slots every few minutes and, within the active hours of the day, raises
/// <see cref="PromptRaised"/> when the app cannot tell what the user is working on (auto) or at a fixed period. The tray
/// icon shows the question; the answer becomes a <see cref="WorkNote"/>.
/// </summary>
public sealed class WorkPromptService(
    WeekService weeks,
    WorkNoteStore notes,
    SlotAllocator allocator,
    IOptionsMonitor<WorkPromptOptions> options,
    TimeProvider time,
    ILogger<WorkPromptService> logger) : BackgroundService
{
    private readonly object _gate = new();
    private readonly WorkPromptSchedule _schedule = new(() => options.CurrentValue);

    /// <summary>The question being shown, null when none.</summary>
    public WorkPrompt? Pending { get; private set; }

    /// <summary>Raised on a thread-pool thread when a question should be shown.</summary>
    public event Action<WorkPrompt>? PromptRaised;

    /// <summary>Raised when <see cref="IsSkippedToday"/> may have changed.</summary>
    public event Action? StateChanged;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var o = options.CurrentValue;
            try
            {
                await Task.Delay(o.CheckInterval > TimeSpan.Zero ? o.CheckInterval : TimeSpan.FromMinutes(5), time, stoppingToken);
                await CheckAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Work prompt check failed");
            }
        }
    }

    /// <summary>Raises a question when one is due. Returns it, or null.</summary>
    public async Task<WorkPrompt?> CheckAsync(CancellationToken cancellationToken = default)
    {
        var o = options.CurrentValue;
        if (!o.Enabled || PromptRaised is null || Pending is not null)
            return null;

        var nowUtc = time.GetUtcNow().UtcDateTime;
        var today = allocator.LocalDate(nowUtc);
        lock (_gate)
        {
            if (!_schedule.CanAsk(nowUtc, today))
                return null;
        }

        // Outside today's active hours: nothing is asked, and a question never reaches back before them.
        var tz = allocator.TimeZone;
        var localNow = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc), tz);
        if (o.ActiveWindowAt(localNow) is not { } window)
            return null;
        var windowStartUtc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(localNow.Date + window.Start, DateTimeKind.Unspecified), tz);

        var timeline = await weeks.GetDayTimelineAsync(today, cancellationToken);
        var prompt = o.Frequency == WorkPromptFrequency.Fixed
            ? WorkPromptPolicy.EvaluateFixed(timeline.Slots, timeline.WorkNotes, timeline.Tasks, nowUtc, o, windowStartUtc)
            : WorkPromptPolicy.Evaluate(timeline.Slots, timeline.WorkNotes, timeline.Tasks, nowUtc, o, windowStartUtc);
        if (prompt is null)
            return null;

        lock (_gate)
        {
            if (Pending is not null)
                return null;
            Pending = prompt;
            _schedule.MarkAsked(nowUtc);
        }
        PromptRaised?.Invoke(prompt);
        return prompt;
    }

    /// <summary>Saves the answer as a note from the start of the question's period to now.</summary>
    public async Task<WorkNote?> AnswerAsync(WorkPrompt prompt, string text, CancellationToken cancellationToken = default)
    {
        ClearPending(prompt);
        var nowUtc = time.GetUtcNow().UtcDateTime;
        var end = nowUtc > prompt.StartUtc ? nowUtc : prompt.AskedUtc;
        return await notes.AddAsync(prompt.StartUtc, end, text, cancellationToken);
    }

    /// <summary>"Plus tard": asks again after the snooze delay at the earliest.</summary>
    public void Snooze(WorkPrompt prompt)
    {
        ClearPending(prompt);
        lock (_gate)
            _schedule.Snooze(time.GetUtcNow().UtcDateTime);
    }

    /// <summary>"Pas aujourd'hui": no more questions until tomorrow, or until <see cref="ResumeToday"/>.</summary>
    public void SkipToday(WorkPrompt prompt)
    {
        ClearPending(prompt);
        lock (_gate)
            _schedule.SkipDay(allocator.LocalDate(time.GetUtcNow().UtcDateTime));
        StateChanged?.Invoke();
    }

    /// <summary>True when "Pas aujourd'hui" was chosen today.</summary>
    public bool IsSkippedToday
    {
        get
        {
            lock (_gate)
                return _schedule.IsSkipped(allocator.LocalDate(time.GetUtcNow().UtcDateTime));
        }
    }

    /// <summary>Cancels "Pas aujourd'hui" (and "Plus tard", and the cooldown): the question may come back at the next check.</summary>
    public void ResumeToday()
    {
        lock (_gate)
            _schedule.Resume();
        logger.LogInformation("Work prompt resumed for today");
        StateChanged?.Invoke();
    }

    private void ClearPending(WorkPrompt prompt)
    {
        lock (_gate)
        {
            if (ReferenceEquals(Pending, prompt))
                Pending = null;
        }
    }
}
