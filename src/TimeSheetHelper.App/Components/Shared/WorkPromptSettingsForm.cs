using System.Globalization;
using System.Text.Json.Nodes;
using TimeSheetHelper.App.Services;

namespace TimeSheetHelper.App.Components.Shared;

/// <summary>
/// Editable copy of the user-facing settings of the "Sur quoi travaillez-vous ?" question (Notifications page):
/// on/off, frequency and active hours per day. The other <see cref="WorkPromptOptions"/> stay in appsettings.json.
/// </summary>
public sealed class WorkPromptSettingsForm
{
    private static readonly CultureInfo French = CultureInfo.GetCultureInfo("fr-CA");

    /// <summary>Days in the order of the week shown to the user (Monday first).</summary>
    public static readonly IReadOnlyList<DayOfWeek> WeekOrder =
    [
        DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday,
        DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday,
    ];

    public bool Enabled { get; set; }

    public WorkPromptFrequency Frequency { get; set; }

    /// <summary>Period of the fixed frequency, in minutes (kept as typed, even when the fixed mode is off).</summary>
    public int? FixedMinutes { get; set; }

    public IReadOnlyList<DayRow> Days { get; private init; } = [];

    public sealed class DayRow
    {
        public required DayOfWeek Day { get; init; }

        public bool Enabled { get; set; }

        public TimeOnly? Start { get; set; }

        public TimeOnly? End { get; set; }

        /// <summary>« Lundi ».</summary>
        public string Label => DayName(Day);
    }

    public static int MinFixedMinutes => (int)WorkPromptOptions.MinFixedInterval.TotalMinutes;

    public static int MaxFixedMinutes => (int)WorkPromptOptions.MaxFixedInterval.TotalMinutes;

    public static string DayName(DayOfWeek day) => TimesheetUi.Capitalize(French.DateTimeFormat.GetDayName(day));

    public static WorkPromptSettingsForm From(WorkPromptOptions options) => new()
    {
        Enabled = options.Enabled,
        Frequency = options.Frequency,
        FixedMinutes = (int)Math.Round(options.FixedInterval.TotalMinutes),
        Days = WeekOrder.Select(day =>
        {
            var hours = options.Schedule.GetValueOrDefault(day);
            var fallback = WorkPromptOptions.DefaultSchedule()[day];
            return new DayRow
            {
                Day = day,
                Enabled = hours?.Enabled ?? false,
                Start = TimeOnly.FromTimeSpan(Clamp(hours?.Start ?? fallback.Start)),
                End = TimeOnly.FromTimeSpan(Clamp(hours?.End ?? fallback.End)),
            };
        }).ToList(),
    };

    /// <summary>What prevents saving, in French; empty when the form is valid.</summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (Frequency == WorkPromptFrequency.Fixed && (FixedMinutes is not { } minutes || minutes < MinFixedMinutes || minutes > MaxFixedMinutes))
            errors.Add($"La période doit être entre {MinFixedMinutes} et {MaxFixedMinutes} minutes.");

        foreach (var row in Days.Where(d => d.Enabled))
        {
            if (row.Start is not { } start || row.End is not { } end)
                errors.Add($"{row.Label} : indiquez l'heure de début et de fin.");
            else if (start >= end)
                errors.Add($"{row.Label} : l'heure de début doit précéder l'heure de fin.");
        }

        return errors;
    }

    /// <summary>The keys saved in the "WorkPrompt" section of the settings file, in configuration format.</summary>
    public JsonObject ToJson()
    {
        var schedule = new JsonObject();
        foreach (var row in Days)
        {
            var fallback = WorkPromptOptions.DefaultSchedule()[row.Day];
            schedule[row.Day.ToString()] = new JsonObject
            {
                ["Enabled"] = row.Enabled,
                ["Start"] = Format(row.Start?.ToTimeSpan() ?? fallback.Start),
                ["End"] = Format(row.End?.ToTimeSpan() ?? fallback.End),
            };
        }

        var minutes = Math.Clamp(FixedMinutes ?? 60, MinFixedMinutes, MaxFixedMinutes);
        return new JsonObject
        {
            ["Enabled"] = Enabled,
            ["Frequency"] = Frequency.ToString(),
            ["FixedInterval"] = Format(TimeSpan.FromMinutes(minutes)),
            ["Schedule"] = schedule,
        };
    }

    /// <summary>Same values as <paramref name="other"/> once saved.</summary>
    public bool SameAs(WorkPromptSettingsForm other) => JsonNode.DeepEquals(ToJson(), other.ToJson());

    /// <summary>One line describing the saved settings, for the page: frequency, then active days and hours.</summary>
    public static string Summary(WorkPromptOptions options)
    {
        if (!options.Enabled)
            return "Désactivée.";

        var frequency = options.Frequency == WorkPromptFrequency.Fixed
            ? $"Toutes les {Duration(options.ClampedFixedInterval)}"
            : "Automatique, quand l'activité est incertaine";
        var days = WeekOrder
            .Select(d => (Day: d, Hours: options.Schedule.GetValueOrDefault(d)))
            .Where(d => d.Hours is { Enabled: true } h && h.Start < h.End)
            .ToList();
        if (days.Count == 0)
            return frequency + ", mais aucun jour n'est actif.";

        // Days sharing the same hours are listed together: « lun, mar, mer 08:00–18:00 ; sam 10:00–12:00 ».
        var groups = days
            .GroupBy(d => (d.Hours!.Start, d.Hours.End))
            .Select(g => string.Join(", ", g.Select(d => French.DateTimeFormat.GetAbbreviatedDayName(d.Day).TrimEnd('.')))
                + $" {g.Key.Start:hh\\:mm}–{g.Key.End:hh\\:mm}");
        return frequency + " · " + string.Join(" ; ", groups) + ".";
    }

    /// <summary>« 1 h 30 », « 45 min ».</summary>
    public static string Duration(TimeSpan span)
    {
        var total = (int)Math.Round(span.TotalMinutes);
        var (hours, minutes) = (total / 60, total % 60);
        return hours == 0 ? $"{minutes} min" : minutes == 0 ? $"{hours} h" : $"{hours} h {minutes:00}";
    }

    private static string Format(TimeSpan span) => span.ToString("c", CultureInfo.InvariantCulture);

    // TimeOnly cannot hold 24:00 or more; the configuration could (end of day).
    private static TimeSpan Clamp(TimeSpan span) =>
        span < TimeSpan.Zero ? TimeSpan.Zero : span >= TimeSpan.FromDays(1) ? new TimeSpan(23, 59, 0) : span;
}
