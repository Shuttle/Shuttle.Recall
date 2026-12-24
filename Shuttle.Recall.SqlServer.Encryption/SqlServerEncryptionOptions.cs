namespace Shuttle.Recall.SqlServer.Encryption;

public class SqlServerEncryptionOptions
{
    public const string SectionName = "Shuttle:Recall:SqlServer:Encryption";
    public TimeSpan CommandTimeout { get; set; } = TimeSpan.FromSeconds(30);
    public bool ConfigureDatabase { get; set; } = true;

    /// <summary>
    ///     Should be a different database to that of the events, so that the keys are backed up separately.
    /// </summary>
    public string ConnectionString { get; set; } = string.Empty;

    /// <summary>
    ///     How long a service scope may reuse the last key it retrieved, which prevents a query for every event of a stream.
    ///     This is also how long a destroyed key may remain in use.  Use `TimeSpan.Zero` to always query the database.
    /// </summary>
    public TimeSpan KeyCacheDuration { get; set; } = TimeSpan.FromSeconds(5);

    public string Schema { get; set; } = "dbo";
}
