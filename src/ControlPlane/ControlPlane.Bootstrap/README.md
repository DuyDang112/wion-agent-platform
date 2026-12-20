# ControlPlane.Bootstrap

One-shot trusted infra initialization: tenant, budget accounts, worker identities and immutable provider profiles. No business command parsing. Only this host receives migration/admin credential, never expose it as an HTTP endpoint or long-running worker. Repeated bootstrap does not reenable revoked identities or overwrite immutable versions.
