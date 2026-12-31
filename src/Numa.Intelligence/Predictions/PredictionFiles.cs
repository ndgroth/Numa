using System.Text.Json;
using System.Text.Json.Serialization;

namespace Numa.Intelligence;

// Coefficients and numeric samples only. No ML.NET runtime or executable model
// serialization in a reader host. Only the offline tool writes model releases.
internal static class PredictionFiles
{
    private const int PackageBytes=PredictionSchema.MaxPackageBytes, LogBytes=16*1024*1024,
        BatchBytes=PredictionSchema.MaxBatchBytes;
    private const string Pointer="active.json", Log="observations.jsonl";
    private sealed record Release(int Version,Guid? Current,Guid? Previous);
    private sealed record Observation(int Version,PredictionBatch Batch);
    private static readonly JsonSerializerOptions Json=new(JsonSerializerDefaults.Web)
    {
        AllowDuplicateProperties=false, PropertyNameCaseInsensitive=false, MaxDepth=8,
        NumberHandling=JsonNumberHandling.Strict, RespectRequiredConstructorParameters=true,
        RespectNullableAnnotations=true, UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,
        Converters={new JsonStringEnumConverter<PredictionTask>(allowIntegerValues:false)}
    };

    private static T Parse<T>(ReadOnlySpan<byte> bytes) where T:class
    {
        try { return JsonSerializer.Deserialize<T>(bytes,Json) ?? throw new InvalidDataException("Empty prediction record."); }
        catch (JsonException ex) { throw new InvalidDataException("Malformed prediction data.",ex); }
    }

    private static T Load<T>(string file) where T:class
    {
        using var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);
        if (stream.Length is <=0 or >PackageBytes) throw new InvalidDataException("Prediction file exceeds its limit.");
        var bytes=new byte[(int)stream.Length];
        stream.ReadExactly(bytes);
        return Parse<T>(bytes);
    }

    // On Windows a scanner can hold a freshly written file briefly. Retry
    // opening or renaming only, never repeat a partially completed append.
    private static T WithSharingRetry<T>(Func<T> operation)
    {
        for (int attempt=0;;attempt++)
        {
            try { return operation(); }
            catch (IOException ex) when (OperatingSystem.IsWindows() && (ex.HResult&65535)==32 && attempt<4)
            {
                Thread.Sleep(20<<attempt);
            }
        }
    }

    private static void Write<T>(string file,T item,bool replace)
    {
        var bytes=JsonSerializer.SerializeToUtf8Bytes(item,Json);
        if (bytes.Length>PackageBytes) throw new InvalidDataException("Prediction file exceeds its limit.");
        var temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            using (var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                stream.Write(bytes);
                stream.Flush(true);
            }
            WithSharingRetry(()=>{ File.Move(temp,file,replace); return true; });
        }
        finally { File.Delete(temp); }
    }

    private static PredictionPackage Validate(PredictionPackage package)
    {
        if (package.Version!=PredictionSchema.Version || package.Id==Guid.Empty ||
            package.ParentId==Guid.Empty || package.ParentId==package.Id ||
            package.Models is not {Length:>0} models || models.Length>Enum.GetValues<PredictionTask>().Length ||
            models.Any(m=>m is not {Valid:true}) ||
            models.Select(m=>m.Task).Distinct().Count()!=models.Length)
            throw new InvalidDataException("Incompatible or unbenchmarked prediction package.");
        return package;
    }

    internal static PredictionPackage Read(string file)=>Validate(Load<PredictionPackage>(file));

    internal static PredictionPackage DecodePackage(byte[] bytes) =>
        bytes.Length is >0 and <=PackageBytes ? Validate(Parse<PredictionPackage>(bytes)) :
            throw new InvalidDataException("Invalid prediction package size.");

    internal static byte[] EncodePackage(PredictionPackage package)
    {
        var bytes=JsonSerializer.SerializeToUtf8Bytes(Validate(package),Json);
        return bytes.Length<=PackageBytes ? bytes : throw new InvalidDataException("Oversized prediction package.");
    }

    internal static PredictionBatch DecodeBatch(byte[] bytes) => ReadBatch(bytes);

    private static PredictionBatch ReadBatch(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length is <=0 or >BatchBytes) throw new InvalidDataException("Invalid observation size.");
        var row=Parse<Observation>(bytes);
        if (row.Version!=PredictionSchema.Version || !PredictionSchema.Valid(row.Batch))
            throw new InvalidDataException("Invalid observation batch.");
        return row.Batch;
    }

    internal static byte[] EncodeBatch(PredictionBatch batch)
    {
        if (!PredictionSchema.Valid(batch)) throw new InvalidDataException("Invalid prediction observation.");
        var data=JsonSerializer.SerializeToUtf8Bytes(new Observation(PredictionSchema.Version,batch),Json);
        return data.Length<=BatchBytes ? data : throw new InvalidDataException("Oversized observation.");
    }

    internal static void Save(string file,PredictionPackage candidate)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
        Write(file,Validate(candidate),false);
    }

    private static string ModelPath(string directory,Guid id)=>Path.Combine(directory,$"model-{id:N}.json");

    private static Release Current(string directory)
    {
        Release release;
        try { release=Load<Release>(Path.Combine(directory,Pointer)); }
        catch (FileNotFoundException) { return new(PredictionSchema.Version,null,null); }
        catch (DirectoryNotFoundException) { return new(PredictionSchema.Version,null,null); }
        if (release.Version!=PredictionSchema.Version || release.Current==Guid.Empty || release.Previous==Guid.Empty ||
            release.Current!=null && release.Current==release.Previous)
            throw new InvalidDataException("Invalid prediction release.");
        return release;
    }

    private static PredictionPackage? Resolve(string directory,Guid? id)
    {
        if (id==null) return null;
        var package=Read(ModelPath(directory,id.Value));
        return package.Id==id ? package : throw new InvalidDataException("Prediction release identity mismatch.");
    }

    internal static PredictionPackage? Active(string directory)=>Resolve(directory,Current(directory).Current);

    private static FileStream LockRelease(string directory)
    {
        Directory.CreateDirectory(directory);
        return new FileStream(Path.Combine(directory,"release.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
    }

    internal static void Deploy(string directory,PredictionPackage candidate)
    {
        Validate(candidate);
        using var gate=LockRelease(directory);
        var prior=Active(directory);
        if (prior?.Id!=candidate.ParentId)
            throw new InvalidDataException("The active models changed. Benchmark the candidate again.");
        var file=ModelPath(directory,candidate.Id);
        Save(file,candidate);
        try
        {
            _=Resolve(directory,candidate.Id);
            Write(Path.Combine(directory,Pointer),new Release(PredictionSchema.Version,candidate.Id,prior?.Id),true);
        }
        catch { File.Delete(file); throw; }
    }

    internal static Guid? Rollback(string directory)
    {
        using var gate=LockRelease(directory);
        var prior=Current(directory);
        if (prior.Current==null) throw new InvalidDataException("No prediction release to roll back.");
        var previous=Resolve(directory,prior.Previous);
        Write(Path.Combine(directory,Pointer),new Release(PredictionSchema.Version,previous?.Id,previous?.ParentId),true);
        return previous?.Id;
    }

    internal static void Append(string directory,PredictionBatch batch)
    {
        var data=EncodeBatch(batch);
        Directory.CreateDirectory(directory);
        using var stream=WithSharingRetry(()=>new FileStream(Path.Combine(directory,Log),
            FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.Read));
        if (stream.Length+data.Length+1>LogBytes)
            throw new IOException("Observation log is full. Start a new collection window.");
        if (stream.Length>0)
        {
            stream.Seek(-1,SeekOrigin.End);
            if (stream.ReadByte()!=10) throw new InvalidDataException("Incomplete observation log.");
        }
        stream.Write(data);
        stream.WriteByte(10);
    }

    internal static long SampleBytes(string directory)
    {
        var file=new FileInfo(Path.Combine(directory,Log));
        return file.Exists ? file.Length : 0;
    }

    internal static PredictionBatch[] Samples(string directory)
    {
        // Exclude concurrent appends only during the copy, not while parsing
        // the sample window or fitting a candidate.
        byte[] data;
        using (var input=WithSharingRetry(()=>new FileStream(Path.Combine(directory,Log),
            FileMode.Open,FileAccess.Read,FileShare.Read)))
        {
            long length=input.Length;
            if (length is <=0 or >LogBytes) throw new InvalidDataException("Invalid observation log size.");
            data=new byte[(int)length];
            input.ReadExactly(data);
        }
        var remaining=data.AsSpan();
        var result=new List<PredictionBatch>();
        while (!remaining.IsEmpty)
        {
            var end=remaining.IndexOf((byte)10);
            if (end is <=0 or >BatchBytes || result.Count>=150000) throw new InvalidDataException("Invalid observation log.");
            result.Add(ReadBatch(remaining[..end]));
            remaining=remaining[(end+1)..];
        }
        return result.ToArray();
    }
}
