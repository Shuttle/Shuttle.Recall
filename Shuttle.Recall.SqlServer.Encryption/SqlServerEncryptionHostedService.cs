using System.Diagnostics.CodeAnalysis;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Shuttle.Contract;
using Shuttle.Reflection;

namespace Shuttle.Recall.SqlServer.Encryption;

[SuppressMessage("Security", "EF1002:Risk of vulnerability to SQL injection", Justification = "Schema and table names are from trusted configuration sources")]
public class SqlServerEncryptionHostedService(IOptions<RecallOptions> recallOptions, IOptions<SqlServerEncryptionOptions> sqlServerEncryptionOptions, IServiceScopeFactory serviceScopeFactory) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var operation = Guard.AgainstNull(Guard.AgainstNull(recallOptions).Value).Operation;
        var options = Guard.AgainstNull(Guard.AgainstNull(sqlServerEncryptionOptions).Value);

        if (!options.ConfigureDatabase)
        {
            await operation.InvokeAsync(new("[SqlServerEncryptionHostedService.ConfigureDatabase/Disabled]"), cancellationToken);
            return;
        }

        await using var scope = Guard.AgainstNull(serviceScopeFactory).CreateAsyncScope();

        var dbContext = scope.ServiceProvider.GetRequiredService<SqlServerEncryptionDbContext>();
        var retryCount = 0;

        while (true)
        {
            await operation.InvokeAsync(new($"[SqlServerEncryptionHostedService.ConfigureDatabase/Starting] : retry count = {retryCount}"), cancellationToken);

            try
            {
                await dbContext.Database.ExecuteSqlRawAsync($@"
DECLARE @lock_result INT;
EXEC @lock_result = sp_getapplock @Resource = '{typeof(SqlServerEncryptionHostedService).FullName}', @LockMode = 'Exclusive', @LockOwner = 'Session', @LockTimeout = 15000;

IF @lock_result < 0
    THROW 50000, 'Failed to acquire schema lock', 1;

BEGIN TRY
    IF NOT EXISTS (SELECT 1 FROM sys.schemas WHERE name = '{options.Schema}')
    BEGIN
        EXEC('CREATE SCHEMA [{options.Schema}]');
    END

    IF OBJECT_ID(N'[{options.Schema}].[EncryptionKey]', N'U') IS NULL
    BEGIN
        CREATE TABLE [{options.Schema}].[EncryptionKey]
        (
            [Id] [uniqueidentifier] NOT NULL,
            [StreamId] [uniqueidentifier] NOT NULL,
            [Value] [varbinary](32) NULL,
            [CreatedAt] [datetimeoffset](7) NOT NULL,
            [DestroyedAt] [datetimeoffset](7) NULL,
            CONSTRAINT [PK_EncryptionKey] PRIMARY KEY NONCLUSTERED ([Id] ASC),
            CONSTRAINT [UQ_EncryptionKey_StreamId] UNIQUE CLUSTERED ([StreamId] ASC)
        );
    END
END TRY
BEGIN CATCH
    EXEC sp_releaseapplock @Resource = '{typeof(SqlServerEncryptionHostedService).FullName}', @LockOwner = 'Session';
    THROW;
END CATCH

EXEC sp_releaseapplock @Resource = '{typeof(SqlServerEncryptionHostedService).FullName}', @LockOwner = 'Session';
", cancellationToken);

                await operation.InvokeAsync(new($"[SqlServerEncryptionHostedService.ConfigureDatabase/Completed] : retry count = {retryCount}"), cancellationToken);

                return;
            }
            catch (Exception ex)
            {
                await operation.InvokeAsync(new($"[SqlServerEncryptionHostedService.ConfigureDatabase/Failed] : exception = {ex.AllMessages()}"), cancellationToken);

                retryCount++;

                if (retryCount > 3)
                {
                    throw;
                }
            }
        }
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }
}
