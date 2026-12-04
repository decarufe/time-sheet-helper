using System.Net;
using System.Text;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TimeSheetHelper.Core.Forecast;
using TimeSheetHelper.Forecast;
using TimeSheetHelper.Storage;

namespace TimeSheetHelper.Tests;

/// <summary>Saving the REST API key: it is checked against Forecast, then every internal task is matched to its category of non-project time.</summary>
public sealed class InternalTimeSetupTests : IDisposable
{
    private sealed class Handler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }

    private sealed class Keys : IForecastApiKeyStore
    {
        public string? Key { get; private set; }

        public string? Get() => Key;

        public void Set(string key) => Key = key.Trim();

        public void Clear() => Key = null;
    }

    private sealed class Factory(Func<TimeSheetDbContext> create) : IDbContextFactory<TimeSheetDbContext>
    {
        public TimeSheetDbContext CreateDbContext() => create();
    }

    private sealed class Registrar : IInternalTimeRegistrar
    {
        public int Resets { get; private set; }

        public bool IsAvailable => true;

        public string? RefusedReason => null;

        public void Reset() => Resets++;

        public Task<ForecastRestResult> CreateAsync(int nonProjectTimeId, DateOnly date, decimal hours, string? notes, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ForecastRestResult> UpdateAsync(string entryId, decimal hours, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ForecastRestResult> DeleteAsync(string entryId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private const string Categories = """[{"id":11,"name":"Sport","is_internal_time":true},{"id":12,"name":"Formation","is_internal_time":true}]""";

    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly Keys _keys = new();
    private readonly Registrar _registrar = new();

    public InternalTimeSetupTests()
    {
        _connection.Open();
        using var db = Db();
        db.Database.EnsureCreated();
        db.ForecastTasks.AddRange(
            new ForecastTask { ExternalId = "Internal Time/Sport", ProjectName = "Internal Time", TaskName = "Sport" },
            new ForecastTask { ExternalId = "Internal Time/Lecture", ProjectName = "Internal Time", TaskName = "Lecture", NonProjectTimeId = 99 },
            new ForecastTask { ExternalId = "T12", ProjectName = "Alpha", TaskName = "Formation" });
        db.SaveChanges();
    }

    public void Dispose() => _connection.Dispose();

    private TimeSheetDbContext Db() => new(new DbContextOptionsBuilder<TimeSheetDbContext>().UseSqlite(_connection).Options);

    private InternalTimeSetup Setup(Handler handler) =>
        new(new ForecastRestClient(new HttpClient(handler), _keys, Options.Create(new ForecastOptions { RetryBaseDelay = TimeSpan.Zero }), NullLogger<ForecastRestClient>.Instance),
            _keys, _registrar, new Factory(Db));

    [Fact]
    public async Task A_working_key_is_kept_and_the_internal_tasks_are_matched_to_their_category()
    {
        var status = await Setup(new Handler(HttpStatusCode.OK, Categories)).SaveKeyAsync(" my-key ");

        Assert.Equal("my-key", _keys.Key);
        Assert.Equal((ForecastRestOutcome.Ok, 2, 1), (status.Outcome, status.Categories, status.Linked));
        Assert.Equal(["Internal Time / Lecture"], status.NotLinked);
        Assert.Equal(1, _registrar.Resets);
        await using var db = Db();
        Assert.Equal(11, db.ForecastTasks.Single(t => t.TaskName == "Sport").NonProjectTimeId);
        Assert.Null(db.ForecastTasks.Single(t => t.TaskName == "Lecture").NonProjectTimeId);
        Assert.Null(db.ForecastTasks.Single(t => t.ExternalId == "T12").NonProjectTimeId);
    }

    [Fact]
    public async Task A_rejected_key_is_not_kept()
    {
        var status = await Setup(new Handler(HttpStatusCode.Unauthorized, """{"message":"Invalid API key"}""")).SaveKeyAsync("bad-key");

        Assert.Equal(ForecastRestOutcome.Unauthorized, status.Outcome);
        Assert.Null(_keys.Key);
        await using var db = Db();
        Assert.Equal(99, db.ForecastTasks.Single(t => t.TaskName == "Lecture").NonProjectTimeId);
    }

    [Fact]
    public async Task Removing_the_key_unlinks_the_categories()
    {
        _keys.Set("my-key");

        await Setup(new Handler(HttpStatusCode.OK, Categories)).RemoveKeyAsync();

        Assert.Null(_keys.Key);
        await using var db = Db();
        Assert.All(db.ForecastTasks, t => Assert.Null(t.NonProjectTimeId));
    }

    [Fact]
    public async Task Without_a_key_the_status_says_so_without_calling_Forecast()
    {
        var handler = new Handler(HttpStatusCode.OK, Categories);

        var status = await Setup(handler).RefreshAsync();

        Assert.Equal(ForecastRestOutcome.NotConfigured, status.Outcome);
        Assert.Equal(0, handler.Calls);
    }
}
