using TimeSheetHelper.Core.Forecast;
using TimeSheetHelper.Forecast;

namespace TimeSheetHelper.App.Components.Shared;

/// <summary>What the week grid says: the group of a task line, the tooltip and the copy of an hours cell (also used by the day panel of « Soumettre »).</summary>
public static class WeekGridLabels
{
    public const string SentGroup = "Envoyé à Forecast";

    public const string ManualGroup = "À saisir à la main dans Forecast";

    /// <summary>
    /// Internal time the application does not write: the REST API is unavailable or the task is not matched to a category of non-project
    /// time (same rule as the submission of a day). Its hours are entered by hand in Forecast.
    /// </summary>
    public static bool IsManualEntry(ForecastTask? task, bool restAvailable) =>
        task is not null && InternalTime.Is(task) && !(restAvailable && task.NonProjectTimeId is not null);

    /// <summary>The tooltip of an hours cell: its comments only, null when there are none (no tooltip then).</summary>
    public static string? CellTooltip(string? notes) =>
        string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();

    /// <summary>
    /// The tooltip of an hours cell: its confirmed, observed and unreviewed time, then its comments when there are some.
    /// Only the confirmed time is sent to Forecast.
    /// </summary>
    public static string CellTitle(decimal confirmed, decimal observed, decimal unreviewed, string? notes) =>
        TimesheetUi.HoursDetail(confirmed, observed, unreviewed) + (CellTooltip(notes) is { } text ? $"\n{text}" : "");

    public const string CopyFailed = "Le presse-papiers est inaccessible : le commentaire reste lisible dans l'infobulle de la cellule.";

    /// <summary>What a click on an hours cell does, for screen readers.</summary>
    public static string CopyHint(string? notes) =>
        CellTooltip(notes) is null ? "Aucun commentaire." : "Copier le commentaire.";

    /// <summary>What a click on an hours cell reports.</summary>
    public static string CopiedMessage(string? notes) =>
        CellTooltip(notes) is { } text ? $"Commentaire copié : « {text} »" : "Aucun commentaire à copier pour cette cellule.";
}
