using Shuttle.Contract;

namespace Shuttle.Recall;

public class Projection(string name, long sequenceNumber, int failureCount = 0, DateTimeOffset? deferredUntil = null, string? failureMessage = null)
{
    public DateTimeOffset? DeferredUntil { get; private set; } = deferredUntil;
    public int FailureCount { get; private set; } = failureCount;
    public string? FailureMessage { get; private set; } = failureMessage;
    public string Name { get; } = Guard.AgainstEmpty(name);
    public long SequenceNumber { get; private set; } = sequenceNumber;

    /// <summary>
    ///     Records that the event with the given sequence number has been processed successfully, which also clears the
    ///     failure count and message.
    /// </summary>
    public Projection Commit(long sequenceNumber)
    {
        if (sequenceNumber >= SequenceNumber)
        {
            SequenceNumber = sequenceNumber;
        }

        FailureCount = 0;
        FailureMessage = null;

        return this;
    }

    public Projection Defer(DateTimeOffset? deferredUntil)
    {
        DeferredUntil = deferredUntil;
        return this;
    }

    public Projection Failed(string? failureMessage)
    {
        FailureCount++;
        FailureMessage = failureMessage;
        return this;
    }
}