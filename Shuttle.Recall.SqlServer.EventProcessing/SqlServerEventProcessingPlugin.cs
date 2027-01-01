using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Shuttle.Contract;
using Shuttle.Plugins;
using Shuttle.Recall.SqlServer.EventProcessing;
using Shuttle.Recall.SqlServer.Storage;

[assembly: Plugin(typeof(SqlServerEventProcessingPlugin))]

namespace Shuttle.Recall.SqlServer.EventProcessing;

/// <summary>
///     Registers the queries and repositories of each event store, where each child of the options is the name of an event
///     store, as keyed services that use the name as the key.  Events are not processed, and no database structures are
///     created.
/// </summary>
public class SqlServerEventProcessingPlugin : IPlugin
{
    public void Configure(IPluginContext context)
    {
        Guard.AgainstNull(context);

        foreach (var section in context.Options.GetChildren())
        {
            var connectionString = GetConnectionString(context, section);

            context.Services.AddOptions<SqlServerStorageOptions>(section.Key).Configure(options =>
            {
                section.Bind(options);

                options.ConnectionString = connectionString;
            });

            AddEventStore(context.Services, section.Key);
        }

        context.Services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<SqlServerStorageOptions>, SqlServerStorageOptionsValidator>());
    }

    private static void AddEventStore(IServiceCollection services, string name)
    {
        services
            .AddKeyedScoped(name, (serviceProvider, _) =>
            {
                var options = GetOptions(serviceProvider, name);

                return new SqlServerStorageDbContext(new DbContextOptionsBuilder<SqlServerStorageDbContext>()
                    .UseSqlServer(options.ConnectionString, builder => builder.CommandTimeout((int)options.CommandTimeout.TotalSeconds))
                    .Options);
            })
            .AddKeyedScoped(name, (serviceProvider, _) => new SqlServerEventProcessingDbContext(new DbContextOptionsBuilder<SqlServerEventProcessingDbContext>()
                .UseSqlServer(GetStorageDbContext(serviceProvider, name).Database.GetDbConnection(), builder => builder.CommandTimeout((int)GetOptions(serviceProvider, name).CommandTimeout.TotalSeconds))
                .Options))
            .AddKeyedScoped<ISqlServerStorageSchemaAccessor>(name, (serviceProvider, _) => new SqlServerStorageSchemaAccessor(Options.Create(GetOptions(serviceProvider, name))))
            .AddKeyedScoped<IEventTypeRepository>(name, (serviceProvider, _) => new EventTypeRepository(GetSchemaAccessor(serviceProvider, name), GetStorageDbContext(serviceProvider, name)))
            .AddKeyedScoped<IEventTypeQuery>(name, (serviceProvider, _) => new EventTypeQuery(GetSchemaAccessor(serviceProvider, name), GetStorageDbContext(serviceProvider, name)))
            .AddKeyedScoped<IPrimitiveEventQuery>(name, (serviceProvider, _) => new PrimitiveEventQuery(GetSchemaAccessor(serviceProvider, name), GetStorageDbContext(serviceProvider, name), serviceProvider.GetRequiredKeyedService<IEventTypeRepository>(name)))
            .AddKeyedScoped<IPrimitiveEventRepository>(name, (serviceProvider, _) => new PrimitiveEventRepository(GetSchemaAccessor(serviceProvider, name), GetStorageDbContext(serviceProvider, name), serviceProvider.GetRequiredKeyedService<IEventTypeRepository>(name)))
            .AddKeyedScoped<IProjectionQuery>(name, (serviceProvider, _) => new ProjectionQuery(serviceProvider.GetRequiredService<IOptions<RecallOptions>>(), GetSchemaAccessor(serviceProvider, name), serviceProvider.GetRequiredService<IOptions<SqlServerEventProcessingOptions>>(), serviceProvider.GetRequiredKeyedService<SqlServerEventProcessingDbContext>(name)))
            .AddKeyedScoped<IProjectionRepository>(name, (serviceProvider, _) => new ProjectionRepository(GetSchemaAccessor(serviceProvider, name), serviceProvider.GetRequiredKeyedService<SqlServerEventProcessingDbContext>(name)))
            .AddKeyedScoped<IEventStoreRebuilder>(name, (serviceProvider, _) => new EventStoreRebuilder(serviceProvider.GetRequiredKeyedService<IProjectionRepository>(name), serviceProvider.GetRequiredKeyedService<SqlServerEventProcessingDbContext>(name)));
    }

    private static string GetConnectionString(IPluginContext context, IConfigurationSection section)
    {
        var connectionString = section[nameof(SqlServerStorageOptions.ConnectionString)];
        var connectionStringName = section["ConnectionStringName"];

        if (!string.IsNullOrWhiteSpace(connectionString) || string.IsNullOrWhiteSpace(connectionStringName))
        {
            return connectionString ?? string.Empty;
        }

        connectionString = context.Configuration.GetConnectionString(connectionStringName);

        return string.IsNullOrWhiteSpace(connectionString)
            ? throw new InvalidOperationException(string.Format(Resources.ConnectionStringNameException, connectionStringName, section.Key))
            : connectionString;
    }

    private static SqlServerStorageOptions GetOptions(IServiceProvider serviceProvider, string name)
    {
        return serviceProvider.GetRequiredService<IOptionsMonitor<SqlServerStorageOptions>>().Get(name);
    }

    private static ISqlServerStorageSchemaAccessor GetSchemaAccessor(IServiceProvider serviceProvider, string name)
    {
        return serviceProvider.GetRequiredKeyedService<ISqlServerStorageSchemaAccessor>(name);
    }

    private static SqlServerStorageDbContext GetStorageDbContext(IServiceProvider serviceProvider, string name)
    {
        return serviceProvider.GetRequiredKeyedService<SqlServerStorageDbContext>(name);
    }
}
