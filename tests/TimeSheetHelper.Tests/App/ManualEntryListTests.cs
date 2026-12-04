using TimeSheetHelper.App.Components.Shared;
using TimeSheetHelper.Core.Forecast;
using TimeSheetHelper.Core.Timesheets;
using TimeSheetHelper.Forecast;
using TimeSheetHelper.Forecast.Submission;

namespace TimeSheetHelper.Tests.App;

/// <summary>The « À saisir à la main dans Forecast » list of the day panel: what to type in Forecast's non-project time, and what it already holds.</summary>
public sealed class ManualEntryListTests
{
    private static readonly DateOnly Week = new(2026, 11, 30);
    private static readonly DateOnly Day = Week.AddDays(2);

    private static readonly ForecastCapabilities All = new(ForecastCapability.Available, ForecastCapability.Available, ForecastCapability.Available, null);

    private static readonly Dictionary<int, ForecastTask> Tasks = new()
    {
        [1] = new ForecastTask { Id = 1, ExternalId = "T1001", ProjectName = "Alpha", TaskName = "Dev" },
        [7] = new ForecastTask { Id = 7, ExternalId = "Internal Time/Sport", ProjectName = "Internal Time", TaskName = "Sport / Développement professionnel / Bénévolat" },
        [8] = new ForecastTask { Id = 8, ExternalId = "Internal Time/Formation", ProjectName = "Internal Time", TaskName = "Formation" },
    };

    private static DayPlan Plan(params ForecastRemoteEntry[] forecast) => DayPlanner.Plan(Week, Day,
    [
        new TimesheetEntry { Date = Day, ForecastTaskId = 1, Hours = 4m },
        new TimesheetEntry { Date = Day, ForecastTaskId = 7, Hours = 1m, Notes = "Course" },
        new TimesheetEntry { Date = Day, ForecastTaskId = 8, Hours = 2m },
    ], new ForecastDayRead(Day, forecast, true, null), null, new HashSet<int>(), Tasks, All);

    private static ForecastRemoteEntry NonProject(decimal hours) =>
        new(null, null, Day, hours, null, EntryId: "n1", ProjectName: InternalTime.NonProjectName);

    [Fact]
    public void Lists_each_internal_category_with_its_hours_and_notes()
    {
        var list = DayStateLabels.ManualEntries(Plan());

        Assert.Equal(
        [
            new ManualEntryLine("Formation", 2m, null),
            new ManualEntryLine("Sport / Développement professionnel / Bénévolat", 1m, "Course"),
        ], list.Lines);
        Assert.Equal("3 h de temps interne à saisir à la main dans Forecast (temps non-projet), puis « Relire Forecast ».", list.Help);
    }

    [Fact]
    public void Says_how_much_Forecast_already_holds_when_some_is_missing()
    {
        var list = DayStateLabels.ManualEntries(Plan(NonProject(2m)));

        Assert.Equal("Forecast contient déjà 2 h de temps interne ce jour sur les 3 h du brouillon : saisissez ce qui manque, puis « Relire Forecast ».", list.Help);
    }

    [Fact]
    public void Is_empty_once_Forecast_holds_the_internal_time()
    {
        var list = DayStateLabels.ManualEntries(Plan(NonProject(3m)));

        Assert.Empty(list.Lines);
        Assert.Null(list.Help);
    }
}
