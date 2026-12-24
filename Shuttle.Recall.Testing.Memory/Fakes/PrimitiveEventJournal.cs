using Shuttle.Contract;

namespace Shuttle.Recall.Testing.Memory.Fakes;

public class PrimitiveEventJournal(PrimitiveEvent primitiveEvent)
{
    public bool Committed { get; private set; }
    public PrimitiveEvent PrimitiveEvent { get; private set; } = Guard.AgainstNull(primitiveEvent);

    public void Commit()
    {
        Committed = true;
    }

    public void Rewrite(byte[] eventEnvelope)
    {
        PrimitiveEvent = new(PrimitiveEvent.Id, PrimitiveEvent.EventId, PrimitiveEvent.Version, PrimitiveEvent.EventType, Guard.AgainstNull(eventEnvelope), PrimitiveEvent.RecordedAt, PrimitiveEvent.CorrelationId, PrimitiveEvent.SequenceNumber);
    }
}