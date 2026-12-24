using Shuttle.Contract;
using Shuttle.Middleware;
using Shuttle.Serialization;

namespace Shuttle.Recall.Encryption;

public interface IEncryptEventMiddleware : IMiddleware<AssembleEventEnvelopeState>;

/// <summary>
///     Save side: inserted before the `ISerializeEventMiddleware`.  The marked properties are encrypted, using a new data
///     key, while
///     the event is serialized.  The data key is then encrypted with the event stream's key and added to the headers.
/// </summary>
public class EncryptEventMiddleware(IEncryptionKeyStore encryptionKeyStore, ISerializer serializer) : IEncryptEventMiddleware
{
    public async Task InvokeAsync(IMiddlewareContext<AssembleEventEnvelopeState> context, MiddlewareDelegate next, CancellationToken cancellationToken = default)
    {
        // any other serializer would ignore the attribute and silently store the data unencrypted
        if (serializer is not JsonSerializer)
        {
            throw new InvalidOperationException($"Event encryption requires the '{typeof(JsonSerializer).FullName}' to be registered as the '{nameof(ISerializer)}'.");
        }

        var state = Guard.AgainstNull(context).State;

        byte[]? dataKey;

        using (var scope = EncryptionScope.Write())
        {
            await Guard.AgainstNull(next)(cancellationToken).ConfigureAwait(false);

            dataKey = scope.DataKey;
        }

        var headers = Guard.AgainstNull(state.EventEnvelope).Headers;

        // may be present when the headers of an existing event are used, e.g. when it is rewritten
        headers.RemoveAll(header => header.Key.Equals(EncryptionHeaders.KeyId, StringComparison.InvariantCultureIgnoreCase) || header.Key.Equals(EncryptionHeaders.DataKey, StringComparison.InvariantCultureIgnoreCase));

        if (dataKey == null)
        {
            return;
        }

        var encryptionKey = await Guard.AgainstNull(encryptionKeyStore).GetAsync(state.Id, cancellationToken).ConfigureAwait(false);

        if (encryptionKey.Value == null)
        {
            throw new EncryptionKeyException($"The encryption key with id '{encryptionKey.Id}' of event stream '{state.Id}' has been destroyed and cannot be used to encrypt an event.");
        }

        headers.Add(new() { Key = EncryptionHeaders.KeyId, Value = encryptionKey.Id.ToString() });
        headers.Add(new() { Key = EncryptionHeaders.DataKey, Value = Convert.ToBase64String(AesGcmCipher.Encrypt(encryptionKey.Value, dataKey, state.Id.ToByteArray())) });
    }
}