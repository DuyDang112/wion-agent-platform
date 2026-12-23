namespace WionAgent.Persistence.PostgreSql.Entities;

internal sealed class ParallelActivationRow
{
    public Guid Org
    {
        get; set;
    }
    public Guid Project
    {
        get; set;
    }
    public Guid RunId
    {
        get; set;
    }
    public string ForkId { get; set; } = null!;
    public string JoinId { get; set; } = null!;
    public string? PredecessorId
    {
        get; set;
    }
    public string InputRef { get; set; } = null!;
    public DateTimeOffset ActivatedAt
    {
        get; set;
    }
}
