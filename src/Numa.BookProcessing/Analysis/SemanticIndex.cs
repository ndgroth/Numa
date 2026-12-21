using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Numa.Core;

namespace Numa.BookStudio;

// Offline editorial index. The engine rebuilds the relevant relations from
// visible text at play time, including on legacy packages without this file.
public static class SemanticIndex
{
    private sealed record Reference(string Scene,int Chapter,int? ChoiceIndex,string Predicate,int Start,int Length,string Sha256);
    private sealed record Report(int Version,string BookId,string Edition,string BookSha256,string WorldDigest,
        int Scenes,int Unsegmented,int WithReferences,int Total,int Omitted,IReadOnlyDictionary<string,int> Predicates,
        IReadOnlyList<Reference> References);

    private static Report Inspect(StoryPackage package,CancellationToken cancel)
    {
        int eligible=0,withReferences=0,total=0;
        var counts=new SortedDictionary<string,int>(StringComparer.Ordinal);
        List<Reference> citations=[];
        foreach(var scene in package.Book.Scenes)
        {
            cancel.ThrowIfCancellationRequested();
            if(scene.Id=="choose-viewpoint" || scene.ViewpointId=="source-narrator" || scene.Interventions.Count!=0)continue;
            eligible++;
            var start=total;
            foreach(var item in SemanticWorld.Locators(scene))
            {
                counts[item.Relation]=counts.GetValueOrDefault(item.Relation)+1;
                total++;
                if(citations.Count>=4096)continue;
                var source=item.ChoiceIndex is int index ? scene.Actions[index].Passage : scene.Passage;
                var text=source.Substring(item.Start,item.Length);
                var digest=Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
                citations.Add(new(scene.Id,scene.Chapter,item.ChoiceIndex,item.Relation,item.Start,item.Length,digest));
            }
            if(total!=start)withReferences++;
        }
        return new(1,package.Book.Id,package.Book.Edition,Convert.ToHexStringLower(package.BookDigest.Span),
            Convert.ToHexStringLower(package.WorldDigest.Span),package.Book.Scenes.Count,eligible,withReferences,total,
            total-citations.Count,counts,citations);
    }

    private static FileStream Open(string path)
    {
        if(!Path.GetExtension(path).Equals(".json",StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Choose a new JSON file for the semantic evidence report.");
        return new(path,FileMode.CreateNew,FileAccess.Write,FileShare.None);
    }

    internal static void Write(StoryPackage package,string path)
    {
        var report=Inspect(package,CancellationToken.None);
        using var output=Open(path);
        JsonSerializer.Serialize(output,report,JsonSerializerOptions.Web);
    }

    public static async Task<int> WriteAsync(StoryPackage package,string path,CancellationToken cancel=default)
    {
        cancel.ThrowIfCancellationRequested();
        var report=Inspect(package,cancel);
        await using var output=Open(path);
        await JsonSerializer.SerializeAsync(output,report,JsonSerializerOptions.Web,cancel);
        return report.Total;
    }
}
