using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Shuttle.Contract;

namespace Shuttle.Recall.SqlServer.Storage;

public class EventTypeQuery(ISqlServerStorageSchemaAccessor schemaAccessor, SqlServerStorageDbContext dbContext) : IEventTypeQuery
{
    public async Task<IEnumerable<Query.EventType>> SearchAsync(Query.EventType.Specification specification, CancellationToken cancellationToken = default)
    {
        Guard.AgainstNull(specification);

        var connection = dbContext.Database.GetDbConnection();

        await using var command = connection.CreateCommand();

        command.Transaction = dbContext.Database.CurrentTransaction?.GetDbTransaction();

        command.CommandText = $@"
SELECT {(specification.MaximumRows > 0 ? $"TOP {specification.MaximumRows}" : string.Empty)}
    [Id],
    [TypeName]
FROM
    [{schemaAccessor.Schema}].[EventType]
WHERE
    [TypeName] LIKE '%' + @TypeNameMatch + '%'
{(
    !specification.HasIds
        ? string.Empty
        : $"AND [Id] IN ({string.Join(",", specification.Ids.Select(id => $"'{id}'"))})"
)}
ORDER BY
    [TypeName]
";

        command.Parameters.Add(new SqlParameter("@TypeNameMatch", specification.TypeNameMatch));

        if (connection.State != ConnectionState.Open)
        {
            await connection.OpenAsync(cancellationToken);
        }

        var result = new List<Query.EventType>();

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        while (await reader.ReadAsync(cancellationToken))
        {
            result.Add(new()
            {
                Id = reader.GetGuid(0),
                TypeName = reader.GetString(1)
            });
        }

        return result;
    }
}
