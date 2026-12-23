using WionAgent.ControlPlane.Definitions.Domain;
using Xunit;

namespace WionAgent.ControlPlane.Definitions.UnitTests;

public sealed class DraftTests
{
    private static readonly Guid Id = Guid.Parse("10000000-0000-4000-8000-000000000010");

    private static readonly DraftContent Original = new("agent", "reviewer", """{"version":9,"name":"reviewer"}""");

    [Fact]
    public void Create_ValidContent_StartsAtRevisionOne()
    {
        var created = Draft.Create(Id, Original);
        Assert.True(created.IsSuccess);
        Assert.Equal(Id, created.Value.Id);
        Assert.Equal(1, created.Value.Revision);
        Assert.False(created.Value.Archived);
    }

    [Fact]
    public void Create_OversizedUtf8Content_RejectsWithoutCreatingDraft()
    {
        var invalid = Original with
        {
            Json = new string('é', 32_769)
        };
        Assert.Equal(DraftErrors.Invalid, Draft.Create(Id, invalid).Error);
    }

    [Fact]
    public void Replace_IdenticalPayload_IncrementsRevisionAsAnAcceptedWrite()
    {
        var draft = Draft.Rehydrate(Id, Original, 8, false);
        var result = draft.Replace(Original, 8);

        Assert.Equal(9, result.Value);
        Assert.Equal(9, draft.Revision);
        Assert.Equal(Original.Json, draft.Content.Json);
    }

    [Fact]
    public void Replace_StaleRevisionOrWrongKind_PreservesState()
    {
        var draft = Draft.Rehydrate(Id, Original, 8, false);
        var otherKind = Original with
        {
            Kind = "workflow"
        };
        Assert.Equal(DraftErrors.Conflict, draft.Replace(Original, 7).Error);
        Assert.Equal(DraftErrors.Conflict, draft.Replace(otherKind, 8).Error);
        Assert.Equal(DraftErrors.Invalid, draft.Replace(Original, long.MaxValue).Error);
        Assert.Equal(8, draft.Revision);
        Assert.Equal(Original, draft.Content);
    }

    [Fact]
    public void Archive_ValidRevision_BlocksFurtherChanges()
    {
        var draft = Draft.Rehydrate(Id, Original, 8, false);
        Assert.Equal(9, draft.Archive(8).Value);
        Assert.True(draft.Archived);
        Assert.Equal(DraftErrors.Conflict, draft.Archive(9).Error);
        Assert.Equal(DraftErrors.Conflict, draft.Replace(Original, 9).Error);
        Assert.Equal(9, draft.Revision);
        Assert.Equal(Original, draft.Content);
    }

    [Fact]
    public void Rehydrate_LegacyJson_PreservesExactTextAndVersion()
    {
        const string json = """{ "version":17, "futureProperty":{"a":1}, "name":"reviewer" }""";
        var draft = Draft.Rehydrate(Id, Original with
        {
            Json = json
        }, 42, true);

        Assert.Equal(json, draft.Content.Json);
        Assert.Equal(42, draft.Revision);
        Assert.True(draft.Archived);
    }
}
