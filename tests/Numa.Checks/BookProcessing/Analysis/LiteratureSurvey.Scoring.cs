using System.Text.Json;
using Numa.BookStudio;

namespace Numa.Checks;

internal static partial class LiteratureSurvey
{
    internal sealed record CastLabel(string Name,bool Supported);
    internal sealed record RelationshipLabel(string From,string To,bool Supported);
    internal sealed record ConnectionLabel(string Category,string Earlier,string Later,bool Supported,string? Reason=null);
    internal sealed record Key(int Version,string SourceHash,CastLabel[] Cast,RelationshipLabel[] Relationships,ConnectionLabel[] Connections);
    internal sealed record Counts(int TruePositive,int FalsePositive,int TrueNegative,int FalseNegative,int Unmeasured,int MissedPositive=0)
    {
        private static decimal? Rate(int n,int d)=>d==0 ? null : decimal.Round((decimal)n/d,4);
        public decimal? Precision=>Rate(TruePositive,TruePositive+FalsePositive);
        public decimal? Recall=>Rate(TruePositive,TruePositive+FalseNegative);
        public decimal? EndToEndRecall=>Rate(TruePositive,TruePositive+FalseNegative+MissedPositive);
        public decimal? FalsePositiveRate=>Rate(FalsePositive,FalsePositive+TrueNegative);
        public decimal? FalseNegativeRate=>Rate(FalseNegative,TruePositive+FalseNegative);
        public decimal? Accuracy=>Rate(TruePositive+TrueNegative,TruePositive+TrueNegative+FalsePositive+FalseNegative);
        internal Counts Add(bool expected,bool? observed)=>observed switch
        {
            null=>this with {Unmeasured=Unmeasured+1,MissedPositive=MissedPositive+(expected?1:0)},
            true when expected=>this with {TruePositive=TruePositive+1},
            true=>this with {FalsePositive=FalsePositive+1},
            false when expected=>this with {FalseNegative=FalseNegative+1},
            _=>this with {TrueNegative=TrueNegative+1}
        };
    }

    private static async Task<T> ReadAsync<T>(string path,long limit)
    {
        await using var file=File.OpenRead(path);
        if (file.Length>limit) throw new InvalidDataException("This evaluation file exceeds the permitted size.");
        return await JsonSerializer.DeserializeAsync<T>(file,StudioModelCalls.Options) ??
            throw new InvalidDataException("Empty evaluation file.");
    }

    internal static async Task ScoreAsync(string path,string reportPath,string keyPath)
    {
        var source=await ManuscriptImporter.ImportAsync(Path.GetFullPath(path),default,false);
        var report=await ReadAsync<Survey>(reportPath,4*1024*1024);
        if (report.Version is not (1 or 2 or 3) || report.Sha256!=source.Sha256 || report.Fingerprint!=ManuscriptCast.Hash(report with {Fingerprint=""}) ||
            report.Connections!=null && !NarrativeConnections.Valid(report.Connections,source))
            throw new InvalidDataException("The evaluated evidence must match the manuscript and survey.");
        var key=await ReadAsync<Key>(keyPath,256*1024);
        var counts=Score(source,report.Queries??[],report.Plays??[],report.Names,report.Connections,key,report.Exchanges);
        var result=new {version=1,report.Sha256,report.Fingerprint,labels=ManuscriptCast.Hash(key),counts};
        await File.WriteAllBytesAsync(Path.ChangeExtension(reportPath,"scores.json"),JsonSerializer.SerializeToUtf8Bytes(result,StudioWorkspace.Json));
        Console.WriteLine(JsonSerializer.Serialize(result,JsonSerializerOptions.Web));
    }

    internal static Dictionary<string,Counts> Score(ImportedBook source,Retrieval[] queries,Intervention[] plays,
        string[] names,ConnectionStudy? study,Key key,Address[]? exchanges=null)
    {
        if (key.Version!=1 || !string.Equals(key.SourceHash,source.Sha256,StringComparison.OrdinalIgnoreCase) ||
            key.Cast is not {Length:>0 and <=512} || key.Connections is not {Length:>0 and <=512} ||
            key.Relationships is not {Length:<=512} || study!=null && !NarrativeConnections.Valid(study,source))
            throw new InvalidDataException("Supply bounded labels for this manuscript.");
        var counts=new Dictionary<string,Counts>();
        var noted=new HashSet<(string,string,string)>();
        void Mark(string category,string a,string b,bool expected,bool? result)
        {
            if (string.IsNullOrWhiteSpace(a) || !noted.Add((category,a,b))) throw new InvalidDataException("Duplicate or empty label.");
            counts[category]=(counts.GetValueOrDefault(category)??new Counts(0,0,0,0,0)).Add(expected,result);
        }
        var cast=names.Select(StudioSource.Key).ToHashSet();
        foreach (var label in key.Cast)
        {
            var name=StudioSource.Key(label.Name);
            Mark("cast",name,"",label.Supported,cast.Contains(name));
        }
        foreach (var label in key.Relationships)
        {
            string from=StudioSource.Key(label.From),to=StudioSource.Key(label.To);
            if (from==to || string.IsNullOrEmpty(to)) throw new InvalidDataException("A relationship needs two different people.");
            var contact=study?.Findings.Where(f=>f.Decision!="disputed" &&
                BookProjectImporter.ContainsPhrase(f.Later.Quote,label.From) &&
                BookProjectImporter.ContainsPhrase(f.Later.Quote,label.To)).ToArray();
            Mark("directed interaction",from,to,label.Supported,exchanges?.Any(e=>
                StudioSource.Key(e.From)==from && StudioSource.Key(e.To)==to));
            Mark("model interaction",from,to,label.Supported,contact is not {Length:>0} ? null :
                contact.Any(f=>f.Decision=="supported" && f.Basis=="depicted" && f.From!=null && f.To!=null &&
                    StudioSource.Key(f.From)==from && StudioSource.Key(f.To)==to));
        }
        var paragraphs=source.Chapters.SelectMany(c=>c.Paragraphs).ToArray();
        int Resolve(string fragment)
        {
            if (StudioSource.Short(fragment,360) && paragraphs.Index().Where(p=>p.Item.Text.Contains(fragment,StringComparison.Ordinal))
                .Take(2).ToArray() is [var match]) return match.Index;
            throw new InvalidDataException("A label must identify one and only one paragraph.");
        }
        foreach (var link in key.Connections)
        {
            int earlier=Resolve(link.Earlier),later=Resolve(link.Later);
            if (earlier>=later) throw new InvalidDataException("Label endpoints must respect manuscript order.");
            var a=paragraphs[earlier];
            var b=paragraphs[later];
            bool First(StudioEvidence e)=>e.ParagraphId==a.Id && e.Quote.Contains(link.Earlier,StringComparison.Ordinal);
            bool Last(StudioEvidence e)=>e.ParagraphId==b.Id && e.Quote.Contains(link.Later,StringComparison.Ordinal);
            var finding=study?.Findings.SingleOrDefault(f=>First(f.Earlier) && Last(f.Later));
            var trials=plays.Where(p=>First(p.Origin) && p.Outcome=="verified" && p.Later!=null).ToArray();
            bool? actual=link.Category switch
            {
                "retrieval"=>queries.SingleOrDefault(q=>First(q.Anchor))?.Results.Any(Last),
                "consequence"=>trials.Any(t=>Last(t.Later!)) ? true : null,
                "chronology"=>finding is {EventOrder:"recalled"},
                "causality"=>finding is {Kind:"cause" or "contribution",Decision:"supported"},
                "belief"=>finding is {Kind:"misunderstanding",Decision:"supported"},
                "ambiguity"=>finding is {Kind:"ambiguity",Decision:"ambiguous"},
                _=>throw new InvalidDataException("Unknown evaluation dimension.")
            };
            if (link.Category is not ("retrieval" or "consequence") && finding is null or { Decision:"disputed" })
                actual=null;
            Mark(link.Category,a.Id,b.Id,link.Supported,actual);
        }
        return counts;
    }
}
