-- Synthetic connector database only. The caller provisions an isolated schema.
CREATE SCHEMA IF NOT EXISTS synthetic_connector;
CREATE TABLE IF NOT EXISTS synthetic_connector.reviews (
    org uuid NOT NULL,
    project uuid NOT NULL,
    action_key text NOT NULL,
    order_id text NOT NULL,
    receives integer NOT NULL DEFAULT 1,
    PRIMARY KEY(org,project,action_key)
);
GRANT USAGE ON SCHEMA synthetic_connector TO wion_runtime;
GRANT SELECT, INSERT, UPDATE(receives) ON synthetic_connector.reviews TO wion_runtime;
