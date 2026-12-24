namespace Shuttle.Recall.WebApi.Contracts.v1;

public class Projection
{
    public DateTimeOffset? DeferredUntil { get; set; }
    public int FailureCount { get; set; }
    public string? FailureMessage { get; set; }
    public string Name { get; set; } = string.Empty;
    public long SequenceNumber { get; set; }

    public class Specification
    {
        public bool? Deferred { get; set; }
        public int FailureCountStart { get; set; }
        public int MaximumRows { get; set; }
        public string NameMatch { get; set; } = string.Empty;
        public long SequenceNumberStart { get; set; }
    }
}