namespace Shuttle.Recall;

public class EventStoreRebuildResult
{
    public int ProjectionsReset { get; set; }
    public Dictionary<string, int> ProjectionTableRowsRemoved { get; } = [];
}
