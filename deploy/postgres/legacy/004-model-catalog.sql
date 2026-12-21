-- WionAgent v2.0: immutable platform catalog and hierarchical model access.
-- Upgrade from v1.9 as migration owner with BYPASSRLS, all hosts stopped.
BEGIN;

-- 1. Global identities, immutable specifications and immutable price snapshots.
CREATE TABLE execution.platform_model_catalog (
    model_version uuid PRIMARY KEY,
    price_version uuid NOT NULL,
    model_json text NOT NULL CHECK (octet_length(model_json) BETWEEN 1 AND 8192),
    price_json text NOT NULL CHECK (octet_length(price_json) BETWEEN 1 AND 8192),
    model_digest text NOT NULL CHECK (model_digest = encode(sha256(convert_to(model_json,'UTF8')),'hex')),
    price_digest text NOT NULL CHECK (price_digest = encode(sha256(convert_to(price_json,'UTF8')),'hex')),
    enabled boolean NOT NULL DEFAULT true,
    revision bigint NOT NULL DEFAULT 1 CHECK (revision > 0),
    created_at timestamptz NOT NULL DEFAULT clock_timestamp(),
    UNIQUE (model_version,price_version),
    CHECK ((model_json::jsonb->>'PriceVersionId')::uuid = price_version),
    CHECK ((price_json::jsonb->>'PriceVersionId')::uuid = price_version)
);

-- Seed the original provider contracts, including the original fixed IDs.
-- Preserve exact canonical JSON (decimal scale is significant for manifest digests).
INSERT INTO execution.platform_model_catalog(model_version,price_version,model_json,price_json,model_digest,price_digest)
SELECT model_version::uuid,price_version::uuid,model_json,price_json,
       encode(sha256(convert_to(model_json,'UTF8')),'hex'),
       encode(sha256(convert_to(price_json,'UTF8')),'hex')
FROM (VALUES
 ('50000000-0000-4000-8000-000000000001','60000000-0000-4000-8000-000000000001',
  '{"Provider":"mock","Model":"refund-advice-v1","MaxOutputTokens":128,"PriceVersionId":"60000000-0000-4000-8000-000000000001"}',
  '{"PriceVersionId":"60000000-0000-4000-8000-000000000001","MaxInputTokens":512,"MaxOutputTokens":128,"InputUsdPerToken":0.00001,"OutputUsdPerToken":0.00002,"MaximumUsd":0.00768}'),
 ('50000000-0000-4000-8000-000000000002','60000000-0000-4000-8000-000000000002',
  '{"Provider":"openai","Model":"gpt-5.4-mini-2026-03-17","MaxOutputTokens":512,"PriceVersionId":"60000000-0000-4000-8000-000000000002"}',
  '{"PriceVersionId":"60000000-0000-4000-8000-000000000002","MaxInputTokens":400000,"MaxOutputTokens":512,"InputUsdPerToken":0.00000075,"OutputUsdPerToken":0.00000450,"CachedInputUsdPerToken":0.000000075,"MaximumUsd":0.30230400}')
) AS seed(model_version,price_version,model_json,price_json);

-- Import previously registered rate cards, preserving IDs and hashes.
INSERT INTO execution.platform_model_catalog(model_version,price_version,model_json,price_json,model_digest,price_digest)
SELECT DISTINCT r.model_version,r.price_version,m.canonical_json,p.canonical_json,m.digest,p.digest
FROM execution.model_registry r
JOIN execution.published_versions m ON (m.org,m.project,m.version_id)=(r.org,r.project,r.model_version) AND m.kind='model'
JOIN execution.published_versions p ON (p.org,p.project,p.version_id)=(r.org,r.project,r.price_version) AND p.kind='price'
ON CONFLICT (model_version) DO NOTHING;

-- Fail the entire migration on conflicting immutable identities, including built-ins.
DO $$ BEGIN
    IF EXISTS (
        SELECT 1 FROM execution.published_versions m
        JOIN execution.platform_model_catalog c ON c.model_version=m.version_id AND m.kind='model'
        LEFT JOIN execution.published_versions p ON (p.org,p.project,p.version_id)=(m.org,m.project,c.price_version) AND p.kind='price'
        WHERE m.digest<>c.model_digest OR m.canonical_json<>c.model_json
           OR p.version_id IS NULL OR p.digest<>c.price_digest OR p.canonical_json<>c.price_json
    ) THEN RAISE EXCEPTION 'Conflicting immutable catalog snapshot'; END IF;
END $$;

-- 2. Organization and project entitlement. Reuse existing project grants/revisions.
CREATE TABLE execution.organization_model_access (
    org uuid NOT NULL REFERENCES control.organizations(org),
    model_version uuid NOT NULL REFERENCES execution.platform_model_catalog(model_version),
    enabled boolean NOT NULL DEFAULT true,
    revision bigint NOT NULL DEFAULT 1 CHECK (revision>0),
    PRIMARY KEY (org,model_version)
);
ALTER TABLE execution.model_registry RENAME TO project_model_access;
ALTER TABLE execution.project_model_access ADD CONSTRAINT project_catalog_version_fk
    FOREIGN KEY (model_version,price_version) REFERENCES execution.platform_model_catalog(model_version,price_version);

-- Grandfather only existing project profiles; existing provider flags remain an independent gate.
INSERT INTO execution.project_model_access(org,project,model_version,price_version)
SELECT m.org,m.project,c.model_version,c.price_version
FROM execution.published_versions m
JOIN execution.platform_model_catalog c ON c.model_version=m.version_id
JOIN execution.published_versions p ON (p.org,p.project,p.version_id)=(m.org,m.project,c.price_version)
WHERE m.kind='model' AND p.kind='price'
  AND c.model_version IN ('50000000-0000-4000-8000-000000000001','50000000-0000-4000-8000-000000000002')
ON CONFLICT DO NOTHING;

INSERT INTO execution.organization_model_access(org,model_version,enabled)
SELECT org,model_version,bool_or(enabled) FROM execution.project_model_access GROUP BY org,model_version;
ALTER TABLE execution.project_model_access ADD CONSTRAINT project_org_entitlement_fk
    FOREIGN KEY(org,model_version) REFERENCES execution.organization_model_access(org,model_version);

-- 3. Tenant isolation and least-privilege runtime reads. No runtime catalog writes.
ALTER TABLE execution.organization_model_access ENABLE ROW LEVEL SECURITY;
ALTER TABLE execution.organization_model_access FORCE ROW LEVEL SECURITY;
CREATE POLICY organization_model_scope ON execution.organization_model_access
    USING (org::text=current_setting('wion.org',true))
    WITH CHECK (org::text=current_setting('wion.org',true));
GRANT SELECT ON execution.platform_model_catalog,execution.organization_model_access TO wion_runtime,wion_control;
GRANT INSERT ON execution.platform_model_catalog,execution.organization_model_access TO wion_control;
GRANT UPDATE(enabled,revision) ON execution.platform_model_catalog,execution.organization_model_access TO wion_control;

-- 4. Platform-only audit: global catalog events do not belong to an arbitrary tenant.
CREATE TABLE control.platform_model_audit (
    id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    actor text NOT NULL CHECK(length(actor) BETWEEN 1 AND 256),
    action text NOT NULL CHECK(action IN ('registered','enabled','disabled')),
    model_version uuid NOT NULL REFERENCES execution.platform_model_catalog(model_version),
    revision bigint NOT NULL CHECK(revision>0),
    created_at timestamptz NOT NULL DEFAULT clock_timestamp()
);
GRANT SELECT,INSERT ON control.platform_model_audit TO wion_control;
COMMIT;
