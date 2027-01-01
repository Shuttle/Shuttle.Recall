using System.Text.Json.Serialization;

namespace Shuttle.Recall.WebApi.Contracts.v1;

// A request that still contains a sequence number, from which events used to be removed, is rejected rather than ignored.
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public class Rebuild
{
    /// <summary>
    ///     The projections that should be reset to start processing from the beginning of the event store.
    /// </summary>
    public List<string> ProjectionNames { get; set; } = [];

    /// <summary>
    ///     The projection tables (as configured for the event store) that should be cleared.
    /// </summary>
    public List<string> ProjectionTables { get; set; } = [];

    public class Result
    {
        public Dictionary<string, int> ProjectionTableRowsRemoved { get; set; } = [];
        public int ProjectionsReset { get; set; }
    }
}