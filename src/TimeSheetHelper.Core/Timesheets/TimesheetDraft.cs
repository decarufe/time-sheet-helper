namespace TimeSheetHelper.Core.Timesheets;

public sealed class TimesheetDraft
{
    public int Id { get; set; }

    /// <summary>Monday of the week.</summary>
    public DateOnly WeekStart { get; set; }

    public DateTime? SubmittedUtc { get; set; }
    public List<TimesheetEntry> Entries { get; set; } = [];
}

public sealed class TimesheetEntry
{
    public int Id { get; set; }
    public int TimesheetDraftId { get; set; }
    public DateOnly Date { get; set; }
    public int ForecastTaskId { get; set; }

    /// <summary>Always a multiple of 0.25.</summary>
    public decimal Hours { get; set; }

    public string? Notes { get; set; }
}

/// <summary>
/// The user's explicit choice for one task of one week's submission: <see cref="Ignore"/> true leaves the task out of the fill,
/// false puts it back in (a task flagged <see cref="ForecastTask.ExcludeFromSubmission"/> is left out by default). No row: follow the flag.
/// </summary>
public sealed class WeekTaskChoice
{
    public int Id { get; set; }

    /// <summary>Monday of the week.</summary>
    public DateOnly WeekStart { get; set; }

    public int ForecastTaskId { get; set; }
    public bool Ignore { get; set; }
}

/// <summary>Manual assignment of a 15-minute slot by the user; overrides anything the engine computes.</summary>
public sealed class SlotOverride
{
    public int Id { get; set; }
    public DateTime SlotStartUtc { get; set; }

    /// <summary>Null means "not work time" (exclude the slot).</summary>
    public int? ForecastTaskId { get; set; }

    /// <summary>Comment given with the assignment; ends up in the notes of the timesheet entry.</summary>
    public string? Notes { get; set; }
}

/// <summary>
/// What the user said they were working on over a period, typed when the app could not tell which activity mattered
/// ("Sur quoi travaillez-vous ?"). Becomes the comment of the slots it covers unless they already have one.
/// </summary>
public sealed class WorkNote
{
    public const int TextMaxLength = 500;

    public int Id { get; set; }
    public DateTime StartUtc { get; set; }
    public DateTime EndUtc { get; set; }
    public required string Text { get; set; }
    public DateTime CreatedUtc { get; set; }
}

/// <summary>
/// How many times the user confirmed or assigned slots of an activity group (group key) to a task.
/// Weighs the engine's prediction for that group's activities towards the task chosen most often.
/// </summary>
public sealed class AssignmentFeedback
{
    public int Id { get; set; }
    public required string GroupKey { get; set; }
    public int ForecastTaskId { get; set; }
    public int Count { get; set; }
    public DateTime LastUtc { get; set; }
}

/// <summary>
/// Tombstone of a 15-minute slot the user deleted. The engine ignores every activity in the slot, so events
/// brought back by a later collector sync (same ExternalId, growing segment) do not reappear.
/// </summary>
public sealed class RemovedSlot
{
    public int Id { get; set; }
    public DateTime SlotStartUtc { get; set; }
}

/// <summary>Cached Claude classification of an activity group, keyed by a fingerprint of its metadata.</summary>
public sealed class ClassificationCacheEntry
{
    public int Id { get; set; }
    public required string Fingerprint { get; set; }
    public int? ForecastTaskId { get; set; }
    public double Confidence { get; set; }
    public string? Reason { get; set; }
    public string? SuggestedRuleJson { get; set; }
    public DateTime CreatedUtc { get; set; }
}
