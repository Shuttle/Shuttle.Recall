using System.Data;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Shuttle.Recall.SqlServer.Storage;

[SuppressMessage("Security", "EF1002:Risk of vulnerability to SQL injection", Justification = "Schema and table names are from trusted configuration sources")]
public class IdKeySecretService(ISqlServerStorageSchemaAccessor schemaAccessor, SqlServerStorageDbContext dbContext, IIdKeyHashingService idKeyHashingService) : IIdKeySecretService
{
    public async Task VerifyAsync(CancellationToken cancellationToken = default)
    {
        var fingerprint = idKeyHashingService.GetFingerprint();

        await dbContext.Database.ExecuteSqlRawAsync($@"
IF COL_LENGTH(N'[{schemaAccessor.Schema}].[IdKey]', N'UniqueKey') IS NOT NULL
    THROW 50001, '{SqlServerStorageHostedService.IdKeyOutdatedMessage}', 1;

INSERT INTO [{schemaAccessor.Schema}].[IdKeySecret]
    ([Id], [Fingerprint])
SELECT
    1, @Fingerprint
WHERE
    NOT EXISTS (SELECT NULL FROM [{schemaAccessor.Schema}].[IdKeySecret] WITH (UPDLOCK, HOLDLOCK));
",
            [
                new SqlParameter("@Fingerprint", SqlDbType.Binary, 32) { Value = fingerprint }
            ],
            cancellationToken);

        var registered = await dbContext.Database
            .SqlQueryRaw<byte[]>($"SELECT [Fingerprint] [Value] FROM [{schemaAccessor.Schema}].[IdKeySecret]")
            .SingleAsync(cancellationToken);

        if (!CryptographicOperations.FixedTimeEquals(fingerprint, registered))
        {
            throw new InvalidOperationException(string.Format(Resources.IdKeySecretMismatchException, schemaAccessor.Schema));
        }
    }
}
