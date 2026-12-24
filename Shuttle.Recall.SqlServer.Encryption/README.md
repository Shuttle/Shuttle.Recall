# Shuttle.Recall.SqlServer.Encryption

Sql Server implementation of the `IEncryptionKeyStore` used by [`Shuttle.Recall.Encryption`](https://github.com/Shuttle/Shuttle.Recall/blob/master/Shuttle.Recall.Encryption/README.md), which encrypts selected event properties using a key per event stream.

## Installation

```bash
dotnet add package Shuttle.Recall.SqlServer.Encryption
```

## Configuration

```c#
services
    .AddRecall()
    .UseSqlServerEventStorage(options =>
    {
        options.ConnectionString = "event-connection-string";
    })
    .UseSqlServerEventEncryption(options =>
    {
        options.ConnectionString = "key-connection-string";
    });
```

This includes `AddEventEncryption`, so there is no need to call it as well. The `EventEncryptionOptions` may be configured using the optional second argument.

| Property | Default | Description |
|----------|---------|-------------|
| `ConnectionString` | `""` | Connection string to the database that contains the keys |
| `Schema` | `"dbo"` | Schema containing the `EncryptionKey` table |
| `ConfigureDatabase` | `true` | Whether to automatically create the schema and table on startup |
| `CommandTimeout` | `00:00:30` | Command timeout used for the underlying EF Core operations |
| `KeyCacheDuration` | `00:00:05` | How long a service scope may reuse the last key it retrieved, which prevents a query for every event of a stream. This is also how long a destroyed key may remain in use. Use `00:00:00` to always query the database. |

`SqlServerEncryptionOptions.SectionName` is `"Shuttle:Recall:SqlServer:Encryption"`. The section is not bound automatically:

```c#
services.Configure<SqlServerEncryptionOptions>(configuration.GetSection(SqlServerEncryptionOptions.SectionName));
```

## Protecting the keys

- **Use a different database to that of the events.** Otherwise a backup of the events includes the keys, and restoring it also restores the ability to read data that has been erased.
- **Keep backups of the keys for a short period only.** A destroyed key can be recovered from any backup, including transaction log backups, that was made before it was destroyed.
- **The key values are not encrypted by this package.** Restrict access to the database, and consider Transparent Data Encryption or Always Encrypted.

## Behavior

- Each event stream has a single key, which is created when an event with encrypted values is first saved.
- `DestroyAsync` clears the value of the key but retains the row. It is permanent: the event stream cannot be given a new key, so saving another event with encrypted values throws an `EncryptionKeyException`. This also applies when the event stream did not have a key yet. Events without encrypted values, such as one that notifies projections of the erasure, can still be saved.
- Keys never take part in an ambient transaction. `DestroyAsync` takes effect immediately, even when a surrounding `TransactionScope` is rolled back.

## Database

When `ConfigureDatabase` is `false`, create the table manually:

```sql
CREATE TABLE [dbo].[EncryptionKey]
(
    [Id] [uniqueidentifier] NOT NULL,
    [StreamId] [uniqueidentifier] NOT NULL,
    [Value] [varbinary](32) NULL,
    [CreatedAt] [datetimeoffset](7) NOT NULL,
    [DestroyedAt] [datetimeoffset](7) NULL,
    CONSTRAINT [PK_EncryptionKey] PRIMARY KEY NONCLUSTERED ([Id] ASC),
    CONSTRAINT [UQ_EncryptionKey_StreamId] UNIQUE CLUSTERED ([StreamId] ASC)
);
```
