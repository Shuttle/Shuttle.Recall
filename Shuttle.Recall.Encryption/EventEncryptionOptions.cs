namespace Shuttle.Recall.Encryption;

public class EventEncryptionOptions
{
    public const string SectionName = "Shuttle:Recall:Encryption";

    /// <summary>
    ///     The value returned for an encrypted `string` property when the key has been destroyed.  Any other type returns its
    ///     default value.
    /// </summary>
    public string? RedactedText { get; set; } = "[redacted]";
}