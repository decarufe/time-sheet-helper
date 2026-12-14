namespace TimeSheetHelper.Storage;

/// <summary>A one-time data migration already applied: code that rewrites data once (schema migrations are EF's).</summary>
public sealed class DataMigration
{
    /// <summary>Name of the migration, e.g. <c>confirm-sent-days</c>.</summary>
    public string Key { get; set; } = "";

    public DateTime AppliedUtc { get; set; }
}
