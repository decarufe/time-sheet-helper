using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using TimeSheetHelper.App.Components.Shared;
using TimeSheetHelper.App.Services;

namespace TimeSheetHelper.Tests.App;

public class WorkPromptSettingsFormTests
{
    private static WorkPromptOptions Bind(JsonObject section)
    {
        var json = new JsonObject { [WorkPromptOptions.SectionName] = section.DeepClone() }.ToJsonString();
        var configuration = new ConfigurationBuilder().AddJsonStream(new MemoryStream(Encoding.UTF8.GetBytes(json))).Build();
        return configuration.GetSection(WorkPromptOptions.SectionName).Get<WorkPromptOptions>() ?? new WorkPromptOptions();
    }

    [Fact]
    public void Defaults_show_the_week_from_monday_with_weekdays_active()
    {
        var form = WorkPromptSettingsForm.From(new WorkPromptOptions());

        Assert.True(form.Enabled);
        Assert.Equal(WorkPromptFrequency.Auto, form.Frequency);
        Assert.Equal(60, form.FixedMinutes);
        Assert.Equal(["Lundi", "Mardi", "Mercredi", "Jeudi", "Vendredi", "Samedi", "Dimanche"], form.Days.Select(d => d.Label));
        Assert.Equal([true, true, true, true, true, false, false], form.Days.Select(d => d.Enabled));
        Assert.All(form.Days, d => Assert.Equal((new TimeOnly(8, 0), new TimeOnly(18, 0)), (d.Start, d.End)));
        Assert.Empty(form.Validate());
    }

    [Fact]
    public void Saved_values_come_back_through_the_configuration()
    {
        var form = WorkPromptSettingsForm.From(new WorkPromptOptions());
        form.Enabled = false;
        form.Frequency = WorkPromptFrequency.Fixed;
        form.FixedMinutes = 90;
        form.Days[0].Start = new TimeOnly(7, 30);
        form.Days[4].Enabled = false;
        form.Days[5].Enabled = true;
        form.Days[5].End = new TimeOnly(12, 0);

        var options = Bind(form.ToJson());

        Assert.False(options.Enabled);
        Assert.Equal(WorkPromptFrequency.Fixed, options.Frequency);
        Assert.Equal(TimeSpan.FromMinutes(90), options.FixedInterval);
        Assert.Equal(TimeSpan.FromHours(7.5), options.Schedule[DayOfWeek.Monday].Start);
        Assert.False(options.Schedule[DayOfWeek.Friday].Enabled);
        Assert.True(options.Schedule[DayOfWeek.Saturday].Enabled);
        Assert.Equal(TimeSpan.FromHours(12), options.Schedule[DayOfWeek.Saturday].End);
        Assert.True(form.SameAs(WorkPromptSettingsForm.From(options)));
        Assert.False(form.SameAs(WorkPromptSettingsForm.From(new WorkPromptOptions())));
    }

    [Fact]
    public void Start_must_precede_end_on_active_days_only()
    {
        var form = WorkPromptSettingsForm.From(new WorkPromptOptions());
        form.Days[1].End = new TimeOnly(8, 0);
        form.Days[2].Start = null;
        form.Days[6].End = new TimeOnly(7, 0); // Sunday is off: not checked

        Assert.Equal(
            ["Mardi : l'heure de début doit précéder l'heure de fin.", "Mercredi : indiquez l'heure de début et de fin."],
            form.Validate());
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData(10, false)]
    [InlineData(15, true)]
    [InlineData(480, true)]
    [InlineData(481, false)]
    public void Fixed_period_must_be_between_15_minutes_and_8_hours(int? minutes, bool valid)
    {
        var form = WorkPromptSettingsForm.From(new WorkPromptOptions());
        form.FixedMinutes = minutes;

        Assert.Empty(form.Validate()); // auto: the period is not used

        form.Frequency = WorkPromptFrequency.Fixed;
        Assert.Equal(valid, form.Validate().Count == 0);
    }

    [Fact]
    public void Summary_describes_the_saved_settings()
    {
        var options = new WorkPromptOptions();
        Assert.Equal("Automatique, quand l'activité est incertaine · lun, mar, mer, jeu, ven 08:00–18:00.", WorkPromptSettingsForm.Summary(options));

        options.Frequency = WorkPromptFrequency.Fixed;
        options.FixedInterval = TimeSpan.FromMinutes(90);
        options.Schedule[DayOfWeek.Saturday] = new WorkPromptDayHours { Enabled = true, Start = TimeSpan.FromHours(10), End = TimeSpan.FromHours(12) };
        Assert.Equal("Toutes les 1 h 30 · lun, mar, mer, jeu, ven 08:00–18:00 ; sam 10:00–12:00.", WorkPromptSettingsForm.Summary(options));

        foreach (var hours in options.Schedule.Values)
            hours.Enabled = false;
        Assert.Equal("Toutes les 1 h 30, mais aucun jour n'est actif.", WorkPromptSettingsForm.Summary(options));

        options.Enabled = false;
        Assert.Equal("Désactivée.", WorkPromptSettingsForm.Summary(options));
    }

    [Theory]
    [InlineData(45, "45 min")]
    [InlineData(60, "1 h")]
    [InlineData(135, "2 h 15")]
    public void Durations_are_in_french(int minutes, string expected)
    {
        Assert.Equal(expected, WorkPromptSettingsForm.Duration(TimeSpan.FromMinutes(minutes)));
    }
}

public sealed class UserSettingsFileTests : IDisposable
{
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("tsh-settings-");

    private string FilePath => Path.Combine(_dir.FullName, UserSettingsFile.FileName);

    public void Dispose() => _dir.Delete(recursive: true);

    [Fact]
    public void Merge_replaces_the_written_keys_and_keeps_the_others()
    {
        var root = JsonNode.Parse("""{ "Other": { "A": 1 }, "workprompt": { "enabled": true, "Snooze": "00:10:00" } }""")!.AsObject();

        var merged = UserSettingsFile.Merge(root, "WorkPrompt", new JsonObject { ["Enabled"] = false });

        Assert.Equal(1, (int)merged["Other"]!["A"]!);
        var section = merged["workprompt"]!.AsObject();
        Assert.False((bool)section["Enabled"]!);
        Assert.Equal("00:10:00", (string)section["Snooze"]!);
        Assert.DoesNotContain(section, p => p.Key == "enabled");
    }

    [Fact]
    public void Merge_creates_the_section_when_missing_or_not_an_object()
    {
        Assert.False((bool)UserSettingsFile.Merge(null, "WorkPrompt", new JsonObject { ["Enabled"] = false })["WorkPrompt"]!["Enabled"]!);

        var root = JsonNode.Parse("""{ "WorkPrompt": 3 }""")!.AsObject();
        Assert.True((bool)UserSettingsFile.Merge(root, "WorkPrompt", new JsonObject { ["Enabled"] = true })["WorkPrompt"]!["Enabled"]!);
    }

    [Fact]
    public async Task Saved_settings_override_appsettings_at_once()
    {
        var builder = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["WorkPrompt:Enabled"] = "true" });
        UserSettingsFile.AddTo(builder, FilePath);
        var configuration = builder.Build();
        using var watchers = configuration as IDisposable; // stops the file watcher before the folder is deleted
        var sut = new UserSettingsFile(configuration, NullLogger<UserSettingsFile>.Instance, FilePath);

        await sut.SaveSectionAsync("WorkPrompt", new JsonObject { ["Enabled"] = false, ["Frequency"] = "Fixed" });

        Assert.Equal("False", configuration["WorkPrompt:Enabled"], ignoreCase: true);
        Assert.Equal("Fixed", configuration["WorkPrompt:Frequency"]);

        await sut.SaveSectionAsync("WorkPrompt", new JsonObject { ["Enabled"] = true });

        Assert.Equal("True", configuration["WorkPrompt:Enabled"], ignoreCase: true);
        Assert.Equal("Fixed", configuration["WorkPrompt:Frequency"]); // kept
        Assert.False(File.Exists(FilePath + ".tmp"));
    }

    [Fact]
    public async Task An_unreadable_file_is_replaced()
    {
        await File.WriteAllTextAsync(FilePath, "{ not json");
        var sut = new UserSettingsFile(new ConfigurationBuilder().Build(), NullLogger<UserSettingsFile>.Instance, FilePath);

        await sut.SaveSectionAsync("WorkPrompt", new JsonObject { ["Enabled"] = false });

        Assert.False((bool)JsonNode.Parse(await File.ReadAllTextAsync(FilePath))!["WorkPrompt"]!["Enabled"]!);
    }
}
