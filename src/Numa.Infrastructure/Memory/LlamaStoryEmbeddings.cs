using System.Text.Json;
using Numa.Intelligence;

namespace Numa.Web.Services;

public sealed record LocalEmbeddingModel(string Name,string Digest)
{
    internal string? Pooling { get; init; }
}

public static class LlamaStoryEmbeddings
{
    public static async Task<LocalEmbeddingModel> InstalledAsync(HttpClient http,string model,
        CancellationToken cancellationToken=default,string? distinctFrom=null)
    {
        var local=await LlamaServer.InstalledAsync(http,model,cancellationToken,distinctFrom);
        // Force a new namespace when moving between runtimes or pooling
        // modes, even for the same model name and vector width.
        return local with { Digest=$"llama.cpp-v1:{local.Digest}:{local.Pooling??"default"}:{local.Name}" };
    }

    public static Task<float[][]> EmbedAsync(HttpClient http,string model,string[] texts,
        CancellationToken cancellationToken=default)=>LlamaServer.EmbedAsync(http,model,texts,cancellationToken);

    public static double Similarity(float[] left,float[] right)
    {
        if (left.Length!=right.Length) throw new InvalidDataException("Story embedding dimensions changed.");
        double score=0;
        for (int i=0;i<left.Length;i++) score+=(double)left[i]*right[i];
        return score;
    }
}

public static partial class LlamaServer
{
    internal static async Task<float[][]> EmbedAsync(HttpClient client,string model,string[] texts,CancellationToken token)
    {
        if (texts.Length is <1 or >64 || texts.Any(t=>string.IsNullOrWhiteSpace(t) || t.Length>32768))
            throw new InvalidDataException("Embeddings require a bounded batch of non-empty text.");
        using var active=await AcquireAsync(client,model,"embedding",null,token);
        var alias=active.Entry.Alias;
        var payload=await RequestAsync(client,"v1/embeddings",
            new {model=alias,input=texts,encoding_format="float"},token);
        token.ThrowIfCancellationRequested();
        AiExecutionUsage.Record(Count(Field(payload,"usage"),"prompt_tokens"),null,null);
        var data=Field(payload,"data");
        if (Text(payload,"model")!=alias || data.ValueKind!=JsonValueKind.Array || data.GetArrayLength()!=texts.Length)
            throw new InvalidDataException("Unexpected llama.cpp embedding result.");
        int? width=null;
        var output=new float[texts.Length][];
        foreach (var row in data.EnumerateArray())
        {
            var values=Field(row,"embedding");
            if (Count(row,"index") is not int index || index>=texts.Length || output[index]!=null ||
                values.ValueKind!=JsonValueKind.Array || values.GetArrayLength() is <1 or >16384 ||
                width.HasValue && values.GetArrayLength()!=width)
                throw new InvalidDataException("Inconsistent vector dimensions or ordering.");
            width=values.GetArrayLength();
            var vector=output[index]=new float[width.Value];
            double norm=0;
            int k=0;
            foreach (var value in values.EnumerateArray())
            {
                if (value.ValueKind!=JsonValueKind.Number || !value.TryGetSingle(out var number) || !float.IsFinite(number))
                    throw new InvalidDataException("Non-finite embedding.");
                vector[k++]=number;
                norm+=(double)number*number;
            }
            if (norm<=0) throw new InvalidDataException("Empty embedding.");
            norm=Math.Sqrt(norm);
            for (int i=0;i<vector.Length;i++) vector[i]=(float)(vector[i]/norm);
        }
        return output;
    }
}
