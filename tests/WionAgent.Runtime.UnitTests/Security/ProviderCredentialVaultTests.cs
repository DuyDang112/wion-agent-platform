using System.Security.Cryptography;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Infrastructure;
using Xunit;

namespace WionAgent.Runtime.UnitTests.Security;

public sealed class ProviderCredentialVaultTests
{
    [Fact]
    public void CiphertextIsRandomAndBoundToScopeRevisionAndKeyId()
    {
        string key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        using var vault = new ProviderCredentialVault(key, "key-1");
        var scope = new ProjectScope(Guid.NewGuid(), Guid.NewGuid());
        const string secret = "synthetic-provider-key";
        var first = vault.Encrypt(scope, 1, secret);
        var second = vault.Encrypt(scope, 1, secret);
        Assert.NotEqual(first, second);
        Assert.Equal(secret, vault.Decrypt(scope, 1, "key-1", first));
        Assert.Null(vault.Decrypt(scope with { ProjectId = Guid.NewGuid() }, 1, "key-1", first));
        Assert.Null(vault.Decrypt(scope with { OrganizationId = Guid.NewGuid() }, 1, "key-1", first));
        Assert.Null(vault.Decrypt(scope, 2, "key-1", first));
        Assert.Null(vault.Decrypt(scope, 1, "key-2", first));
        first[^1] ^= 1;
        Assert.Null(vault.Decrypt(scope, 1, "key-1", first));
    }

    [Fact]
    public void MissingKeyFailsClosedAndMalformedKeyRejectsStartup()
    {
        using var unavailable = new ProviderCredentialVault(null, "key-1");
        Assert.False(unavailable.Available);
        Assert.Throws<InvalidOperationException>(() => unavailable.Encrypt(new(Guid.NewGuid(), Guid.NewGuid()), 1, "secret"));
        Assert.Throws<InvalidOperationException>(() => new ProviderCredentialVault(Convert.ToBase64String(new byte[16]), "key-1"));
        Assert.Throws<InvalidOperationException>(() => new ProviderCredentialVault(null, "bad key"));
    }
}
