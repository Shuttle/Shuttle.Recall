using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Shuttle.Contract;
using Shuttle.Recall.Encryption;

namespace Shuttle.Recall.SqlServer.Encryption;

public static class RecallBuilderExtensions
{
    extension(RecallBuilder recallBuilder)
    {
        /// <summary>
        ///     Encrypts the event properties that are marked with the `EncryptedAttribute`, with the key of each event stream stored
        ///     in a Sql Server database.  There is no need to call `AddEventEncryption` as well.
        /// </summary>
        public RecallBuilder UseSqlServerEventEncryption(Action<SqlServerEncryptionOptions>? configureOptions = null, Action<EventEncryptionOptions>? configureEventEncryptionOptions = null)
        {
            var services = Guard.AgainstNull(recallBuilder).Services;

            services.AddOptions<SqlServerEncryptionOptions>().Configure(options => configureOptions?.Invoke(options));

            services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<SqlServerEncryptionOptions>, SqlServerEncryptionOptionsValidator>());
            services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, SqlServerEncryptionHostedService>());

            services.AddDbContext<SqlServerEncryptionDbContext>((serviceProvider, options) =>
            {
                var sqlServerEncryptionOptions = serviceProvider.GetRequiredService<IOptions<SqlServerEncryptionOptions>>().Value;

                options.UseSqlServer(sqlServerEncryptionOptions.ConnectionString, sqlServerOptions =>
                {
                    sqlServerOptions.CommandTimeout((int)sqlServerEncryptionOptions.CommandTimeout.TotalSeconds);
                });
            });

            return recallBuilder.AddEventEncryption<SqlServerEncryptionKeyStore>(configureEventEncryptionOptions);
        }
    }
}
