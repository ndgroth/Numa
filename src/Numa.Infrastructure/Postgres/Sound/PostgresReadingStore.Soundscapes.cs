using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Npgsql;
using Numa.Core;
using Numa.Foley;

namespace Numa.Web.Services;

public sealed partial class PostgresReadingStore
{
    private sealed record AcousticPack(int Version,AcousticTrack[] Tracks);
    private sealed record AcousticTrack(string Name,string File,string Title,int Seconds,bool Loop,string Keywords,string Sha256);
    private const string AcousticModel="Numa soundscape v1";

    // Install a reviewed set atomically. File names never come from the reader.
    // Stable recording IDs let another installation reuse the same direction.
    public async Task<int> InstallSoundscapesAsync(string path,CancellationToken token)
    {
        var index=new FileInfo(Path.GetFullPath(path));
        if (!index.Exists || index.Length is <20 or >1048576 || index.LinkTarget!=null)
            throw new InvalidDataException("Invalid soundscape index.");
        var options=new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            RespectNullableAnnotations=true,RespectRequiredConstructorParameters=true,AllowDuplicateProperties=false,
            MaxDepth=6,NumberHandling=System.Text.Json.Serialization.JsonNumberHandling.Strict
        };
        var pack=JsonSerializer.Deserialize<AcousticPack>(await File.ReadAllBytesAsync(index.FullName,token),options);
        if (pack is not {Version:1,Tracks.Length:>0 and <=512} || pack.Tracks.Any(t=>t==null) ||
            pack.Tracks.DistinctBy(t=>t.Sha256).Count()!=pack.Tracks.Length ||
            pack.Tracks.DistinctBy(t=>t.Name).Count()!=pack.Tracks.Length)
            throw new InvalidDataException("Invalid or duplicate soundscape entry.");

        await using var connection=await OpenAsync(token);
        await EnsureAccountsAsync(connection,token);
        await using var tx=await connection.BeginTransactionAsync(token);
        await using var guard=new NpgsqlCommand(
            "SELECT pg_advisory_xact_lock(hashtextextended('numa_reader.soundscape.v1',0))",connection,tx);
        await guard.ExecuteNonQueryAsync(token);
        long total=0;
        var added=0;
        foreach(var track in pack.Tracks)
        {
            token.ThrowIfCancellationRequested();
            if (!FoleyLibraryIndex.IsLabel(track.Name) || track.File!=track.Name+".mp3" ||
                track.Sha256.Length!=64 || !track.Sha256.All(char.IsAsciiHexDigitLower) ||
                string.IsNullOrWhiteSpace(track.Title) || track.Title.Length>180 || track.Title.Any(char.IsControl) ||
                track.Seconds is <1 or >180 || track.Loop && track.Seconds<60 ||
                SoundscapeTag.Parse(new(track.Sha256,track.Title,track.Seconds,track.Loop,AcousticModel,true,
                    DateTime.UnixEpoch){Keywords=track.Keywords})==null)
                throw new InvalidDataException($"Invalid soundscape metadata for {track.Name}.");
            var file=new FileInfo(Path.Combine(index.DirectoryName!,track.File));
            if (!file.Exists || file.LinkTarget!=null || file.Length is <128 or >4194304 ||
                (total+=file.Length)>512L*1024*1024)
                throw new InvalidDataException("Missing, oversized or linked soundscape file.");
            var bytes=await File.ReadAllBytesAsync(file.FullName,token);
            var hash=SHA256.HashData(bytes);
            if (!hash.AsSpan().SequenceEqual(Convert.FromHexString(track.Sha256)) ||
                !StoryRecording.IsAudio(new MemoryStream(bytes,false),track.File))
                throw new InvalidDataException($"Invalid soundscape audio for {track.Name}.");
            var id=SHA256.HashData(Encoding.UTF8.GetBytes($"numa.soundscape.v1\n{track.Sha256}"));
            await using var insert=new NpgsqlCommand("""
                WITH seed AS (
                    INSERT INTO numa_reader.generated_sound_prompts(context_hash,prompt)
                    VALUES ($1,$2) ON CONFLICT DO NOTHING RETURNING revision
                )
                INSERT INTO numa_reader.generated_sounds
                    (recording_id,context_hash,prompt_revision,prompt,model,content_hash,content,duration_seconds,loop,approved,keywords)
                SELECT $1,$1,revision,$2,$3,$4,$5,$6,$7,true,$8 FROM seed
                """,connection,tx);
            insert.Parameters.AddWithValue(id);
            insert.Parameters.AddWithValue(track.Title);
            insert.Parameters.AddWithValue(AcousticModel);
            insert.Parameters.AddWithValue(hash);
            insert.Parameters.AddWithValue(bytes);
            insert.Parameters.AddWithValue((short)track.Seconds);
            insert.Parameters.AddWithValue(track.Loop);
            insert.Parameters.AddWithValue(track.Keywords);
            if (await insert.ExecuteNonQueryAsync(token)==1) { added++; continue; }

            // Preserve a manual edit or withdrawn approval, and fail loudly.
            await using var check=new NpgsqlCommand("""
                SELECT 1 FROM numa_reader.generated_sounds WHERE recording_id=$1 AND approved
                AND content_hash=$2 AND duration_seconds=$3 AND loop=$4 AND keywords=$5 AND prompt=$6 AND model=$7
                """,connection,tx);
            check.Parameters.AddWithValue(id);
            check.Parameters.AddWithValue(hash);
            check.Parameters.AddWithValue((short)track.Seconds);
            check.Parameters.AddWithValue(track.Loop);
            check.Parameters.AddWithValue(track.Keywords);
            check.Parameters.AddWithValue(track.Title);
            check.Parameters.AddWithValue(AcousticModel);
            if (await check.ExecuteScalarAsync(token)==null)
                throw new InvalidDataException("A recording has changed since review. Check "+track.Name+".");
        }
        await tx.CommitAsync(token);
        return added;
    }
}
