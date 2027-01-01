# Shuttle.Recall.SqlServer.Storage

Sql Server implementation of the `Shuttle.Recall` event sourcing `IEventStore`.

## Installation

```bash
dotnet add package Shuttle.Recall.SqlServer.Storage
```

## Configuration

In order to use Sql Server for event storage you should use the `UseSqlServerEventStorage` extension:

```c#
services
    .AddRecall()
    .UseSqlServerEventStorage(options =>
    {
        options.ConnectionString = "connection-string";
    });
```

`SqlServerStorageOptions` has the following properties:

| Property | Default | Description |
|----------|---------|-------------|
| `ConnectionString` | `""` | Connection string to the database |
| `Schema` | `"dbo"` | Schema containing the event storage tables |
| `ConfigureDatabase` | `true` | Whether to automatically create/verify the required database structures on startup |
| `CommandTimeout` | `00:00:30` | Command timeout used for the underlying EF Core operations |
| `IdKeySecret` | `""` | The secret used to hash keys; required only when the `IIdKeyRepository` is used (see [Hashing](#hashing)) |
| `PrimitiveEventSequencerLimit` | `100` | Batch size used when sequencing newly-saved primitive events |

These can be set directly as above, or bound from configuration yourself, e.g.:

```c#
services.Configure<SqlServerStorageOptions>(configuration.GetSection(SqlServerStorageOptions.SectionName));
```

`SqlServerStorageOptions.SectionName` is `"Shuttle:Recall:SqlServer:Storage"`, so the equivalent `appsettings.json` shape is:

```json
{
  "Shuttle": {
    "Recall": {
      "SqlServer": {
        "Storage": {
          "ConnectionString": "connection-string",
          "Schema": "dbo",
          "ConfigureDatabase": true,
          "CommandTimeout": "00:00:30",
          "PrimitiveEventSequencerLimit": 100
        }
      }
    }
  }
}
```

> This package does not bind that section automatically — the `services.Configure<SqlServerStorageOptions>(...)` call above (or equivalent) is required for the JSON to take effect.

`Shuttle.Recall.SqlServer.EventProcessing` reuses this package's connection (`SqlServerStorageOptions.ConnectionString`/`Schema`/`ConfigureDatabase`), so when both packages are used together, `UseSqlServerEventStorage` must be configured as well as `UseSqlServerEventProcessing`.

## Database

By default, the `SqlServerStorageHostedService` will automatically create the required database structures (`EventType`, `IdKey`, `IdKeySecret`, `PrimitiveEvent`) if `ConfigureDatabase` is set to `true` (which is the default). It also detects an outdated schema from an older version of this package and will throw on startup, directing you to upgrade via the console application below.

If you prefer to manage the database structure manually, or need to upgrade an existing database, you can use the provided `Shuttle.Recall.SqlServer.Storage.Database` console application:

```bash
Shuttle.Recall.SqlServer.Storage.Database --connection-string "connection-string" --schema "dbo"
```

| Argument | Alias | Description |
|----------|-------|-------------|
| `--connection-string` | `-cs` | Required. The connection string to the database. |
| `--schema` | `-s` | The schema that contains the `PrimitiveEvent` table. Defaults to `dbo`. |
| `--upgrade` | `-u` | Upgrade an existing (older-version) database instead of configuring a new one. |
| `--upgrade-id-keys` | `-uik` | Replace the plain text keys of a version prior to 25.0.0 with hashes (see [Upgrading](#upgrading-from-a-version-prior-to-2500)). |
| `--backup` | `-b` | Only relevant with `--upgrade-id-keys`. Copy the plain text keys to an `IdKeyPlainText` table, which may not exist yet, before they are replaced. |
| `--from-sequence-number` | `-fsn` | Only relevant with `--upgrade`. Sequence number to start reading from. Defaults to `1`. |

## IIdKeyRepository

You are bound to run into situations where you have a business or other key that is required to be unique. Given that the `IEventStore` makes use of only surrogate keys, the `IIdKeyRepository` is used to create a unique list of keys associated with a given aggregate identifier.

Since the keys used in the key store have to be unique, you should ensure that they contain enough information to be unique and have the intended meaning.

A key could be something such as `[order-number]:ord-001/2016`, `[customer-onboarding]:id-number=0000005555089`, or `[system-name/profile]:672cda1c-c3ec-4f81-a577-e64f9f14e141`.

### Hashing

Keys may contain personal data, so only a hash (HMAC-SHA256) of each key is stored. This requires a secret of at least 32 characters, which is only necessary when the `IIdKeyRepository` is used:

```c#
services
    .AddRecall()
    .UseSqlServerEventStorage(options =>
    {
        options.ConnectionString = "connection-string";
        options.IdKeySecret = secret; // e.g. from a key vault
    });
```

- Every application that uses the database has to use the same secret, as keys would otherwise not be found and duplicates would be allowed. A fingerprint of the first secret is stored in the `IdKeySecret` table, and an application that is configured with a different secret fails on startup.
- Keep the secret safe, and outside of the database. The keys cannot be recovered from the hashes, so if the secret is lost or changed all the keys have to be added again.
- Case and trailing spaces are ignored, as they are by the default Sql Server collations. A database that uses another collation may have treated keys differently, e.g. by ignoring accents.
- A hash is still related to a person, so remove the keys of a stream when its personal data is erased.

### Upgrading from a version prior to 25.0.0

Earlier versions stored the keys as plain text. An application fails on startup when there are any such keys, until they have been hashed:

1. Back up the database, and stop every application that uses it.
2. Set the `SHUTTLE_RECALL_ID_KEY_SECRET` environment variable to the secret that the applications will use.
3. Run the console application:

```bash
Shuttle.Recall.SqlServer.Storage.Database --connection-string "connection-string" --schema "dbo" --upgrade-id-keys
```

The `IdKey` table no longer contains the actual keys once they have been hashed, and they cannot be recovered from the hashes. If the keys are still required, add the `--backup` argument to copy them to the `[dbo].[IdKeyPlainText]` table before they are replaced:

```bash
Shuttle.Recall.SqlServer.Storage.Database --connection-string "connection-string" --schema "dbo" --upgrade-id-keys --backup
```

The upgrade fails when the table already exists. No backup is made by default, since it keeps the plain text keys, which may contain personal data, in the database; remove the table when it is no longer required.

The upgrade **cannot be reversed**. Nothing is changed when the upgrade fails, e.g. when keys that differ only by case are associated with more than one entry; the ids of those entries are listed so that they can be corrected. The table is replaced, so permissions granted on the `IdKey` table itself have to be granted again. The backup, and any earlier backups, still contain the plain text keys.

An empty table is replaced on startup when `ConfigureDatabase` is `true`.

### Keeping the plain text keys

The `IdKey` table does not contain the actual keys, so it cannot be used to see which key belongs to an `id`. Where that is required, e.g. for development or debugging, wrap the `IdKeyRepository` to save the keys to a table of your own:

```sql
CREATE TABLE [dbo].[IdKeyPlainText]
(
    [UniqueKey] [nvarchar](450) NOT NULL,
    [Id] [uniqueidentifier] NOT NULL
);
```

When [upgrading](#upgrading-from-a-version-prior-to-2500), the `--backup` argument creates this table with the existing keys, in the schema of the `IdKey` table.

```c#
public class PlainTextIdKeyRepository(IdKeyRepository idKeyRepository, SqlServerStorageDbContext dbContext) : IIdKeyRepository
{
    public async Task AddAsync(Guid id, string key, CancellationToken cancellationToken = default)
    {
        await idKeyRepository.AddAsync(id, key, cancellationToken);
        await dbContext.Database.ExecuteSqlAsync($"INSERT INTO [dbo].[IdKeyPlainText] ([UniqueKey], [Id]) VALUES ({key}, {id})", cancellationToken);
    }

    public async Task RekeyAsync(string key, string rekey, CancellationToken cancellationToken = default)
    {
        await idKeyRepository.RekeyAsync(key, rekey, cancellationToken);
        await dbContext.Database.ExecuteSqlAsync($"UPDATE [dbo].[IdKeyPlainText] SET [UniqueKey] = {rekey} WHERE [UniqueKey] = {key}", cancellationToken);
    }

    public async Task RemoveAsync(string key, CancellationToken cancellationToken = default)
    {
        await idKeyRepository.RemoveAsync(key, cancellationToken);
        await dbContext.Database.ExecuteSqlAsync($"DELETE FROM [dbo].[IdKeyPlainText] WHERE [UniqueKey] = {key}", cancellationToken);
    }

    public async Task RemoveAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await idKeyRepository.RemoveAsync(id, cancellationToken);
        await dbContext.Database.ExecuteSqlAsync($"DELETE FROM [dbo].[IdKeyPlainText] WHERE [Id] = {id}", cancellationToken);
    }

    public ValueTask<bool> ContainsAsync(string key, CancellationToken cancellationToken = default) => idKeyRepository.ContainsAsync(key, cancellationToken);
    public ValueTask<bool> ContainsAsync(Guid id, CancellationToken cancellationToken = default) => idKeyRepository.ContainsAsync(id, cancellationToken);
    public ValueTask<Guid?> FindAsync(string key, CancellationToken cancellationToken = default) => idKeyRepository.FindAsync(key, cancellationToken);
}
```

Register it after `UseSqlServerEventStorage`, and only where the plain text keys are required:

```c#
if (environment.IsDevelopment())
{
    services
        .AddScoped<IdKeyRepository>()
        .AddScoped<IIdKeyRepository, PlainTextIdKeyRepository>();
}
```

- Keys that are released when events are removed (see [Removing events](#removing-events)) are deleted directly from the `IdKey` table, without using the `IIdKeyRepository`, so the plain text keys remain. Invoke `IIdKeyRepository.RemoveAsync(id)` as well when a stream is removed.
- The values may be logged instead, by replacing each `ExecuteSqlAsync` call with a call to an `ILogger`.
- The keys are passed directly to the `IIdKeyRepository`, so they are not available to an `IMiddleware` implementation.
- Both tables use the same `SqlServerStorageDbContext`, so they are updated together only when a transaction is used.
- The plain text keys may contain personal data, which the hashes are intended to protect. Avoid this in production; where the table does exist, it has to be included when personal data is erased.

### Transactions

The keys are not updated along with an event stream, so use a transaction when saving both. Checking for a key before adding it does not prevent another process from adding it first, in which case `AddAsync` throws an exception.

### Removing events

When events are removed, using `IEventStore.RemoveAsync` or `IPrimitiveEventRepository.RemoveAsync`, the keys of each aggregate that no longer has any events are released in the same transaction, and may be used again.

The keys of an aggregate that still has events are not changed, since the `IdKey` table does not record which event a key relates to. For example, when only the event that changed a name is removed, the key still contains the new name, and the previous name may be used by another aggregate. Use `RekeyAsync`, `RemoveAsync`, or `AddAsync` to correct the keys in such a case.

### ContainsAsync

```c#
ValueTask<bool> ContainsAsync(string key, CancellationToken cancellationToken = default);
ValueTask<bool> ContainsAsync(Guid id, CancellationToken cancellationToken = default);
```

Returns `true` if the given `key` or `id` is present in the key store.

### FindAsync

```c#
ValueTask<Guid?> FindAsync(string key, CancellationToken cancellationToken = default);
```

Returns the `Guid` associated with the given key; else `null`.

### RemoveAsync

```c#
Task RemoveAsync(string key, CancellationToken cancellationToken = default);
Task RemoveAsync(Guid id, CancellationToken cancellationToken = default);
```

When specifying the `key`, the association with the identifier will be removed. When specifying the `id`, all keys associated with the given `id` will be removed.

### AddAsync

```c#
Task AddAsync(Guid id, string key, CancellationToken cancellationToken = default);
```

Creates an association between the `id` and the `key`.

### RekeyAsync

```c#
Task RekeyAsync(string key, string rekey, CancellationToken cancellationToken = default);
```

Changes `key` to a new key specified by `rekey`.
