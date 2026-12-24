using System.Data;
using System.Diagnostics.CodeAnalysis;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Shuttle.Contract;

namespace Shuttle.Recall.SqlServer.Storage;

[SuppressMessage("Security", "EF1002:Risk of vulnerability to SQL injection", Justification = "Schema and table names are from trusted configuration sources")]
public class EventTypeRepository(ISqlServerStorageSchemaAccessor schemaAccessor, SqlServerStorageDbContext dbContext) : IEventTypeRepository
{
    private readonly Dictionary<string, Guid> _cache = new();
    private readonly SqlServerStorageDbContext _dbContext = Guard.AgainstNull(dbContext);
    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly ISqlServerStorageSchemaAccessor _schemaAccessor = Guard.AgainstNull(schemaAccessor);

    public async Task<Guid> GetIdAsync(string typeName, CancellationToken cancellationToken = default)
    {
        Guard.AgainstEmpty(typeName);

        await _lock.WaitAsync(cancellationToken);

        try
        {
            var key = typeName.ToLower();

            if (!_cache.ContainsKey(key))
            {
                var connection = _dbContext.Database.GetDbConnection();

                await using var command = connection.CreateCommand();

                command.CommandText = @$"
IF NOT EXISTS (SELECT 1 FROM [{_schemaAccessor.Schema}].[EventType] WHERE TypeName = @TypeName)
BEGIN
    INSERT INTO [{_schemaAccessor.Schema}].[EventType] 
    (
        Id, 
        TypeName
    ) 
    VALUES 
    (
        @Id, 
        @TypeName
    );
END
SELECT Id FROM [{_schemaAccessor.Schema}].[EventType] WHERE TypeName = @TypeName;
";

                command.Parameters.Add(new SqlParameter("@TypeName", typeName));
                command.Parameters.Add(new SqlParameter("@Id", Guid.NewGuid()));

                if (connection.State != ConnectionState.Open)
                {
                    await connection.OpenAsync(cancellationToken);
                }

                var result = await command.ExecuteScalarAsync(cancellationToken);

                if (result != null)
                {
                    _cache.Add(key, (Guid)result);
                }
            }

            return _cache[key];
        }
        finally
        {
            _lock.Release();
        }
    }
}