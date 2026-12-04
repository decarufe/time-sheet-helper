namespace TimeSheetHelper.Core.Forecast;

/// <summary>A task you can log time against in Forecast, cached locally from the timesheet page.</summary>
public sealed class ForecastTask
{
    public int Id { get; set; }

    /// <summary>Identifier used by Forecast (task id when known, otherwise "project/task" path).</summary>
    public required string ExternalId { get; set; }

    public required string ProjectName { get; set; }
    public string? ProjectCode { get; set; }
    public string? ClientName { get; set; }
    public required string TaskName { get; set; }
    public bool IsActive { get; set; } = true;

    /// <summary>Starred by the user: listed first in the task picker. Never touched by a Forecast sync.</summary>
    public bool IsFavorite { get; set; }

    /// <summary>
    /// The task cannot be entered in Forecast through the MCP server (internal tasks): the hours classified on it are left out of the
    /// submission automatically. Set by the user; never touched by a Forecast sync or a list import.
    /// </summary>
    public bool ExcludeFromSubmission { get; set; }

    /// <summary>
    /// For internal time (no project, no task number): the id of its category of Forecast's non-project time, matched by name through the
    /// REST API. Set only when an API key is configured; lets the hours be registered through the REST API instead of by hand.
    /// </summary>
    public int? NonProjectTimeId { get; set; }

    public DateTime LastSeenUtc { get; set; }

    /// <summary>ExternalId of the built-in task that removes slots or meetings from the timesheet.</summary>
    public const string IgnoredExternalId = "ignored";

    public const string IgnoredLabel = "Ignoré";

    public bool IsIgnored => ExternalId == IgnoredExternalId;

    public string DisplayName => IsIgnored ? IgnoredLabel : $"{ClientName ?? ProjectName} / {TaskName}";
}
