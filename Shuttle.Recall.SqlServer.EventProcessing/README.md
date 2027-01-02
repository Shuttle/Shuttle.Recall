# Shuttle.Recall.SqlServer.EventProcessing

A Sql Server implementation of the `Shuttle.Recall` event projection processing mechanism.

## Installation

```bash
dotnet add package Shuttle.Recall.SqlServer.EventProcessing
```

## Configuration

This package processes projections against events already stored via `Shuttle.Recall.SqlServer.Storage` — it reuses that package's connection, schema, and database-creation settings, so `UseSqlServerEventStorage` must be configured alongside `UseSqlServerEventProcessing`:

```c#
services
    .AddRecall()
    .UseSqlServerEventStorage(options =>
    {
        options.ConnectionString = "connection-string";
        options.Schema = "dbo";
    })
    .UseSqlServerEventProcessing(options =>
    {
        options.ProjectionPrefetchCount = 100;
    });
```

`SqlServerEventProcessingOptions` has the following properties:

| Property | Default | Description |
|----------|---------|-------------|
| `ProjectionPrefetchCount` | `100` | Number of projection events fetched per round-trip |
| `MaximumCacheSize` | `1000` | Maximum number of entries kept in the event-type cache. Values above `100000` are clamped to `100000` |
| `CacheDuration` | `00:01:00` | How long cached entries are retained. Values above `01:00:00` are clamped to `01:00:00` |
| `ImmediateConsistencyLockTimeout` | `00:00:05` | How long the immediate handling of events waits while the projection is being processed in the background (see [Immediate Consistency](#immediate-consistency)) |
| `ProjectionLockTimeout` | `00:00:30` | Timeout applied when acquiring a projection's processing lock |

`ConnectionString`, `Schema`, and `ConfigureDatabase` are **not** properties of `SqlServerEventProcessingOptions` — they come from `SqlServerStorageOptions` (see [Shuttle.Recall.SqlServer.Storage](https://www.nuget.org/packages/Shuttle.Recall.SqlServer.Storage)) and are shared between both packages.

`SqlServerEventProcessingOptions.SectionName` is `"Shuttle:Recall:SqlServer:EventProcessing"`, so the equivalent `appsettings.json` shape (for the properties that belong to this package) is:

```json
{
  "Shuttle": {
    "Recall": {
      "SqlServer": {
        "EventProcessing": {
          "ProjectionPrefetchCount": 100,
          "MaximumCacheSize": 1000,
          "CacheDuration": "00:01:00",
          "ImmediateConsistencyLockTimeout": "00:00:05",
          "ProjectionLockTimeout": "00:00:30"
        },
        "Storage": {
          "ConnectionString": "connection-string",
          "Schema": "dbo",
          "ConfigureDatabase": true
        }
      }
    }
  }
}
```

> Neither package binds these sections automatically — use `services.Configure<SqlServerEventProcessingOptions>(configuration.GetSection(SqlServerEventProcessingOptions.SectionName))` (and the equivalent for `SqlServerStorageOptions`) if you want to configure from `appsettings.json`.

## Database

In order to create the relevant database structures you can use the `Shuttle.Recall.SqlServer.EventProcessing.Database` console application and provide the `connection-string` and (optional) `schema` arguments:

```bash
Shuttle.Recall.SqlServer.EventProcessing.Database --connection-string "connection-string" --schema "dbo"
```

Alternatively, you can let the library create the structures by setting `SqlServerStorageOptions.ConfigureDatabase` to `true` (which is the default).

## Immediate Consistency

When a projection is configured for immediate consistency (see the `Shuttle.Recall` documentation's `EventProcessingOptions.ImmediateConsistency` options), this package tracks each event that a projection has already handled immediately in an `ImmediateProjectionEvent` table, via `IImmediateProjectionEventRepository`. This allows the eventual event processor to skip re-invoking that projection's handler for an event it has already handled immediately, while still advancing the projection's checkpoint over it.

A projection is locked while it handles the events of a save immediately, so that an event is not handled immediately and by the event processor at the same time:

- The event processor skips a projection that is locked, and continues with it on a later pass.
- The save waits for a projection that the event processor is busy with. Events that the event processor has already processed by then are skipped. When the projection is still busy after the `ImmediateConsistencyLockTimeout`, `EventProcessing.ImmediateConsistencyFailed` is raised and the events are left to the event processor.
- No lock is used when the save is part of a transaction, since the event processor only sees the events once the transaction has been committed.

Each projection that handles any of the saved events uses an additional connection while it is locked.

This package provides `SequentialProjectionEventService`, a Sql Server-backed implementation of `Shuttle.Recall`'s `IProjectionEventService`, which drives retrieval, acknowledgement, and deferral of projection events against the `PrimitiveEvent`/`Projection`/`ImmediateProjectionEvent` tables.

## Resetting projections

`IProjectionRepository.ResetAsync` resets the projections with the given names so that they process all the events again:

```c#
await projectionRepository.ResetAsync(["projection-name"], cancellationToken);
```

- Only the projections are reset: the data that they have already populated is not cleared. A handler that only inserts may fail, or create duplicates, when the events are processed again. Clear the data first, or use `IEventStoreRebuilder.RebuildAsync`, which clears the projection tables and resets the projections in one transaction.
- No projections are reset when there are no names, whereas `ClearDeferredAsync` clears the deferral of all projections.
- Names that do not exist are ignored; the number of projections that were reset is returned.

## Loading as a plugin

An application, such as the `Shuttle.Recall.WebApi`, can load this package at runtime, without referencing it, by using [Shuttle.Plugins](https://github.com/Shuttle/Shuttle.PlugIns). The event stores are then specified in a `Shuttle.Recall.SqlServer.EventProcessing.settings.json` file, where each child of `Options` is the name of an event store:

```json
{
  "Options": {
    "Access": {
      "ConnectionString": "connection-string",
      "Schema": "access"
    },
    "Orders": {
      "ConnectionStringName": "Orders"
    }
  }
}
```

The options of each event store are `ConnectionString`, `Schema`, and `CommandTimeout` of the `SqlServerStorageOptions`. The `ConnectionStringName` is the name of a connection string in the `ConnectionStrings` section of the application's configuration, which is used when there is no `ConnectionString`.

Any option may be overridden, or added, in the configuration of the application, e.g. to keep a connection string in the user secrets:

```text
Shuttle:Plugins:Shuttle.Recall.SqlServer.EventProcessing:Options:Access:ConnectionString
```

The queries, repositories, and `IEventStoreRebuilder` of each event store are registered as keyed services that use the name of the event store as the key:

```c#
var projectionQuery = serviceProvider.GetRequiredKeyedService<IProjectionQuery>("Access");
```

The plugin only provides access to event stores: it does not process events, and does not create any database structures.
