using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Transactions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Shuttle.Contract;
using Shuttle.Recall.Encryption;

namespace Shuttle.Recall.SqlServer.Encryption;

/// <summary>
///     Stores one key per event stream.  An event stream that has had its key destroyed, even when it never had one, cannot be
///     given a new key.
///     Changes never take part in an ambient transaction: an event that has been saved would become unreadable if the creation of
///     its key could be rolled back.
/// </summary>
[SuppressMessage("Security", "EF1002:Risk of vulnerability to SQL injection", Justification = "Schema and table names are from trusted configuration sources")]
public class SqlServerEncryptionKeyStore(IOptions<SqlServerEncryptionOptions> sqlServerEncryptionOptions, SqlServerEncryptionDbContext dbContext) : IEncryptionKeyStore
{
    private CachedKey? _cachedKey;

    public async Task DestroyAsync(Guid streamId, CancellationToken cancellationToken = default)
    {
        Guard.AgainstEmpty(streamId);

        _cachedKey = null;

        using var transactionScope = SuppressTransaction();

        // when there is no key, a destroyed key is added so that one cannot be created afterwards
        await dbContext.Database.ExecuteSqlRawAsync($@"
SET XACT_ABORT ON;

BEGIN TRANSACTION;

UPDATE
    [{Schema}].[EncryptionKey] WITH (UPDLOCK, HOLDLOCK)
SET
    [Value] = NULL,
    [DestroyedAt] = ISNULL([DestroyedAt], @Now)
WHERE
    [StreamId] = @StreamId;

IF @@ROWCOUNT = 0
BEGIN
    INSERT INTO [{Schema}].[EncryptionKey]
        ([Id], [StreamId], [Value], [CreatedAt], [DestroyedAt])
    VALUES
        (@Id, @StreamId, NULL, @Now, @Now);
END

COMMIT TRANSACTION;
",
            [
                new SqlParameter("@Id", Guid.NewGuid()),
                new SqlParameter("@StreamId", streamId),
                new SqlParameter("@Now", DateTimeOffset.UtcNow)
            ],
            cancellationToken);

        transactionScope.Complete();
    }

    public async Task<EncryptionKey?> FindAsync(Guid keyId, CancellationToken cancellationToken = default)
    {
        return GetCached(item => item.Key.Id == keyId) ?? Cache(await QueryAsync("[Id]", keyId, cancellationToken));
    }

    public async Task<EncryptionKey> GetAsync(Guid streamId, CancellationToken cancellationToken = default)
    {
        Guard.AgainstEmpty(streamId);

        var encryptionKey = GetCached(item => item.StreamId == streamId) ?? Cache(await QueryAsync("[StreamId]", streamId, cancellationToken));

        if (encryptionKey == null)
        {
            await CreateAsync(streamId, cancellationToken);

            // the key may have been created, or destroyed, elsewhere in the meantime
            encryptionKey = Cache(await QueryAsync("[StreamId]", streamId, cancellationToken))
                            ?? throw new EncryptionKeyException($"Could not create an encryption key for event stream '{streamId}'.");
        }

        return encryptionKey.IsDestroyed
            ? throw new EncryptionKeyException($"The encryption key of event stream '{streamId}' has been destroyed, so no further data may be encrypted for the event stream.")
            : encryptionKey;
    }

    private string Schema => Guard.AgainstNull(Guard.AgainstNull(sqlServerEncryptionOptions).Value).Schema;

    private EncryptionKey? Cache(EncryptionKeyRow? row)
    {
        if (row == null)
        {
            return null;
        }

        var encryptionKey = new EncryptionKey(row.Id, row.Value);

        _cachedKey = new(row.StreamId, encryptionKey, Environment.TickCount64);

        return encryptionKey;
    }

    private async Task CreateAsync(Guid streamId, CancellationToken cancellationToken)
    {
        using var transactionScope = SuppressTransaction();

        await dbContext.Database.ExecuteSqlRawAsync($@"
INSERT INTO [{Schema}].[EncryptionKey]
    ([Id], [StreamId], [Value], [CreatedAt])
SELECT
    @Id, @StreamId, @Value, @Now
WHERE
    NOT EXISTS (SELECT NULL FROM [{Schema}].[EncryptionKey] WITH (UPDLOCK, HOLDLOCK) WHERE [StreamId] = @StreamId);
",
            [
                new SqlParameter("@Id", Guid.NewGuid()),
                new SqlParameter("@StreamId", streamId),
                new SqlParameter("@Value", RandomNumberGenerator.GetBytes(EncryptionKey.ValueLength)),
                new SqlParameter("@Now", DateTimeOffset.UtcNow)
            ],
            cancellationToken);

        transactionScope.Complete();
    }

    private EncryptionKey? GetCached(Func<CachedKey, bool> predicate)
    {
        var cachedKey = _cachedKey;

        return cachedKey != null && predicate(cachedKey) && Environment.TickCount64 - cachedKey.CachedAt < sqlServerEncryptionOptions.Value.KeyCacheDuration.TotalMilliseconds
            ? cachedKey.Key
            : null;
    }

    private async Task<EncryptionKeyRow?> QueryAsync(string column, Guid value, CancellationToken cancellationToken)
    {
        using var transactionScope = SuppressTransaction();

        var result = await dbContext.Database
            .SqlQueryRaw<EncryptionKeyRow>($"SELECT [Id], [StreamId], [Value] FROM [{Schema}].[EncryptionKey] WHERE {column} = @Value", new SqlParameter("@Value", value))
            .SingleOrDefaultAsync(cancellationToken);

        transactionScope.Complete();

        return result;
    }

    private static TransactionScope SuppressTransaction()
    {
        return new(TransactionScopeOption.Suppress, TransactionScopeAsyncFlowOption.Enabled);
    }

    private record CachedKey(Guid StreamId, EncryptionKey Key, long CachedAt);

    private class EncryptionKeyRow
    {
        public Guid Id { get; set; }
        public Guid StreamId { get; set; }
        public byte[]? Value { get; set; }
    }
}
