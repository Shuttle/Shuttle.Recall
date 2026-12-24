using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Microsoft.Extensions.Options;
using Shuttle.Contract;

namespace Shuttle.Recall.Encryption;

/// <summary>
///     Assigns the `EncryptedJsonConverter` to each property that is marked with the `EncryptedAttribute`.
/// </summary>
internal sealed class JsonSerializerOptionsConfiguration(IOptions<EventEncryptionOptions> eventEncryptionOptions) : IPostConfigureOptions<JsonSerializerOptions>
{
    public void PostConfigure(string? name, JsonSerializerOptions options)
    {
        Guard.AgainstNull(options).TypeInfoResolver = (options.TypeInfoResolver ?? new DefaultJsonTypeInfoResolver()).WithAddedModifier(Modify);
    }

    private void Modify(JsonTypeInfo typeInfo)
    {
        foreach (var property in typeInfo.Properties)
        {
            if (property.AttributeProvider is not MemberInfo member || !Attribute.IsDefined(member, typeof(EncryptedAttribute), true))
            {
                continue;
            }

            if (property.CustomConverter != null)
            {
                throw new NotSupportedException($"Property '{member.Name}' of type '{typeInfo.Type.FullName}' cannot be encrypted since it has a 'JsonConverterAttribute'.  Assign the converter to the type of the property, or to the 'JsonSerializerOptions', instead.");
            }

            property.CustomConverter = (JsonConverter)Activator.CreateInstance(typeof(EncryptedJsonConverter<>).MakeGenericType(property.PropertyType), eventEncryptionOptions.Value)!;
        }
    }
}