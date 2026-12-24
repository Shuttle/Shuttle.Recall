using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Shuttle.Contract;
using Shuttle.Middleware;

namespace Shuttle.Recall.Encryption;

public static class RecallBuilderExtensions
{
    extension(RecallBuilder recallBuilder)
    {
        /// <summary>
        ///     Encrypts the event properties that are marked with the `EncryptedAttribute`, using a key per event stream.
        ///     Requires the `JsonSerializer`.  An `IEncryptionKeyStore` that has already been registered is used as is; else
        ///     `TEncryptionKeyStore` is registered as a scoped service.
        /// </summary>
        public RecallBuilder AddEventEncryption<TEncryptionKeyStore>(Action<EventEncryptionOptions>? configureOptions = null) where TEncryptionKeyStore : class, IEncryptionKeyStore
        {
            var services = Guard.AgainstNull(recallBuilder).Services;

            services.AddOptions<EventEncryptionOptions>().Configure(options => configureOptions?.Invoke(options));

            services.TryAddScoped<IEncryptionKeyStore, TEncryptionKeyStore>();

            if (services.Any(item => item.ServiceType == typeof(IEncryptEventMiddleware)))
            {
                return recallBuilder;
            }

            services.AddSingleton<IPostConfigureOptions<JsonSerializerOptions>, JsonSerializerOptionsConfiguration>();

            services.AddMiddleware()
                .AddMiddleware<IEncryptEventMiddleware, EncryptEventMiddleware>()
                .AddMiddleware<IDecryptEventMiddleware, DecryptEventMiddleware>()
                .ConfigureMiddleware<AssembleEventEnvelopeMiddleware>(definition => definition.InsertBefore<ISerializeEventMiddleware, IEncryptEventMiddleware>())
                .ConfigureMiddleware<GetEventEnvelopeMiddleware>(definition => definition.InsertBefore<IDeserializeEventMiddleware, IDecryptEventMiddleware>());

            return recallBuilder;
        }
    }
}