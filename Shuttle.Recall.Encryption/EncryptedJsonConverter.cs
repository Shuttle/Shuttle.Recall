using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Shuttle.Recall.Encryption;

/// <summary>
///     Writes the value of an encrypted property as `{ "$encrypted": "base-64" }`.  Values that were saved before the
///     property was
///     marked as encrypted are read as they are.
/// </summary>
internal sealed class EncryptedJsonConverter<T>(EventEncryptionOptions eventEncryptionOptions) : JsonConverter<T>
{
    private const string PropertyName = "$encrypted";

    // the reader is a copy, so the position of the original is not affected
    private static bool IsEncrypted(Utf8JsonReader reader)
    {
        return reader.TokenType == JsonTokenType.StartObject &&
               reader.Read() &&
               reader.TokenType == JsonTokenType.PropertyName &&
               reader.ValueTextEquals(PropertyName) &&
               reader.Read() &&
               reader.TokenType == JsonTokenType.String &&
               reader.Read() &&
               reader.TokenType == JsonTokenType.EndObject;
    }

    public override T? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var typeInfo = (JsonTypeInfo<T>)options.GetTypeInfo(typeof(T));
        var scope = EncryptionScope.Current;

        if (scope is not { IsReading: true } || !IsEncrypted(reader))
        {
            return JsonSerializer.Deserialize(ref reader, typeInfo);
        }

        reader.Read();
        reader.Read();

        var encrypted = reader.GetBytesFromBase64();

        reader.Read();

        if (scope.DataKey == null)
        {
            return typeof(T) == typeof(string) ? (T?)(object?)eventEncryptionOptions.RedactedText : default;
        }

        return JsonSerializer.Deserialize(AesGcmCipher.Decrypt(scope.DataKey, encrypted), typeInfo);
    }

    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options)
    {
        var typeInfo = (JsonTypeInfo<T>)options.GetTypeInfo(typeof(T));
        var scope = EncryptionScope.Current;

        if (value is null || scope is not { IsWriting: true })
        {
            JsonSerializer.Serialize(writer, value, typeInfo);
            return;
        }

        writer.WriteStartObject();
        writer.WriteBase64String(PropertyName, AesGcmCipher.Encrypt(scope.GetOrCreateDataKey(), JsonSerializer.SerializeToUtf8Bytes(value, typeInfo)));
        writer.WriteEndObject();
    }
}