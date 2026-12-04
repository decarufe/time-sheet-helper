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

    [Fact]
    public void A_registration_without_project_is_non_project_time()
    {
        Assert.True(InternalTime.IsNonProject(new ForecastRemoteEntry(null, null, new DateOnly(2026, 11, 4), 1m, null, ProjectName: "Non-project time")));
        Assert.False(InternalTime.IsNonProject(new ForecastRemoteEntry(null, null, new DateOnly(2026, 11, 4), 1m, null, ProjectId: "877", ProjectName: "Nexus")));
        Assert.False(InternalTime.IsNonProject(new ForecastRemoteEntry(null, "T1", new DateOnly(2026, 11, 4), 1m, null, ProjectName: "Alpha")));
    }
}
