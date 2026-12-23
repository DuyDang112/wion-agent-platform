using System.Security.Cryptography;
using System.Text;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.ControlPlane.Governance.Infrastructure;

public static class ServiceAccountTokens
{
    public static (string Value, byte[] Hash) Issue(
        ProjectScope scope,
        Guid id)
    {
        var secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var token = $"wisa.{scope.OrganizationId:N}.{scope.ProjectId:N}.{id:N}.{secret}";
        return (token, Hash(token));
    }

    public static byte[] Hash(string token) => SHA256.HashData(Encoding.UTF8.GetBytes(token));
}
