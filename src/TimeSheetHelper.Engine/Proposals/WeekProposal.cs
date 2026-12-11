using TimeSheetHelper.Core.Activities;
using TimeSheetHelper.Core.Forecast;
using TimeSheetHelper.Core.Timesheets;
using TimeSheetHelper.Engine.Allocation;
using TimeSheetHelper.Engine.Classification;
using TimeSheetHelper.Engine.Grouping;

namespace TimeSheetHelper.Engine.Proposals;

public enum DayFlag
{
    Ok,

    /// <summary>Confirmed hours below the target: missing, unreviewed or unclassified time.</summary>
    UnderTarget,

    /// <summary>Confirmed hours above the target.</summary>
    OverTarget,
}

/// <summary>Hours of one task on one day (multiples of 0.25).</summary>
/// <param name="ConfirmedHours">Slots the user confirmed on the task: the only hours written to the draft and sent to Forecast.</param>
/// <param name="ObservedHours">Slots the activity alone gives to the task, reviewed or not.</param>
/// <param name="PendingHours">Slots predicted on the task, neither confirmed nor rejected yet.</param>
/// <param name="Notes">Distinct comments of the confirmed slots of this task, joined; null when there are none.</param>
public sealed record DayTaskHours(int ForecastTaskId, decimal ConfirmedHours, decimal ObservedHours, decimal PendingHours = 0, string? Notes = null);

/// <param name="Tasks">Hours per task, confirmed or observed (multiples of 0.25).</param>
/// <param name="ConfirmedHours">Sum of the confirmed hours of <paramref name="Tasks"/>: what the draft holds.</param>
/// <param name="ObservedHours">Work time the activity shows, classified or not, reviewed or not.</param>
/// <param name="UnreviewedHours">Work time neither confirmed nor rejected: while some is left the day cannot be sent.</param>
/// <param name="UnclassifiedHours">Unreviewed work time whose group has no task yet (part of <paramref name="UnreviewedHours"/>).</param>
public sealed record DayProposal(
    DateOnly Date,
    IReadOnlyList<DayTaskHours> Tasks,
    decimal ConfirmedHours,
    decimal ObservedHours,
    decimal TargetHours,
    decimal UnreviewedHours,
    decimal UnclassifiedHours,
    DayFlag Flag)
{
    /// <summary>Positive when confirmed hours are missing to reach the target.</summary>
    public decimal Gap => TargetHours - ConfirmedHours;

    /// <summary>Every work slot of the day was confirmed or rejected.</summary>
    public bool IsReviewed => UnreviewedHours == 0;
}

/// <summary>Unclassified group of the week with its time and the classifier suggestion, if any.</summary>
public sealed record GroupProposal(
    string Key,
    GroupKind Kind,
    int Minutes,
    ActivityGroup Metadata,
    ClassificationResult? Suggestion)
{
    public decimal Hours => Minutes / 60m;
}

public sealed record WeekProposal(
    DateOnly WeekStart,
    IReadOnlyList<DayProposal> Days,
    IReadOnlyList<GroupProposal> UnclassifiedGroups,
    IReadOnlyDictionary<DateOnly, IReadOnlyList<SlotAssignment>> Slots,
    IReadOnlyDictionary<int, ForecastTask> Tasks,
    bool IsSubmitted)
{
    public decimal ConfirmedHours => Days.Sum(d => d.ConfirmedHours);
    public decimal ObservedHours => Days.Sum(d => d.ObservedHours);
    public decimal TargetHours => Days.Sum(d => d.TargetHours);
    public decimal UnreviewedHours => Days.Sum(d => d.UnreviewedHours);
    public decimal UnclassifiedHours => Days.Sum(d => d.UnclassifiedHours);
}

/// <summary>Slots of one local day plus the activities they cite as evidence and the work notes of the day.</summary>
public sealed record DayTimeline(
    DateOnly Date,
    IReadOnlyList<SlotAssignment> Slots,
    IReadOnlyDictionary<long, ActivityEvent> Activities,
    IReadOnlyDictionary<int, ForecastTask> Tasks,
    IReadOnlyList<WorkNote>? Notes = null)
{
    public IReadOnlyList<WorkNote> WorkNotes => Notes ?? [];
}

/// <summary>Outcome of writing a proposal to the week's draft.</summary>
/// <param name="AlreadySubmitted">True when the draft was submitted: it was left untouched.</param>
public sealed record DraftSaveResult(TimesheetDraft Draft, bool AlreadySubmitted);
