SET search_path = pg_catalog;

DO $numa$
BEGIN
    IF current_database() NOT IN ('numa_reader_dev', 'numa_reader_test', 'numa_reader_prod') THEN
        RAISE EXCEPTION 'Choose the dedicated Numa database first';
    END IF;

    IF EXISTS (SELECT 1 FROM pg_available_extensions WHERE name = 'vector')
        AND NOT EXISTS (SELECT 1 FROM pg_extension WHERE extname = 'vector') THEN
        CREATE SCHEMA IF NOT EXISTS numa_vector;
        IF NOT EXISTS (
            SELECT 1 FROM pg_namespace n WHERE n.nspname = 'numa_vector'
                AND pg_get_userbyid(n.nspowner) = current_user
                AND NOT EXISTS (
                    SELECT 1 FROM aclexplode(COALESCE(n.nspacl, acldefault('n', n.nspowner))) acl
                    WHERE acl.grantee <> n.nspowner AND acl.privilege_type = 'CREATE'))
        THEN RAISE EXCEPTION 'Install pgvector in an administrator-owned Numa schema'; END IF;
        CREATE EXTENSION vector WITH SCHEMA numa_vector;
    END IF;

    IF EXISTS (SELECT 1 FROM pg_extension e JOIN pg_namespace n ON n.oid = e.extnamespace
               WHERE e.extname = 'vector' AND n.nspname = 'numa_vector') THEN
        GRANT USAGE ON SCHEMA numa_vector TO numa_reader_app;
    END IF;
END
$numa$;
