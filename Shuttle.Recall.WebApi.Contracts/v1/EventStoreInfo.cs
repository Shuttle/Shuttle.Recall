namespace Shuttle.Recall.WebApi.Contracts.v1;

public class EventStoreInfo
{
    public bool HasAccess { get; set; }
    public string Name { get; set; } = string.Empty;
    public List<string> ProjectionTables { get; set; } = [];
}