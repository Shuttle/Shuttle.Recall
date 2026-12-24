namespace Shuttle.Recall.WebApi.Contracts.v1;

public class ClearDeferred
{
    /// <summary>
    ///     The names of the projections whose deferral should be cleared.  When empty, the deferral of all deferred
    ///     projections is cleared.
    /// </summary>
    public List<string> Names { get; set; } = [];
}