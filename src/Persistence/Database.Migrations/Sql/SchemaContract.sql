-- Run with pg_catalog first in search_path. No application rows are read.
WITH namespaces AS (
    SELECT * FROM pg_namespace
    WHERE nspname <> 'information_schema' AND nspname !~ '^pg_'
), relations AS (
    SELECT c.*, n.nspname AS schema_name
    FROM pg_class c JOIN namespaces n ON n.oid = c.relnamespace
), routines AS (
    SELECT p.*, n.nspname AS schema_name
    FROM pg_proc p JOIN namespaces n ON n.oid = p.pronamespace
), columns AS (
    SELECT c.schema_name, c.relname, c.oid, a.*,
           row_number() OVER (PARTITION BY c.oid ORDER BY a.attnum) AS position
    FROM relations c JOIN pg_attribute a ON a.attrelid = c.oid
    WHERE a.attnum > 0 AND NOT a.attisdropped
), acl_objects AS (
    SELECT 'schema'::text AS kind, nspname AS name,
           coalesce(nspacl, acldefault('n', nspowner)) AS acl FROM namespaces
    UNION ALL
    SELECT 'relation', schema_name || '.' || relname,
           coalesce(relacl, acldefault(CASE WHEN relkind = 'S' THEN 's' ELSE 'r' END::"char", relowner))
    FROM relations WHERE relkind IN ('r', 'p', 'S', 'v', 'm', 'f')
    UNION ALL
    SELECT 'column', schema_name || '.' || relname || '.' || attname, attacl FROM columns
    UNION ALL
    SELECT 'routine', schema_name || '.' || proname || '(' || pg_get_function_identity_arguments(oid) || ')',
           coalesce(proacl, acldefault('f', proowner)) FROM routines
), entries AS (
    SELECT 'schemas' AS category, jsonb_build_array(nspname,
           CASE WHEN nspowner = current_user::regrole THEN '<owner>' ELSE nspowner::regrole::text END) AS payload
    FROM namespaces
    UNION ALL
    SELECT 'relations', jsonb_build_array(schema_name, relname, relkind,
           CASE WHEN relowner = current_user::regrole THEN '<owner>' ELSE relowner::regrole::text END,
           relpersistence, relrowsecurity, relforcerowsecurity, relreplident,
           reloptions, relispartition, pg_get_expr(relpartbound, oid),
           CASE WHEN relkind IN ('v','m') THEN pg_get_viewdef(oid) END)
    FROM relations
    UNION ALL
    SELECT 'columns', jsonb_build_array(a.schema_name, a.relname, a.position, a.attname,
           format_type(a.atttypid, a.atttypmod), a.attnotnull, a.attgenerated, a.attidentity,
           a.attcollation::regcollation::text, a.attoptions, pg_get_expr(d.adbin, d.adrelid))
    FROM columns a LEFT JOIN pg_attrdef d ON (d.adrelid,d.adnum) = (a.attrelid,a.attnum)
    UNION ALL
    SELECT 'constraints', jsonb_build_array(c.schema_name, c.relname, k.conname, k.contype,
           pg_get_constraintdef(k.oid), k.convalidated, k.condeferrable, k.condeferred, k.connoinherit)
    FROM pg_constraint k JOIN relations c ON c.oid = k.conrelid
    UNION ALL
    SELECT 'indexes', jsonb_build_array(c.schema_name, c.relname, pg_get_indexdef(c.oid),
           i.indisvalid, i.indisready, i.indislive, i.indisclustered, i.indisreplident)
    FROM pg_index i JOIN relations c ON c.oid = i.indexrelid
    UNION ALL
    SELECT 'sequences', jsonb_build_array(c.schema_name, c.relname, s.seqtypid::regtype::text, s.seqstart,
           s.seqincrement, s.seqmax, s.seqmin, s.seqcache, s.seqcycle,
           parent.schema_name, parent.relname, a.attname, d.deptype)
    FROM pg_sequence s JOIN relations c ON s.seqrelid = c.oid
    LEFT JOIN pg_depend d ON d.classid = 'pg_class'::regclass AND d.objid = c.oid
        AND d.refclassid = 'pg_class'::regclass AND d.refobjsubid > 0
    LEFT JOIN relations parent ON parent.oid = d.refobjid
    LEFT JOIN pg_attribute a ON (a.attrelid,a.attnum) = (d.refobjid,d.refobjsubid)
    UNION ALL
    SELECT 'routines', jsonb_build_array(schema_name, proname, pg_get_function_identity_arguments(oid),
           CASE WHEN proowner = current_user::regrole THEN '<owner>' ELSE proowner::regrole::text END,
           pg_get_functiondef(oid), proconfig)
    FROM routines
    UNION ALL
    SELECT 'triggers', jsonb_build_array(c.schema_name, c.relname, t.tgname,
           pg_get_triggerdef(t.oid), t.tgenabled)
    FROM pg_trigger t JOIN relations c ON c.oid = t.tgrelid WHERE NOT t.tgisinternal
    UNION ALL
    SELECT 'constraint triggers', jsonb_build_array(c.schema_name, c.relname, owner.schema_name,
           owner.relname, k.conname, t.tgfoid::regprocedure::text, t.tgtype, t.tgenabled,
           t.tgdeferrable, t.tginitdeferred)
    FROM pg_trigger t JOIN relations c ON c.oid = t.tgrelid
    JOIN pg_constraint k ON k.oid = t.tgconstraint JOIN relations owner ON owner.oid = k.conrelid
    WHERE t.tgisinternal
    UNION ALL
    SELECT 'policies', jsonb_build_array(c.schema_name, c.relname, p.polname, p.polcmd, p.polpermissive,
           ARRAY(SELECT CASE WHEN r = 0 THEN 'PUBLIC' ELSE r::regrole::text END
                 FROM unnest(p.polroles) r ORDER BY 1),
           pg_get_expr(p.polqual, p.polrelid), pg_get_expr(p.polwithcheck, p.polrelid))
    FROM pg_policy p JOIN relations c ON c.oid = p.polrelid
    UNION ALL
    SELECT 'acls', jsonb_build_array(a.kind, a.name,
           CASE WHEN e.grantor = current_user::regrole THEN '<owner>' ELSE e.grantor::regrole::text END,
           CASE WHEN e.grantee = 0 THEN 'PUBLIC' WHEN e.grantee = current_user::regrole THEN '<owner>'
                ELSE e.grantee::regrole::text END, e.privilege_type, e.is_grantable)
    FROM acl_objects a CROSS JOIN LATERAL aclexplode(a.acl) e
    UNION ALL
    SELECT 'roles', jsonb_build_array(r.rolname, r.rolsuper, r.rolinherit, r.rolcreaterole, r.rolcreatedb,
           r.rolcanlogin, r.rolreplication, r.rolbypassrls, has_database_privilege(r.oid, current_database(), 'CONNECT'),
           has_database_privilege(r.oid, current_database(), 'CREATE'),
           has_database_privilege(r.oid, current_database(), 'TEMP'))
    FROM pg_roles r WHERE r.rolname IN ('wion_control','wion_runtime')
    UNION ALL
    SELECT 'role memberships', jsonb_build_array(m.member::regrole::text, m.roleid::regrole::text,
           m.admin_option, m.inherit_option, m.set_option)
    FROM pg_auth_members m JOIN pg_roles r ON r.oid = m.member
    WHERE r.rolname IN ('wion_control','wion_runtime')
    UNION ALL
    SELECT 'role settings', jsonb_build_array(s.setdatabase = 0, s.setrole::regrole::text, s.setconfig)
    FROM pg_db_role_setting s
    WHERE s.setdatabase IN (0, (SELECT oid FROM pg_database WHERE datname = current_database()))
      AND s.setrole IN (0, (SELECT oid FROM pg_roles WHERE rolname = 'wion_control'),
                          (SELECT oid FROM pg_roles WHERE rolname = 'wion_runtime'))
    UNION ALL
    SELECT 'database', jsonb_build_array(pg_encoding_to_char(encoding), datcollate, datctype,
           datlocprovider, datlocale, daticurules)
    FROM pg_database WHERE datname = current_database()
    UNION ALL
    SELECT 'extensions', jsonb_build_array(e.extname, e.extversion, n.nspname,
           pg_has_role('wion_runtime', e.extowner, 'USAGE'), pg_has_role('wion_control', e.extowner, 'USAGE'))
    FROM pg_extension e JOIN pg_namespace n ON n.oid = e.extnamespace
    UNION ALL
    SELECT 'default privileges', jsonb_build_array(coalesce(n.nspname, '<global>'), d.defaclobjtype, d.defaclacl)
    FROM pg_default_acl d LEFT JOIN pg_namespace n ON n.oid = d.defaclnamespace
    UNION ALL
    SELECT 'event triggers', jsonb_build_array(evtname, evtevent, evtenabled, evtfoid::regprocedure::text, evttags)
    FROM pg_event_trigger
    UNION ALL
    SELECT 'inheritance', jsonb_build_array(c.schema_name, c.relname, parent.schema_name, parent.relname,
           i.inhseqno, i.inhdetachpending)
    FROM pg_inherits i JOIN relations c ON c.oid = i.inhrelid
    JOIN relations parent ON parent.oid = i.inhparent
    UNION ALL
    SELECT 'publications', jsonb_build_array(pubname) FROM pg_publication
    UNION ALL
    SELECT 'foreign servers', jsonb_build_array(srvname) FROM pg_foreign_server
    UNION ALL
    SELECT 'rules', jsonb_build_array(c.schema_name, c.relname, r.rulename, r.ev_enabled, pg_get_ruledef(r.oid))
    FROM pg_rewrite r JOIN relations c ON c.oid = r.ev_class
    UNION ALL
    SELECT 'user types', jsonb_build_array(n.nspname, t.typname)
    FROM pg_type t JOIN namespaces n ON n.oid = t.typnamespace
    WHERE t.typrelid = 0 AND NOT EXISTS (SELECT FROM pg_type base WHERE base.typarray = t.oid)
)
SELECT category, encode(sha256(convert_to(string_agg(payload::text, E'\n' ORDER BY payload::text COLLATE "C"), 'UTF8')), 'hex')
FROM entries GROUP BY category ORDER BY category COLLATE "C";
