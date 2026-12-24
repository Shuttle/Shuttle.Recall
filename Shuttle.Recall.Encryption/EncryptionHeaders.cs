namespace Shuttle.Recall.Encryption;

/// <summary>
///     The `EventEnvelope` headers of an event that has encrypted properties.
/// </summary>
public static class EncryptionHeaders
{
    /// <summary>
    ///     The id of the event stream's `EncryptionKey`.
    /// </summary>
    public const string KeyId = "encryption-key-id";

    /// <summary>
    ///     The data key that the properties of the event are encrypted with, itself encrypted with the event stream's key.
    /// </summary>
    public const string DataKey = "encryption-data-key";
}