namespace Shuttle.Recall.WebApi.Contracts.v1;

public class RemoveEvents
{
    /// <summary>
    ///     All sequenced events with a sequence number greater than or equal to this value are permanently removed.
    /// </summary>
    public long SequenceNumberFromInclusive { get; set; }
}
