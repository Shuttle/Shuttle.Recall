namespace Shuttle.Recall.SqlServer.Storage;

public class SqlServerStorageOptions
{
    public const string SectionName = "Shuttle:Recall:SqlServer:Storage";
    public TimeSpan CommandTimeout { get; set; } = TimeSpan.FromSeconds(30);
    public bool ConfigureDatabase { get; set; } = true;

    public string ConnectionString { get; set; } = string.Empty;
    public int PrimitiveEventSequencerLimit { get; set; } = 100;
    public string Schema { get; set; } = "dbo";
}