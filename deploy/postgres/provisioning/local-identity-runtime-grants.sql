-- Apply as the Identity database owner after the Identity EF migration.
\set ON_ERROR_STOP on

BEGIN;
REVOKE CREATE ON SCHEMA public FROM PUBLIC, wion_identity_runtime;
GRANT USAGE ON SCHEMA public TO wion_identity_runtime;
GRANT SELECT, INSERT, UPDATE, DELETE ON TABLE
    public."AspNetRoleClaims", public."AspNetRoles", public."AspNetUserClaims",
    public."AspNetUserLogins", public."AspNetUserRoles", public."AspNetUsers", public."AspNetUserTokens",
    public."OpenIddictApplications", public."OpenIddictAuthorizations", public."OpenIddictScopes",
    public."OpenIddictTokens" TO wion_identity_runtime;
GRANT USAGE ON SEQUENCE public."AspNetRoleClaims_Id_seq", public."AspNetUserClaims_Id_seq"
    TO wion_identity_runtime;
REVOKE ALL ON TABLE public."__EFMigrationsHistory" FROM PUBLIC, wion_identity_runtime;
COMMIT;
