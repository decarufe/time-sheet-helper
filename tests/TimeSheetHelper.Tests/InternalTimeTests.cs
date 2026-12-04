using TimeSheetHelper.Core.Forecast;
using TimeSheetHelper.Forecast;

namespace TimeSheetHelper.Tests;

/// <summary>Which local tasks are Forecast internal time (no project, no task number): the MCP server cannot write them.</summary>
public sealed class InternalTimeTests
{
    private static ForecastTask Task(string externalId, string project, string? projectCode = null) =>
        new() { ExternalId = externalId, ProjectName = project, ProjectCode = projectCode, TaskName = "Sport" };

    [Theory]
    [InlineData("Internal Time/Sport", "Internal Time")]
    [InlineData("internal time/Sport", "  internal   TIME ")]
    [InlineData("Non-project time/Sport", "Non-project time")]
    [InlineData("(sans projet)/Sport", ForecastCodes.NoProject)]
    public void A_task_without_project_code_nor_task_number_in_the_internal_time_project_is_internal(string externalId, string project) =>
        Assert.True(InternalTime.Is(Task(externalId, project)));

    [Fact]
    public void A_task_with_a_task_number_is_not_internal() =>
        Assert.False(InternalTime.Is(Task("T35647", "Internal Time")));

    [Fact]
    public void A_task_with_a_project_code_is_not_internal() =>
        Assert.False(InternalTime.Is(Task("Internal Time/Sport", "Internal Time", "P1078")));

    [Fact]
    public void A_task_of_an_ordinary_project_is_not_internal() =>
        Assert.False(InternalTime.Is(Task("Nexus - Ingénerie/Sport", "Nexus - Ingénerie")));

    [Fact]
    public void The_built_in_ignored_task_is_not_internal() =>
        Assert.False(InternalTime.Is(new ForecastTask { ExternalId = ForecastTask.IgnoredExternalId, ProjectName = "Internal Time", TaskName = "Ignoré" }));

    private static readonly IReadOnlyList<ForecastNonProjectTime> Categories =
    [
        new(11, "Sport / Développement professionnel / Bénévolat", true),
        new(12, "Formation", true),
        new(13, "Vacances", false),
        new(14, "Réunion", true),
        new(15, "réunion ", true),
    ];

    [Theory]
    [InlineData("sport / developpement professionnel / benevolat", 11)]
    [InlineData("FORMATION", 12)]
    public void A_task_of_internal_time_is_matched_to_its_category_by_name(string taskName, int expected) =>
        Assert.Equal(expected, InternalTime.CategoryOf(new ForecastTask { ExternalId = $"Internal Time/{taskName}", ProjectName = "Internal Time", TaskName = taskName }, Categories));

    [Fact]
    public void A_category_that_is_not_internal_time_or_ambiguous_or_unknown_is_not_matched()
    {
        ForecastTask Named(string name) => new() { ExternalId = $"Internal Time/{name}", ProjectName = "Internal Time", TaskName = name };

        Assert.Null(InternalTime.CategoryOf(Named("Vacances"), Categories));
        Assert.Null(InternalTime.CategoryOf(Named("Réunion"), Categories));
        Assert.Null(InternalTime.CategoryOf(Named("Lecture"), Categories));
        Assert.Null(InternalTime.CategoryOf(new ForecastTask { ExternalId = "T12", ProjectName = "Alpha", TaskName = "Formation" }, Categories));
    }

    [Fact]
    public void A_registration_without_project_is_non_project_time()
    {
        Assert.True(InternalTime.IsNonProject(new ForecastRemoteEntry(null, null, new DateOnly(2026, 11, 4), 1m, null, ProjectName: "Non-project time")));
        Assert.False(InternalTime.IsNonProject(new ForecastRemoteEntry(null, null, new DateOnly(2026, 11, 4), 1m, null, ProjectId: "877", ProjectName: "Nexus")));
        Assert.False(InternalTime.IsNonProject(new ForecastRemoteEntry(null, "T1", new DateOnly(2026, 11, 4), 1m, null, ProjectName: "Alpha")));
    }
}
