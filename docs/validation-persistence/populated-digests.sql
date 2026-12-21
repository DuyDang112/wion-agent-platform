BEGIN ISOLATION LEVEL REPEATABLE READ READ ONLY;
SET LOCAL timezone = 'UTC';
SET LOCAL bytea_output = 'hex';
SELECT format(
    'SELECT %L, count(*), encode(sha256(convert_to(coalesce(string_agg(row_hash, '''' ORDER BY row_hash COLLATE "C"), ''''), ''UTF8'')), ''hex'') FROM (SELECT encode(sha256(convert_to(row_to_json(t)::text, ''UTF8'')), ''hex'') AS row_hash FROM %I.%I AS t) rows;',
    n.nspname || '.' || c.relname, n.nspname, c.relname)
FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace
WHERE n.nspname IN ('control','execution') AND c.relkind='r'
ORDER BY n.nspname,c.relname
\gexec
COMMIT;
