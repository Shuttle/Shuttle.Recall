namespace Shuttle.Recall;

/// <summary>
///     The state of the `RemoveEventStreamMiddleware`.
/// </summary>
public class RemoveEventStreamState(Guid id)
{
    public Guid Id { get; } = id;
}
