using System.Data;
using System.Diagnostics.CodeAnalysis;
using Microsoft.EntityFrameworkCore;
using Shuttle.Contract;

namespace Shuttle.Recall.SqlServer.EventProcessing;

[SuppressMessage("Security", "EF1002:Risk of vulnerability to SQL injection", Justification = "Schema and table names are from trusted configuration sources")]
public class EventStoreRebuilder(IProjectionRepository projectionRepository, SqlServerEventProcessingDbContext dbContext) : IEventStoreRebuilder
{
    public async Task<EventStoreRebuildResult> RebuildAsync(EventStoreRebuild rebuild, CancellationToken cancellationToken = default)
    {
        Guard.AgainstNull(rebuild);

        var result = new EventStoreRebuildResult();

        await using var transaction = await dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);

        foreach (var projectionTable in rebuild.ProjectionTables)
        {
            result.ProjectionTableRowsRemoved[projectionTable] = await dbContext.Database.ExecuteSqlRawAsync($"DELETE FROM {GetQuotedTableName(projectionTable)};", cancellationToken);
        }

        result.ProjectionsReset = await projectionRepository.ResetAsync(rebuild.ProjectionNames, cancellationToken);

        await transaction.CommitAsync(cancellationToken);

        return result;
    }

    private static string GetQuotedTableName(string tableName)
    {
        var parts = Guard.AgainstEmpty(tableName)
            .Split('.', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(part => $"[{part.TrimStart('[').TrimEnd(']').Replace("]", "]]")}]")
            .ToList();

        return parts.Count is < 1 or > 3
            ? throw new InvalidOperationException(string.Format(Resources.ProjectionTableNameException, tableName))
            : string.Join(".", parts);
    }
}
