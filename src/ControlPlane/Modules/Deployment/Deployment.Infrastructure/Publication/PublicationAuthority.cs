namespace WionAgent.ControlPlane.Deployment.Infrastructure;

public sealed record PublicationActor(
    string Subject,
    long? CredentialRevision);

internal static class PublicationAuthority
{
    internal static async Task<bool> LockAsync(
        PublicationSession session,
        PublicationActor actor,
        CancellationToken cancellationToken)
    {
        // Membership, custom roles and service account writes take the directory lock exclusively.
        await using var gate = session.Command("SELECT org FROM control.organizations WHERE org=@org FOR SHARE");
        return await gate.ExecuteScalarAsync(cancellationToken) is Guid &&
            await AllowsAsync(session, actor, cancellationToken);
    }

    internal static async Task<bool> AllowsAsync(
        PublicationSession session,
        PublicationActor actor,
        CancellationToken cancellationToken)
    {
        if (actor.CredentialRevision is { } revision)
        {
            await using var credential = session.Command("""
                SELECT EXISTS(
                    SELECT 1 FROM control.service_accounts s JOIN control.project_roles r
                    ON (s.org,s.project,s.role_id)=(r.org,r.project,r.id)
                    WHERE s.org=@org AND s.project=@project AND s.id=@id AND s.revision=@revision
                      AND s.enabled AND s.expires_at>clock_timestamp() AND 'publish'=ANY(r.permissions))
                """, ("id", Guid.ParseExact(actor.Subject[8..], "N")), ("revision", revision));
            return (bool)(await credential.ExecuteScalarAsync(cancellationToken))!;
        }

        await using var member = session.Command("""
            SELECT EXISTS(SELECT 1 FROM control.org_members WHERE org=@org AND subject=@actor AND role='admin')
                OR EXISTS(SELECT 1 FROM control.project_members WHERE org=@org AND project=@project
                    AND subject=@actor AND role IN ('admin','publisher'))
                OR EXISTS(SELECT 1 FROM control.role_bindings b JOIN control.project_roles r
                    ON (b.org,b.project,b.role_id)=(r.org,r.project,r.id)
                    WHERE b.org=@org AND b.project=@project AND b.subject=@actor AND 'publish'=ANY(r.permissions))
            """, ("actor", actor.Subject));
        return (bool)(await member.ExecuteScalarAsync(cancellationToken))!;
    }

    internal static Task<bool> StillAllowsAsync(
        PublicationSession session,
        PublicationActor actor,
        CancellationToken cancellationToken) => actor.CredentialRevision.HasValue
        ? AllowsAsync(session, actor, cancellationToken)
        : Task.FromResult(true);
}
