using System.Data;
using System.Diagnostics.CodeAnalysis;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Shuttle.Recall.SqlServer.Storage;

[SuppressMessage("Security", "EF1002:Risk of vulnerability to SQL injection", Justification = "Schema and table names are from trusted configuration sources")]
public class IdKeyRepository(ISqlServerStorageSchemaAccessor schemaAccessor, SqlServerStorageDbContext dbContext, IIdKeyHashingService idKeyHashingService) : IIdKeyRepository
{
    public async Task AddAsync(Guid id, string key, CancellationToken cancellationToken = default)
    {
        await dbContext.Database.ExecuteSqlRawAsync(@$"
INSERT INTO [{schemaAccessor.Schema}].[IdKey]
(
    [Id], 
    [Hash]
) 
VALUES 
(
    @Id, 
    @Hash
);
",
            [
                new SqlParameter("@Id", id),
                HashParameter("@Hash", key)
            ],
            cancellationToken
        );
    }

    public async ValueTask<bool> ContainsAsync(string key, CancellationToken cancellationToken = default)
    {
        return await dbContext.Database.SqlQueryRaw<int>($"SELECT COUNT(1) [Value] FROM [{schemaAccessor.Schema}].[IdKey] WHERE [Hash] = @Hash", HashParameter("@Hash", key)).SingleOrDefaultAsync(cancellationToken) > 0;
    }

    public async ValueTask<bool> ContainsAsync(Guid id, CancellationToken cancellationToken = default)
    {
        return await dbContext.Database.SqlQueryRaw<int>($"SELECT COUNT(1) [Value] FROM [{schemaAccessor.Schema}].[IdKey] WHERE [Id] = @Id", new SqlParameter("@Id", id)).SingleOrDefaultAsync(cancellationToken) > 0;
    }

    public async ValueTask<Guid?> FindAsync(string key, CancellationToken cancellationToken = default)
    {
        return await dbContext.Database.SqlQueryRaw<Guid?>($"SELECT [Id] [Value] FROM [{schemaAccessor.Schema}].[IdKey] WHERE [Hash] = @Hash", HashParameter("@Hash", key)).SingleOrDefaultAsync(cancellationToken);
    }

    public async Task RekeyAsync(string key, string rekey, CancellationToken cancellationToken = default)
    {
        await dbContext.Database.ExecuteSqlRawAsync(@$"
UPDATE 
    [{schemaAccessor.Schema}].[IdKey] 
SET 
    [Hash] = @NewHash 
WHERE 
    [Hash] = @OldHash;",
            [
                HashParameter("@OldHash", key),
                HashParameter("@NewHash", rekey)
            ],
            cancellationToken);
    }

    public async Task RemoveAsync(string key, CancellationToken cancellationToken = default)
    {
        await dbContext.Database.ExecuteSqlRawAsync(@$"
DELETE FROM 
    [{schemaAccessor.Schema}].[IdKey] 
WHERE 
    [Hash] = @Hash;",
            [
                HashParameter("@Hash", key)
            ],
            cancellationToken);
    }

    public async Task RemoveAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await dbContext.Database.ExecuteSqlRawAsync(@$"
DELETE FROM 
    [{schemaAccessor.Schema}].[IdKey] 
WHERE 
    [Id] = @Id;",
            [
                new SqlParameter("@Id", id)
            ],
            cancellationToken);
    }

    private SqlParameter HashParameter(string name, string key)
    {
        return new(name, SqlDbType.Binary, 32) { Value = idKeyHashingService.Hash(key) };
    }
}
