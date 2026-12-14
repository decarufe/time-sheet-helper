namespace TimeSheetHelper.Engine.Allocation;

public enum SlotKind
{
    /// <summary>Not enough activity: not work time.</summary>
    Empty,

    /// <summary>Work inferred from focus, editor and evidence activity.</summary>
    Activity,

    /// <summary>An accepted meeting decided the slot.</summary>
    Meeting,

    /// <summary>The user assigned the slot to a task.</summary>
    Override,

    /// <summary>The user marked the slot as not work: its activities are kept (and reassignable) but not counted.</summary>
    ExcludedByOverride,

    /// <summary>The user deleted the slot: its activities are gone and ignored, even when a collector brings them back.</summary>
    Removed,

    /// <summary>The slot goes to the "Ignoré" task (by rule or by the user): kept out of the timesheet.</summary>
    Ignored,
}

/// <summary>Where a slot stands in the user's review: only confirmed time is sent to Forecast, and a day is valid once nothing is pending.</summary>
public enum SlotReview
{
    /// <summary>Nothing to review: no work was observed in the slot.</summary>
    None,

    /// <summary>Predicted from activity (or a meeting), neither confirmed nor rejected yet.</summary>
    Pending,

    /// <summary>The user put the slot on a task: counted and sent.</summary>
    Confirmed,

    /// <summary>"Pas du travail", deleted or "Ignoré" (by the user or by a rule): never counted.</summary>
    Rejected,
}

/// <summary>A candidate considered for a slot, with its share of the slot's total weight.</summary>
public sealed record SlotCandidate(int? TaskId, string? GroupKey, double Weight, double Share);

/// <summary>Result of allocating one 15-minute slot.</summary>
/// <param name="TaskId">Forecast task, when the winner is classified (rule or override).</param>
/// <param name="GroupKey">Unclassified group, when the winner has no rule yet.</param>
/// <param name="Confidence">0..1, share of the winning candidate (1 for overrides).</param>
/// <param name="Alternatives">Other candidates, best first.</param>
/// <param name="Evidence">Ids of the activities that weighed in the slot.</param>
/// <param name="ActiveTime">Time covered by active work or meetings in the slot.</param>
/// <param name="Notes">
/// Comment sent with the slot: the one the user gave when assigning it, else the title of the meeting behind it, else
/// the work note covering it (see <see cref="Core.Timesheets.WorkNote"/>).
/// </param>
/// <param name="Consulted">
/// What was used during the meeting of the slot (e.g. "Code : contoso/api · msedge : Pull request 12"), for the user only:
/// never sent to Forecast. Null when no meeting covers the slot or nothing else was used.
/// </param>
/// <param name="ObservedTaskId">
/// Task the activity alone points to, whatever the user decided: the winner of the slot without its override. Null when the
/// activity reaches no task (nothing observed, unclassified group, "Ignoré", deleted slot).
/// </param>
/// <param name="ObservedGroupKey">Unclassified group the activity alone points to, when it reaches no task.</param>
public sealed record SlotAssignment(
    DateTime SlotStartUtc,
    SlotKind Kind,
    int? TaskId,
    string? GroupKey,
    double Confidence,
    IReadOnlyList<SlotCandidate> Alternatives,
    IReadOnlyList<long> Evidence,
    TimeSpan ActiveTime,
    string? Notes = null,
    string? Consulted = null,
    int? ObservedTaskId = null,
    string? ObservedGroupKey = null)
{
    public DateTime SlotEndUtc => SlotStartUtc + EngineOptions.SlotLength;
    public bool IsWork => Kind is SlotKind.Activity or SlotKind.Meeting or SlotKind.Override;
    public bool IsClassified => IsWork && TaskId is not null;

    /// <summary>Work time the activity shows in this slot, reviewed or not.</summary>
    public bool IsObserved => ObservedTaskId is not null || ObservedGroupKey is not null;

    public SlotReview Review => Kind switch
    {
        SlotKind.Activity or SlotKind.Meeting => SlotReview.Pending,
        SlotKind.Override => SlotReview.Confirmed,
        SlotKind.ExcludedByOverride or SlotKind.Removed or SlotKind.Ignored => SlotReview.Rejected,
        _ => SlotReview.None,
    };

    /// <summary>Confirmed on a task: the only time counted in the draft and sent to Forecast.</summary>
    public bool IsConfirmed => Review == SlotReview.Confirmed && TaskId is not null;

    /// <summary>Predicted, neither confirmed nor rejected: a day holding such a slot cannot be sent.</summary>
    public bool IsPending => Review == SlotReview.Pending;
}
