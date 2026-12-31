using Numa.Web.Services;
using System.Text.Json;


namespace Numa.BookStudio;

// Manuscript-local comparisons can use an optional topic reference on the
// editor's server. The index knows the topic, never a case's expected answer.
internal static partial class LiterarySpecialists
{
    internal sealed record ThemeExample(string Area,string Passage);
    internal sealed record ThemeReference(int Version,string Model,IReadOnlyList<ThemeExample> Examples);
    internal static string PairText(ThemePair pair)=>pair.Earlier.Quote+"\n"+pair.Later.Quote;

    internal static async Task<float[][]> EncodeAsync(HttpClient client,string installed,string[] passages,CancellationToken token)
    {
        if (passages.Length>2500 || passages.Any(p=>!StudioSource.Short(p,500)))
            throw new InvalidDataException("Choose bounded excerpts for theme search.");
        var result=new List<float[]>(passages.Length);
        foreach (var batch in passages.Chunk(32))
        {
            var vectors=await LlamaStoryEmbeddings.EmbedAsync(client,installed,batch,token);
            if (vectors.Any(v=>v.Length>4096 || v.Length!=(result.Count==0 ? vectors[0].Length : result[0].Length)))
                throw new InvalidDataException("Incompatible local vectors.");
            result.AddRange(vectors);
        }
        return result.ToArray();
    }

    internal sealed class ThemeRanker
    {
        private readonly float[] mean;
        private readonly (string Area,float[] Center,float[][] Examples)[] topics;

        private static float[] Average(IEnumerable<float[]> items)
        {
            var rows=items.ToArray();
            var result=new float[rows[0].Length];
            foreach (var row in rows)
                for(int i=0;i<row.Length;i++) result[i]+=row[i]/rows.Length;
            return result;
        }

        private float[] Centered(float[] item)
        {
            if (item.Length!=mean.Length) throw new InvalidDataException("The embedding model changed.");
            var result=new float[mean.Length];
            float norm=0;
            for(int i=0;i<mean.Length;i++)
            {
                var difference=item[i]-mean[i];
                result[i]=difference;
                norm+=difference*difference;
            }
            if (norm>0)
            {
                norm=MathF.Sqrt(norm);
                for(int i=0;i<result.Length;i++) result[i]/=norm;
            }
            return result;
        }

        internal ThemeRanker(IReadOnlyList<(string Area,float[] Vector)> rows)
        {
            if (rows.Count is <20 or >640 || rows.Any(r=>!ThemeAreas.Any(t=>t.Id==r.Area)) ||
                ThemeAreas.Any(t=>rows.Count(r=>r.Area==t.Id)<2))
                throw new InvalidDataException("Provide at least two reference excerpts per discipline.");
            mean=Average(rows.Select(r=>r.Vector));
            topics=rows.GroupBy(r=>r.Area).Select(g=>(g.Key,Centered(Average(g.Select(r=>r.Vector))),
                g.Select(r=>Centered(r.Vector)).ToArray())).ToArray();
        }

        internal (string Area,double Score)[] Rank(float[] item)
        {
            var point=Centered(item);
            return topics.Select(group=>
            {
                double nearest=group.Examples.Select(v=>LlamaStoryEmbeddings.Similarity(v,point))
                    .OrderDescending().Take(3).Average();
                return (group.Area,Score:0.65*LlamaStoryEmbeddings.Similarity(group.Center,point)+0.35*nearest);
            }).Where(x=>x.Score>0.04).OrderByDescending(x=>x.Score).ThenBy(x=>x.Area,StringComparer.Ordinal).Take(3).ToArray();
        }
    }

    internal static HttpClient LocalThemeClient()
    {
        var settings=new ConfigurationBuilder().AddEnvironmentVariables().Build();
        using var configurationLifetime=settings as IDisposable;
        var client=new HttpClient(new SocketsHttpHandler{UseProxy=false,AllowAutoRedirect=false,UseCookies=false});
        try
        {
            LlamaServer.Configure(client,settings);
            client.Timeout=TimeSpan.FromSeconds(45);
            client.MaxResponseContentBufferSize=3*1024*1024;
            return client;
        }
        catch { client.Dispose(); throw; }
    }

    internal static async Task<ThemeReference?> ReadReferenceAsync(string path,IProgress<StudioProgress>? progress,
        CancellationToken token)
    {
        try
        {
            if (!Path.IsPathFullyQualified(path)) throw new InvalidDataException("Use an absolute reference path.");
            await using var file=File.OpenRead(path);
            if (file.Length>1024*1024) throw new InvalidDataException("Use a reference of at most 1 MiB.");
            var calibration=await JsonSerializer.DeserializeAsync<ThemeReference>(file,StudioWorkspace.Json,token);
            if (calibration is not {Version:1,Examples.Count:>=20 and <=640} ||
                !StudioSource.Short(calibration.Model,120) ||
                calibration.Examples.Any(r=>r==null || !StudioSource.Short(r.Passage,500) || !ThemeAreas.Any(t=>t.Id==r.Area)) ||
                calibration.Examples.DistinctBy(e=>e.Passage).Count()!=calibration.Examples.Count ||
                ThemeAreas.Any(t=>calibration.Examples.Count(e=>e.Area==t.Id)<2))
                throw new InvalidDataException("Invalid private theme reference.");
            return calibration;
        }
        catch(Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            progress?.Report(new("Theme search",0,1,"Check the local example file. Continuing with manuscript evidence."));
            return null;
        }
    }

    internal static async Task<IReadOnlyList<ThemeTarget>> SemanticTargetsAsync(ThemeReference calibration,
        IReadOnlyList<ThemeTarget> original,List<ThemeTarget> candidates,IReadOnlyList<string> disciplines,
        IProgress<StudioProgress>? progress,CancellationToken token)
    {
        if (candidates.Count==0) return original;
        try
        {
            using var client=LocalThemeClient();
            using var stop=CancellationTokenSource.CreateLinkedTokenSource(token);
            stop.CancelAfter(TimeSpan.FromMinutes(2));
            var model=await LlamaServer.InstalledAsync(client,calibration.Model,stop.Token);
            var vectors=await EncodeAsync(client,model.Name,
                [..calibration.Examples.Select(r=>r.Passage),..candidates.Select(c=>PairText(c.Pair))],stop.Token);
            var index=new ThemeRanker(calibration.Examples.Select((e,i)=>(e.Area,vectors[i])).ToArray());
            var found=candidates.SelectMany((c,i)=>index.Rank(vectors[calibration.Examples.Count+i])
                .Select(r=>(Target:c with {Area=r.Area},r.Score))).OrderByDescending(r=>r.Score)
                .ToLookup(x=>x.Target.Area,x=>x.Target);
            // Reserve two places for original citations when available.
            return disciplines.SelectMany(area=>original.Where(t=>t.Area==area).Take(2)
                .Concat(found[area]).Concat(original.Where(t=>t.Area==area).Skip(2))
                .DistinctBy(t=>(t.EarlierChapter,t.Chapter)).Take(PairsPerTheme)).ToArray();
        }
        catch(Exception ex) when (!token.IsCancellationRequested && ex is IOException or HttpRequestException or
            UnauthorizedAccessException or JsonException or InvalidDataException or OperationCanceledException)
        {
            progress?.Report(new("Theme search",0,1,"Local semantic search is unavailable. Continuing with manuscript evidence."));
            return original;
        }
    }
}
