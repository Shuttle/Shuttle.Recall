namespace Shuttle.Recall.Encryption;

/// <summary>
///     Marks an event property, such as personal data, that is encrypted when the event is saved.  For a positional record
///     the
///     attribute has to target the property: `[property: Encrypted]`.
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class EncryptedAttribute : Attribute;