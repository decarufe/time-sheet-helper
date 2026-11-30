using TimeSheetHelper.Core.Activities;

namespace TimeSheetHelper.Engine.Allocation;

/// <summary>
/// Short summary of what was used during a meeting ("Code : contoso/api · msedge : Pull request 12"): the longest active
/// activities of the slot, the meeting application itself left out. Shown to the user, never sent to Forecast.
/// </summary>
public static class ConsultedSummary
{
    public const string Separator = " · ";
    private const int MaxTitleLength = 50;

    public static string? Build(IEnumerable<(ActivityEvent Activity, TimeSpan Time)> activeTime, EngineOptions options, ISourceCatalog catalog)
    {
        var items = activeTime
            .Where(a => a.Time > TimeSpan.Zero && !IsMeetingApp(a.Activity, options))
            // An activity split over several candidates (learned feedback) is listed once.
            .GroupBy(a => a.Activity.Id == 0 ? (object)a.Activity : a.Activity.Id)
            .Select(g => (g.First().Activity, Time: g.Max(a => a.Time)))
            .Select(a => (a.Activity, a.Time, What: What(a.Activity), App: App(a.Activity, catalog)))
            .Where(a => a.What is not null || a.App is not null)
            // The same thing seen by two sources (the Code window and the VS Code extension) is one item.
            .GroupBy(a => (a.What ?? a.App)!, StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var longest = g.MaxBy(a => a.Time);
                return (Label: Label(longest.App, longest.What), Time: g.Aggregate(TimeSpan.Zero, (sum, a) => sum + a.Time));
            })
            .Where(i => i.Time >= options.MinConsultedDuration)
            .OrderByDescending(i => i.Time)
            .ThenBy(i => i.Label, StringComparer.Ordinal)
            .Take(Math.Max(1, options.MaxConsultedItems))
            .Select(i => i.Label)
            .ToList();

        return items.Count == 0 ? null : string.Join(Separator, items);
    }

    private static bool IsMeetingApp(ActivityEvent activity, EngineOptions options) =>
        activity.ProcessName is { } process && options.MeetingAppProcesses.Contains(process, StringComparer.OrdinalIgnoreCase);

    private static string? App(ActivityEvent activity, ISourceCatalog catalog) =>
        activity.Source == ActivitySource.Focus
            ? NullIfBlank(activity.ProcessName)
            : catalog.Get(activity.Source).DisplayName;

    private static string? What(ActivityEvent activity) =>
        NullIfBlank(activity.Repo)
        ?? NullIfBlank(Path.GetFileName(activity.FilePath))
        ?? NullIfBlank(LastSegment(activity.Folder))
        ?? Shorten(NullIfBlank(activity.Title) ?? NullIfBlank(activity.Subject));

    private static string Label(string? app, string? what) =>
        app is null ? what! : what is null ? app : $"{app} : {what}";

    private static string? LastSegment(string? folder) =>
        folder is null ? null : Path.GetFileName(folder.TrimEnd('\\', '/'));

    private static string? Shorten(string? text) =>
        text is null ? null : text.Length <= MaxTitleLength ? text : text[..(MaxTitleLength - 1)].TrimEnd() + "…";

    private static string? NullIfBlank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
