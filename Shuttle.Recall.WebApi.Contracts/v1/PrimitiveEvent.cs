namespace Shuttle.Recall.WebApi.Contracts.v1;

public class PrimitiveEvent
{
    public class Specification
    {
        public List<string> EventTypes { get; set; } = [];
        public Guid? Id { get; set; }
        public int MaximumRows { get; set; }
        public long SequenceNumberStart { get; set; }
        public List<long> SequenceNumbers { get; set; } = [];
    }
}