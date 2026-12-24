namespace Shuttle.Recall.WebApi.Contracts.v1;

public class EventStoreResponse<T>
{
    public string? Exception { get; set; }
    public List<T> Items { get; set; } = [];
}