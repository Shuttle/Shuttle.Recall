namespace Shuttle.Recall.SqlServer.Storage;

public class SqlServerStorageOptions
{
    public const string SectionName = "Shuttle:Recall:SqlServer:Storage";
    public const int MinimumIdKeySecretLength = 32;
    public TimeSpan CommandTimeout { get; set; } = TimeSpan.FromSeconds(30);
    public bool ConfigureDatabase { get; set; } = true;

    public string ConnectionString { get; set; } = string.Empty;
    /// <summary>
    ///     The secret used to hash the keys of the `IIdKeyRepository`; required only when the repository is used.  It has to be the
    ///     same for every application that uses the database, and the existing keys cannot be used if it is lost or changed.
    /// </summary>
    public string IdKeySecret { get; set; } = string.Empty;

    public int PrimitiveEventSequencerLimit { get; set; } = 100;
    public string Schema { get; set; } = "dbo";
}