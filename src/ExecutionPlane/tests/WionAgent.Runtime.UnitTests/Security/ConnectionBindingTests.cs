using System.Security.Cryptography;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Infrastructure;
using Xunit;

namespace WionAgent.Runtime.UnitTests.Security;

public sealed class ConnectionBindingTests
{
    [Fact]
    public void OrganizationSecretCannotBeMovedToAnotherProviderOrOrganization()
    {
        using var vault = new ProviderCredentialVault(Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)), "test");
        var org = Guid.NewGuid();
        var aad = OrganizationProviderCredentials.Aad(org, "openai", 2, "test");
        var encrypted = vault.EncryptBound(aad, "synthetic");
        Assert.Equal("synthetic", vault.DecryptBound(aad, "test", encrypted));
        Assert.Null(vault.DecryptBound(OrganizationProviderCredentials.Aad(org, "anthropic", 2, "test"), "test", encrypted));
        Assert.Null(vault.DecryptBound(OrganizationProviderCredentials.Aad(Guid.NewGuid(), "openai", 2, "test"), "test", encrypted));
        Assert.Null(vault.DecryptBound(OrganizationProviderCredentials.Aad(org, "openai", 1, "test"), "test", encrypted));
    }

    [Fact]
    public void McpSecretCannotBeReplayedInSiblingProjectOrConnection()
    {
        using var vault = new ProviderCredentialVault(Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)), "test");
        var scope = new ProjectScope(Guid.NewGuid(), Guid.NewGuid());
        var id = Guid.NewGuid();
        var aad = McpRegistry.Aad(scope, id, 1, "test");
        var encrypted = vault.EncryptBound(aad, "synthetic");
        Assert.Equal("synthetic", vault.DecryptBound(aad, "test", encrypted));
        Assert.Null(vault.DecryptBound(McpRegistry.Aad(scope with { ProjectId = Guid.NewGuid() }, id, 1, "test"), "test", encrypted));
        Assert.Null(vault.DecryptBound(McpRegistry.Aad(scope, Guid.NewGuid(), 1, "test"), "test", encrypted));
    }
}
