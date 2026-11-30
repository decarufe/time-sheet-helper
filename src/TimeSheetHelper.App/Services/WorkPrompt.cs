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
}

/// <summary>A question to ask: the period it covers and the activities that compete for it.</summary>
/// <param name="StartUtc">Start of the first unclear slot; the note will cover it up to the moment of the answer.</param>
/// <param name="Hints">Labels of the candidates sharing the period, most likely first.</param>
public sealed record WorkPrompt(DateTime StartUtc, DateTime AskedUtc, IReadOnlyList<string> Hints);

/// <summary>Decides from the allocated slots of today whether the user should be asked what they are working on. Pure logic.</summary>
public static class WorkPromptPolicy
{
    public const int MaxHints = 3;

    public static WorkPrompt? Evaluate(
        IReadOnlyList<SlotAssignment> slots,
        IReadOnlyList<WorkNote> notes,
        IReadOnlyDictionary<int, ForecastTask> tasks,
        DateTime nowUtc,
        WorkPromptOptions options)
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
        if (WorkNotes.Covering(notes, startUtc, nowUtc).Any())
            return null;

        // Winner and alternatives of the unclear slots, tasks and unclassified groups alike ("Ignoré" left out).
        var hints = unclear
            .SelectMany(s => s.Alternatives.Prepend(new SlotCandidate(s.TaskId, s.GroupKey, 0, s.Confidence)))
            .Where(c => (c.TaskId is { } id ? tasks.GetValueOrDefault(id)?.IsIgnored != true : c.GroupKey is not null) && c.Share > 0)
            .Select(c => (Label: TimesheetUi.CandidateLabel(c, tasks), c.Share))
            .GroupBy(h => h.Label, StringComparer.Ordinal)
            .OrderByDescending(g => g.Sum(h => h.Share))
            .ThenBy(g => g.Key, StringComparer.Ordinal)
            .Take(MaxHints)
            .Select(g => g.Key)
            .ToList();

        return new WorkPrompt(startUtc, nowUtc, hints);
    }
}

/// <summary>When the question may be asked again: cooldown after each question, "Plus tard", "Pas aujourd'hui".</summary>
/// <param name="options">Read at each call, so changed settings apply at once.</param>
public sealed class WorkPromptSchedule(Func<WorkPromptOptions> options)
{
    private DateTime? _lastAskedUtc;
    private DateTime? _snoozedUntilUtc;
    private DateOnly? _skippedDay;

    public bool CanAsk(DateTime nowUtc, DateOnly today) =>
        _skippedDay != today
        && (_snoozedUntilUtc is not { } until || nowUtc >= until)
        && (_lastAskedUtc is not { } last || nowUtc - last >= options().Cooldown);

    public void MarkAsked(DateTime nowUtc) => _lastAskedUtc = nowUtc;

    public void Snooze(DateTime nowUtc) => _snoozedUntilUtc = nowUtc + options().Snooze;

    public void SkipDay(DateOnly today) => _skippedDay = today;
}

/// <summary>
/// Looks at today's recent slots every few minutes and raises <see cref="PromptRaised"/> when the app cannot tell what
/// the user is working on. The tray icon shows the question; the answer becomes a <see cref="WorkNote"/>.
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

        var timeline = await weeks.GetDayTimelineAsync(today, cancellationToken);
        var prompt = WorkPromptPolicy.Evaluate(timeline.Slots, timeline.WorkNotes, timeline.Tasks, nowUtc, o);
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

    /// <summary>"Pas aujourd'hui": no more questions until tomorrow.</summary>
    public void SkipToday(WorkPrompt prompt)
    {
        ClearPending(prompt);
        lock (_gate)
            _schedule.SkipDay(allocator.LocalDate(time.GetUtcNow().UtcDateTime));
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
