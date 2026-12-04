using TimeSheetHelper.Core.Forecast;

namespace TimeSheetHelper.Forecast;

/// <summary>
/// Forecast internal time: registrations with no project and no task (Forecast lists them as "Non-project time"). The MCP server cannot
/// write them (<c>plan_time_registration_create</c> needs a project or a task), so their hours are entered by hand in Forecast.
/// </summary>
public static class InternalTime
{
    /// <summary>Project name Forecast gives to registrations without project.</summary>
    public const string NonProjectName = "Non-project time";

    private static readonly HashSet<string> ProjectNames =
        [Key("Internal Time"), Key(NonProjectName), Key(ForecastCodes.NoProject), Key("Temps interne")];

    /// <summary>A local task of internal time: no project code, no task number, and the internal time "project".</summary>
    public static bool Is(ForecastTask task) =>
        !task.IsIgnored
        && string.IsNullOrWhiteSpace(task.ProjectCode)
        && !ForecastCodes.TaskCode.IsMatch(task.ExternalId)
        && ProjectNames.Contains(Key(task.ProjectName));

    /// <summary>A registration Forecast holds without project (internal or idle time).</summary>
    public static bool IsNonProject(ForecastRemoteEntry entry) =>
        entry.ProjectId is null && entry.TaskCode is null && entry.ProjectName is { } name && Key(name) == Key(NonProjectName);

    /// <summary>
    /// The category of Forecast's non-project time an internal task stands for: the only internal category with the same name (case,
    /// accents and punctuation aside). Null when the task is not internal time, or no category or several match.
    /// </summary>
    public static int? CategoryOf(ForecastTask task, IReadOnlyList<ForecastNonProjectTime> categories)
    {
        if (!Is(task))
            return null;
        var name = Key(task.TaskName);
        var matches = categories.Where(c => c.IsInternalTime && Key(c.Name) == name).Select(c => c.Id).Distinct().ToList();
        return matches.Count == 1 ? matches[0] : null;
    }

    private static string Key(string text) => new(ForecastCodes.Normalize(text).Where(char.IsLetterOrDigit).ToArray());
}
