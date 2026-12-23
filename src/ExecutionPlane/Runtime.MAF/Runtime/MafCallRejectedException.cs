using WionAgent.BuildingBlocks.Domain;
namespace WionAgent.Runtime.MAF;

internal sealed class MafCallRejectedException(Error error) : Exception(error.Code)
{
    internal Error Error { get; } = error;
}
