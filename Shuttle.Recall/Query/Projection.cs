using Shuttle.Contract;

namespace Shuttle.Recall.Query;

public class Projection
{
    public DateTimeOffset? DeferredUntil { get; set; }
    public int FailureCount { get; set; }
    public string? FailureMessage { get; set; }
    public string Name { get; set; } = string.Empty;
    public long SequenceNumber { get; set; }

    public Recall.Projection ToActual()
    {
        return new(Name, SequenceNumber, FailureCount, DeferredUntil, FailureMessage);
    }

    public class Specification
    {
        public bool? Deferred { get; set; }
        public int? FailureCountStart { get; set; }
        public int MaximumRows { get; private set; }
        public string NameMatch { get; private set; } = string.Empty;
        public long? SequenceNumberStart { get; set; }

        public Specification WithDeferred(bool deferred)
        {
            Deferred = deferred;
            return this;
        }

        public Specification WithFailureCountStart(int failureCountStart)
        {
            FailureCountStart = failureCountStart;
            return this;
        }

        public Specification WithMaximumRows(int maximumRows)
        {
            MaximumRows = maximumRows;
            return this;
        }

        public Specification WithNameMatch(string nameMatch)
        {
            NameMatch = Guard.AgainstEmpty(nameMatch);
            return this;
        }

        public Specification WithSequenceNumberStart(long sequenceNumberStart)
        {
            SequenceNumberStart = sequenceNumberStart;
            return this;
        }
    }
}