namespace Shuttle.Recall.SqlServer.EventProcessing;

public class SqlServerEventProcessingOptions
{
    public const string SectionName = "Shuttle:Recall:SqlServer:EventProcessing";
    public TimeSpan CacheDuration { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>
    ///     How long the immediate handling of events waits while the projection is being processed in the background.  The
    ///     events are left to the background processing when the timeout expires.
    /// </summary>
    public TimeSpan ImmediateConsistencyLockTimeout { get; set; } = TimeSpan.FromSeconds(5);

    public int MaximumCacheSize { get; set; } = 1000;
    public TimeSpan ProjectionLockTimeout { get; set; } = TimeSpan.FromSeconds(30);

    public int ProjectionPrefetchCount { get; set; } = 100;
}