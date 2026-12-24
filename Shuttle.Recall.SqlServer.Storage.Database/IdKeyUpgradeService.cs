using System.Data;
using System.Diagnostics.CodeAnalysis;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Options;

namespace Shuttle.Recall.SqlServer.Storage.Database;

/// <summary>
///     Replaces the plain text keys saved by versions prior to 25.0.0 with hashes.  This cannot be reversed.  Nothing is changed
///     when the upgrade fails, or when the keys have already been hashed.
/// </summary>
[SuppressMessage("Security", "EF1002:Risk of vulnerability to SQL injection", Justification = "Schema and table names are from trusted configuration sources")]
public class IdKeyUpgradeService(IOptions<RecallOptions> recallOptions, ISqlServerStorageSchemaAccessor schemaAccessor, SqlServerStorageDbContext dbContext, IIdKeyHashingService idKeyHashingService, IIdKeySecretService idKeySecretService)
{
    public const string BackupTableName = "IdKeyPlainText";

    private const int MaximumConflictsListed = 10;

    /// <param name="backup">Copies the plain text keys to the `IdKeyPlainText` table, which may not exist yet, before they are replaced.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The number of keys that have been hashed; else `null` when there was nothing to upgrade.</returns>
    public async Task<int?> ExecuteAsync(bool backup = false, CancellationToken cancellationToken = default)
    {
        var schema = schemaAccessor.Schema;

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        await dbContext.Database.ExecuteSqlRawAsync($@"
DECLARE @lock_result INT;
EXEC @lock_result = sp_getapplock @Resource = '{typeof(SqlServerStorageHostedService).FullName}', @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 15000;

IF @lock_result < 0
    THROW 50000, 'Failed to acquire schema lock', 1;
", cancellationToken);

        if (await dbContext.Database.SqlQueryRaw<int>($"SELECT CASE WHEN COL_LENGTH(N'[{schema}].[IdKey]', N'UniqueKey') IS NULL THEN 0 ELSE 1 END [Value]").SingleAsync(cancellationToken) == 0)
        {
            await recallOptions.Value.Operation.InvokeAsync(new("[IdKeyUpgradeService/Completed] : there are no plain text keys to upgrade"), cancellationToken);

            return null;
        }

        await recallOptions.Value.Operation.InvokeAsync(new("[IdKeyUpgradeService/Starting]"), cancellationToken);

        // the exclusive lock is held until the transaction completes, so no keys can be added in the meantime
        var hashed = (await dbContext.Database.SqlQueryRaw<PlainKey>($"SELECT [UniqueKey], [Id] FROM [{schema}].[IdKey] WITH (TABLOCKX, HOLDLOCK)").ToListAsync(cancellationToken))
            .Select(item => (item.Id, Hash: idKeyHashingService.Hash(item.UniqueKey)))
            .ToList();

        var conflicts = hashed
            .GroupBy(item => Convert.ToHexString(item.Hash))
            .Where(group => group.Count() > 1)
            .Select(group => string.Join(" / ", group.Select(item => item.Id)))
            .ToList();

        if (conflicts.Count > 0)
        {
            throw new InvalidOperationException($"The keys have not been upgraded since {conflicts.Count} key(s), which differ only by case or trailing spaces, are used more than once.  The ids associated with each (the first {MaximumConflictsListed} at most) are: {string.Join(", ", conflicts.Take(MaximumConflictsListed))}");
        }

        if (backup)
        {
            if (await dbContext.Database.SqlQueryRaw<int>($"SELECT CASE WHEN OBJECT_ID(N'[{schema}].[{BackupTableName}]') IS NULL THEN 0 ELSE 1 END [Value]").SingleAsync(cancellationToken) == 1)
            {
                throw new InvalidOperationException($"The keys have not been upgraded since the backup table '[{schema}].[{BackupTableName}]' already exists.  Rename or remove it, or upgrade without a backup.");
            }

            var backedUp = await dbContext.Database.ExecuteSqlRawAsync($"SELECT [UniqueKey], [Id] INTO [{schema}].[{BackupTableName}] FROM [{schema}].[IdKey]", cancellationToken);

            if (backedUp != hashed.Count)
            {
                throw new InvalidOperationException($"The keys have not been upgraded since {hashed.Count} key(s) were expected in the backup but {backedUp} were copied.");
            }

            await recallOptions.Value.Operation.InvokeAsync(new($"[IdKeyUpgradeService/BackedUp] : table = '[{schema}].[{BackupTableName}]' / keys copied = {backedUp}"), cancellationToken);
        }

        await dbContext.Database.ExecuteSqlRawAsync($@"
DROP TABLE [{schema}].[IdKey];

{SqlServerStorageHostedService.GetIdKeyTablesSql(schema)}
", cancellationToken);

        await idKeySecretService.VerifyAsync(cancellationToken);

        using (var dataTable = new DataTable())
        {
            dataTable.Columns.Add("Hash", typeof(byte[]));
            dataTable.Columns.Add("Id", typeof(Guid));

            foreach (var item in hashed)
            {
                dataTable.Rows.Add(item.Hash, item.Id);
            }

            using var bulkCopy = new SqlBulkCopy((SqlConnection)dbContext.Database.GetDbConnection(), SqlBulkCopyOptions.CheckConstraints, (SqlTransaction)transaction.GetDbTransaction());

            bulkCopy.DestinationTableName = $"[{schema}].[IdKey]";
            bulkCopy.BulkCopyTimeout = dbContext.Database.GetCommandTimeout() ?? 30;
            bulkCopy.ColumnMappings.Add("Hash", "Hash");
            bulkCopy.ColumnMappings.Add("Id", "Id");

            await bulkCopy.WriteToServerAsync(dataTable, cancellationToken);
        }

        var count = await dbContext.Database.SqlQueryRaw<int>($"SELECT COUNT(1) [Value] FROM [{schema}].[IdKey]").SingleAsync(cancellationToken);

        if (count != hashed.Count)
        {
            throw new InvalidOperationException($"The keys have not been upgraded since {hashed.Count} key(s) were expected but {count} were saved.");
        }

        await transaction.CommitAsync(cancellationToken);

        await recallOptions.Value.Operation.InvokeAsync(new($"[IdKeyUpgradeService/Completed] : keys hashed = {count}"), cancellationToken);

        return count;
    }

    private class PlainKey
    {
        public Guid Id { get; set; }
        public string UniqueKey { get; set; } = string.Empty;
    }
}
