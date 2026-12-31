# PostgreSQL for Numa readings

Numa keeps runs, bookmarks, offered menus and story history in PostgreSQL. The application keeps each reading and its current state in `numa_reader.readings`. Longer readings also use [append-only journal entries](incremental-saves.md) in `numa_reader.reading_journal`. Published books and immutable edition assets live in the dedicated database. The Windows launcher provisions a dedicated PostgreSQL cluster for local development. [Start script](../scripts/Start-Local.ps1)

## Separate local database

Use the Windows launcher or the optional [Compose file](../infra/postgres/compose.yaml). Choose one local cluster. The Windows launcher normally selects `127.0.0.1:55432` and persists the actual port. On this workstation it uses `15432` because Windows reserves the default. The Compose service maps `55432` and has its own PostgreSQL 18 named volume, `numa_reader_local_pg18_data`. Change its host port before starting it on a machine that reserves `55432`. The app database is `numa_reader_dev`. Supply two separate passwords from your secret manager as `NUMA_PG_ADMIN_PASSWORD` and `NUMA_PG_APP_PASSWORD`. The image initialises the role and schema on the first start with an empty volume. Reusing the volume retains its existing database and credentials.

From the Numa directory:

```powershell
docker compose -f infra/postgres/compose.yaml up -d
```

Set `Numa:Database:ConnectionString` in server secrets or `Numa__Database__ConnectionString` in the process environment. One local template is `Host=127.0.0.1;Port=55432;Database=numa_reader_dev;Username=numa_reader_app;Password=<app-password>`. Use managed secret injection for the full string. For a remote server, use certificate-verified TLS with the hostname and trust root supplied by its administrator. [Npgsql connection-string reference](https://www.npgsql.org/doc/connection-string-parameters.html)

## Provisioning a database on an existing host

A PostgreSQL administrator can provision one dedicated Numa database on a shared server. PostgreSQL login roles are cluster-wide, so first reserve the name `numa_reader_app` for this application. If a role or database of that name already exists, establish its owner and purpose with the administrator before proceeding. Use the bootstrap administrator as database owner. The application owns only its schema and objects within it.

The following is a **one-time administrative example** for development. Run the first block in the administrator’s designated maintenance database using `psql -X -v ON_ERROR_STOP=1`. The `\password` command prompts for the new app password. These commands create the Numa role and database and grant access to that database. They require no connection to any other application database.

```sql
CREATE ROLE numa_reader_app LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS;
\password numa_reader_app
CREATE DATABASE numa_reader_dev;
REVOKE ALL ON DATABASE numa_reader_dev FROM PUBLIC;
GRANT CONNECT ON DATABASE numa_reader_dev TO numa_reader_app;
```

Reconnect as the administrator to **numa_reader_dev**. The first statement below deliberately fails on a different database. Run this whole block in the same `ON_ERROR_STOP` session.

```sql
DO $$ BEGIN
  IF current_database() <> 'numa_reader_dev' THEN
    RAISE EXCEPTION 'Choose the Numa development database first';
  END IF;
END $$;
REVOKE CREATE ON SCHEMA public FROM PUBLIC;
CREATE SCHEMA numa_reader AUTHORIZATION numa_reader_app;
```

Use `numa_reader_test` or `numa_reader_prod` in place of the development database throughout the examples for those environments, including the guard. Use distinct instances and credentials across environments when needed. Grant no role memberships to the application login, including predefined monitoring or data-reader roles. On a shared server the administrator can restrict this **new login** to the Numa database and application host in the server’s authentication policy before broader permissive rules. This avoids changing grants on other databases. [PostgreSQL host authentication](https://www.postgresql.org/docs/current/auth-pg-hba-conf.html)

## Background predictions

The reader and review workers share [prediction storage](prediction-training.md) under `numa_reader`. The service creates its tables on first use. Three global tables hold numeric training batches, model versions and the active version with a training lease. The separate `reading_prediction_models` table links each private model to `readings.id` and deletes it with the reading. The reader estimate combines eligible contributions from the same owner's other readings. No pgvector extension is needed for prediction.

## Story memory vectors

The Windows launcher enables pgvector in the dedicated Numa database when its PostgreSQL installation provides the extension. The Compose image includes it and runs the same provisioning SQL on first initialization. For an existing Compose volume or a separately managed Numa database, install pgvector on the database server, then run [memory-vectors.sql](../infra/postgres/memory-vectors.sql) as the dedicated database administrator. The script installs into the administrator-owned `numa_vector` schema and grants the application login usage. An existing installation can also serve the app if its extension schema is readable by the app and denies it CREATE. [pgvector installation](https://github.com/pgvector/pgvector#installation)

When semantic recall is enabled, the reader and Book Studio use the dedicated database to cache candidate embeddings and rank eligible memories by cosine distance. The index stores an embedding, a content hash and the embedding model digest. Request text and journal prose stay out of the index. Entries expire after seven days and are pruned in batches on new writes. If pgvector is unavailable, the ranker scores the same candidates in process. [Story recall settings](evolving-concepts.md#literary-feedback-and-memory)

After building Numa, run `--memory-experience --postgres` with the [checks executable](memory-retrieval-benchmark.md#reproduce) to verify vector reuse, expiry and eligible-candidate filtering using independent test records in the dedicated Numa database.

## Runtime checks and concurrent saves

The adapter checks the explicit database and login in the connection string before it opens a connection. On each acquired connection it verifies the actual database, session user, current user, role powers and memberships. It requires an app-owned `numa_reader` schema with exclusive CREATE rights, and refuses a login that can create a database, administer roles, replicate, bypass row security, create schemas in the database, or create objects in another user schema there. Pre-existing table and index identities are checked before any initialisation. All application queries use schema-qualified names. [PostgreSQL schemas and ownership](https://www.postgresql.org/docs/current/ddl-schemas.html)

The first operation creates the readings table, shelf index and append-only journal table in a transaction under a database-scoped advisory lock. Later updates use the account ID, reading ID and expected revision in a single statement. Two tabs saving the same revision cannot both win. An unavailable or stale reading never exposes another reader’s data.

For an offline configuration check, construct the store with a loopback address that has no server and exercise the database/login combinations. A missing database, an arbitrary database name and an administrative user must fail in the constructor. A valid Numa database and app login can be constructed and disposed without network access. For database integration checks, use a newly initialised private data directory and a separate loopback port with a new bootstrap login. Verify creation, readback, account isolation, stale revisions and simultaneous first saves there.
