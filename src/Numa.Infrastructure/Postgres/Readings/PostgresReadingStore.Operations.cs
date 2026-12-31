using Npgsql;

namespace Numa.Web.Services;

public sealed partial class PostgresReadingStore : IOperationsStore
{
    private const string OperationsAccount="""
        SELECT pg_catalog.to_regclass('numa_reader.ai_credit_calls') IS NOT NULL
        FROM numa_reader.accounts WHERE id=$1 AND password_version=$2 AND is_admin
            AND (locked_until IS NULL OR locked_until<=now())
        """;
    private const string OperationsInventory="""
        WITH unused AS (
            SELECT pg_column_size(p.content) AS bytes
            FROM numa_reader.book_file_payloads p
            WHERE NOT EXISTS (SELECT 1 FROM numa_reader.book_files f
                WHERE f.book_id=p.book_id AND f.content_hash=p.content_hash)
        )
        SELECT (SELECT count(*) FROM numa_reader.readings),
               (SELECT count(*) FROM numa_reader.book_editions),
               (SELECT count(*) FROM numa_reader.reading_chapter_work),
               (SELECT count(*) FROM numa_reader.reading_chapter_work WHERE due < now()-interval '5 minutes'),
               (SELECT count(*) FROM numa_reader.book_files f WHERE f.content IS NULL AND NOT EXISTS
                  (SELECT 1 FROM numa_reader.book_file_payloads p WHERE p.book_id=f.book_id AND p.content_hash=f.content_hash)),
               count(*),coalesce(sum(bytes),0)::bigint FROM unused
        """;
    private const string OperationsLedger="""
        SELECT coalesce(sum(charged_cents),0)::bigint,
               coalesce(sum(reserved_cents) FILTER(WHERE charged_cents IS NULL AND expires>now()),0)::bigint,
               count(*) FILTER(WHERE charged_cents IS NULL AND expires<=now())
        FROM numa_reader.ai_credit_calls
        """;
    private const string OperationsSizes="""
        SELECT c.relname,pg_catalog.pg_total_relation_size(c.oid)
        FROM pg_catalog.pg_class c JOIN pg_catalog.pg_namespace n ON n.oid=c.relnamespace
        WHERE n.nspname='numa_reader' AND c.relkind='r' AND c.relpersistence='p'
          AND c.relowner=(SELECT oid FROM pg_catalog.pg_roles WHERE rolname=current_user)
        """;

    public async Task<ServiceInventory> InventoryAsync(string administrator,int passwordVersion,CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(administrator) || passwordVersion<0) throw new UnauthorizedAccessException();
        await using var connection=await source.OpenConnectionAsync(token);
        await CheckIdentityAsync(connection,token);
        await using var tx=await connection.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead,token);
        NpgsqlCommand Query(string sql)=>new(sql,connection,tx){CommandTimeout=5};
        await using (var readOnly=Query("SET TRANSACTION READ ONLY")) await readOnly.ExecuteNonQueryAsync(token);
        await using var gate=Query(OperationsAccount);
        gate.Parameters.AddWithValue(administrator);
        gate.Parameters.AddWithValue(passwordVersion);
        if (await gate.ExecuteScalarAsync(token) is not bool billing) throw new UnauthorizedAccessException();
        async Task<long[]> Aggregate(string sql)
        {
            await using var command=Query(sql);
            await using var reader=await command.ExecuteReaderAsync(token);
            if (!await reader.ReadAsync(token)) throw new InvalidDataException("Missing service measurements.");
            return Enumerable.Range(0,reader.FieldCount).Select(reader.GetInt64).ToArray();
        }
        var counts=await Aggregate(OperationsInventory);
        var money=billing ? await Aggregate(OperationsLedger) : null;
        Dictionary<string,long> sizes=[];
        await using (var command=Query(OperationsSizes))
        await using (var reader=await command.ExecuteReaderAsync(token))
            while (await reader.ReadAsync(token)) sizes[reader.GetString(0)]=reader.GetInt64(1);
        await tx.CommitAsync(token);
        StorageArea Area(string name,string owner,string retention,params string[] tables)
        {
            long sum=0;
            foreach (var table in tables) if (sizes.Remove(table,out var bytes)) sum+=bytes;
            return new(name,owner,retention,sum);
        }
        StorageArea[] areas=[
            Area("Published books and assets","Publisher","Check every file reference on replacement",
                "book_editions","book_files","book_file_payloads","world_entries","profile_estimates","profile_author_settings"),
            Area("Progress and personal records","Reader","Follow the reading and explicit withdrawals",
                "readings","reading_journal","personal_notes","reading_private_state","reading_enjoyment"),
            Area("Chapter work","Reading","Replace on revision or remove with the reading",
                "reading_chapter_work","reading_chapter_plans","reading_review_work"),
            Area("AI ledger","Account","Reconcile reservations before settlement","ai_credit_calls"),
            new("Other service tables","Service","Review each retention policy separately",sizes.Values.Sum())];
        return new(counts[0],counts[1],counts[2],counts[3],counts[4],counts[5],counts[6],money?[0],money?[1],money?[2],areas);
    }
}
