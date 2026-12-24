using System.Security.Cryptography;

namespace Shuttle.Recall.Encryption;

/// <summary>
///     Makes the data key of the event that is being serialized, or deserialized, available to the
///     `EncryptedJsonConverter`.
///     Without a scope, i.e. outside of the event store, marked properties are serialized as usual.
/// </summary>
internal sealed class EncryptionScope : IDisposable
{
    private static readonly AsyncLocal<EncryptionScope?> Ambient = new();

    private readonly EncryptionScope? _parent;

    private EncryptionScope(bool writing, byte[]? dataKey)
    {
        IsWriting = writing;
        DataKey = dataKey;
        _parent = Ambient.Value;
        Ambient.Value = this;
    }

    public static EncryptionScope? Current => Ambient.Value;

    /// <summary>
    ///     When writing, `null` until a property has been encrypted; when reading, `null` when the key has been destroyed.
    /// </summary>
    public byte[]? DataKey { get; private set; }

    public bool IsReading => !IsWriting;
    public bool IsWriting { get; }

    public void Dispose()
    {
        Ambient.Value = _parent;
    }

    public byte[] GetOrCreateDataKey()
    {
        return DataKey ??= RandomNumberGenerator.GetBytes(EncryptionKey.ValueLength);
    }

    public static EncryptionScope Read(byte[]? dataKey)
    {
        return new(false, dataKey);
    }

    public static EncryptionScope Write()
    {
        return new(true, null);
    }
}