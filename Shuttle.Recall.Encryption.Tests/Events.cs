using System.Text.Json.Serialization;

namespace Shuttle.Recall.Encryption.Tests;

public class CustomerRegistered
{
    public List<Address> Addresses { get; set; } = [];

    [Encrypted]
    public List<string>? Aliases { get; set; }

    [Encrypted]
    public int? BirthYear { get; set; }

    public Contact? Contact { get; set; }

    public string Country { get; set; } = string.Empty;

    [Encrypted]
    public string Name { get; set; } = string.Empty;

    [Encrypted]
    public string? Nickname { get; set; }
}

public class Address
{
    public string City { get; set; } = string.Empty;

    [Encrypted]
    public string Street { get; set; } = string.Empty;
}

[JsonDerivedType(typeof(EMailContact), "e-mail")]
public class Contact;

public class EMailContact : Contact
{
    [Encrypted]
    public string EMail { get; set; } = string.Empty;
}

public record CustomerRenamed([property: Encrypted] string Name, string Reason);

public class CustomerActivated
{
    public string Country { get; set; } = string.Empty;
}

public class UnsupportedConverter
{
    [Encrypted]
    [JsonConverter(typeof(JsonStringEnumConverter<DayOfWeek>))]
    public DayOfWeek Day { get; set; }
}