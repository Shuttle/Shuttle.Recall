using Microsoft.Extensions.Options;
using NUnit.Framework;

namespace Shuttle.Recall.SqlServer.Storage.Tests;

[TestFixture]
public class IdKeyHashingServiceFixture
{
    private const string Secret = "id-key-hasher-fixture-secret-value";

    private static IdKeyHashingService GetService(string secret)
    {
        return new(Options.Create(new SqlServerStorageOptions { IdKeySecret = secret }));
    }

    [Test]
    public void Should_retain_the_hash_of_a_known_key()
    {
        // existing databases can no longer be used if this changes
        Assert.That(Convert.ToHexString(GetService(Secret).Hash("[identity]:name=someone@example.com")), Is.EqualTo("E6530EDEE269D66A2390C27EFC587A8F13800CCDC45EC8B44A0C2D051F297CB3"));
    }

    [Test]
    public void Should_ignore_case_and_trailing_spaces_only()
    {
        var service = GetService(Secret);

        Assert.That(service.Hash("Key=Value  "), Is.EqualTo(service.Hash("key=value")));
        Assert.That(service.Hash(" key=value"), Is.Not.EqualTo(service.Hash("key=value")));
        Assert.That(service.Hash("key=other"), Is.Not.EqualTo(service.Hash("key=value")));
    }

    [Test]
    public void Should_depend_on_the_secret()
    {
        var other = GetService($"{Secret}-other");

        Assert.That(other.Hash("key"), Is.Not.EqualTo(GetService(Secret).Hash("key")));
        Assert.That(other.GetFingerprint(), Is.Not.EqualTo(GetService(Secret).GetFingerprint()));
    }

    [Test]
    public void Should_require_a_secret_of_sufficient_length()
    {
        var validator = new SqlServerStorageOptionsValidator();

        Assert.That(() => GetService(string.Empty).Hash("key"), Throws.InvalidOperationException);
        Assert.That(validator.Validate(null, new() { ConnectionString = "connection-string" }).Succeeded, Is.True, "The secret is only required when keys are used.");
        Assert.That(validator.Validate(null, new() { ConnectionString = "connection-string", IdKeySecret = "too-short" }).Failed, Is.True);
        Assert.That(validator.Validate(null, new() { ConnectionString = "connection-string", IdKeySecret = Secret }).Succeeded, Is.True);
    }
}
