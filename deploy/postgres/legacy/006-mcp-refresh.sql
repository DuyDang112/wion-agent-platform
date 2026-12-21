-- Apply after 005 with all v2.1 hosts drained and stopped.
BEGIN;
ALTER TABLE execution.mcp_connections
    ADD COLUMN oauth_refresh bytea CHECK(oauth_refresh IS NULL OR octet_length(oauth_refresh) BETWEEN 29 AND 4124),
    ADD COLUMN refresh_generation bigint NOT NULL DEFAULT 0 CHECK(refresh_generation >= 0),
    ADD COLUMN refresh_claimed boolean NOT NULL DEFAULT false,
    ADD CHECK(oauth_refresh IS NULL OR (enabled AND auth_mode='bearer' AND expires_at IS NOT NULL));

GRANT UPDATE(oauth_refresh,refresh_generation,refresh_claimed) ON execution.mcp_connections TO wion_control;
GRANT UPDATE(encrypted,expires_at,oauth_refresh,refresh_generation,refresh_claimed) ON execution.mcp_connections TO wion_runtime;
COMMIT;
