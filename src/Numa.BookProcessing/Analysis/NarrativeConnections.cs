using System.Text.Json;
using System.Text.Json.Serialization;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.BookStudio;

// A second, compact reading of the actual words. The two readers never see
// one another's labels. Even agreement cannot grant a fact or a witness.
public sealed record ConnectionStudy(int Version,string SourceHash,int Selected,int Failed,
    IReadOnlyList<NarrativeConnection> Findings,string Fingerprint)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ConnectionPair>? Attempts {get;init;}
}
public sealed record ConnectionPair(string Earlier,string Later);
public sealed record NarrativeConnection(StudioEvidence Earlier,StudioEvidence Later,string Kind,
    string EventOrder,string Basis,string? From,string? To,string Reading,string Challenge,string Decision);

internal static class NarrativeConnections
{
    internal static readonly string[] Kinds=["cause","contribution","misunderstanding","echo","ambiguity","change","unrelated"];
    internal static readonly string[] Orders=["forward","recalled","parallel","unknown"];
    internal static readonly string[] Bases=["depicted","reported","believed","interpretation","hypothesis","contradicted"];
    internal sealed record Opinion(int Id,string Kind,string EventOrder,string Basis,string? From,string? To,string Reason);
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Skip)]
    private sealed record RowId(int Id);
    private sealed class OpinionRowsAttribute : JsonConverterAttribute
    {
        public override JsonConverter CreateConverter(Type typeToConvert) => new LiteraryRows<Opinion>
        {
            RejectAbove=Batch,UniqueId=row=>row.Deserialize<RowId>(StudioModelCalls.Options)?.Id
        };
    }
    private sealed record Answer([property:OpinionRows] List<Opinion?> Rows);
    internal sealed record Pair(StudioEvidence Earlier,StudioEvidence Later);
    private const int Batch=4;
    private const string Brief="""
        Study the two excerpts for each id independently of other ids. Use only these words, no outside knowledge.
        Each pair is a question, not a suggested connection. Prefer unrelated if the text cannot show a link.
        kind: cause (necessary), contribution (helps bring it about), misunderstanding (explicit belief at odds
        with events), echo (a recurring image), ambiguity (two live explanations), change or unrelated.
        Mere sequence is unrelated. For eventOrder compare the events, not when the reader learns them.
        Use recalled when the second excerpt shows an event preceding the first, parallel for simultaneous events,
        forward for demonstrably later events, unknown otherwise. For basis of the later claim use depicted,
        reported, believed, interpretation, hypothesis or contradicted. A report alone never proves a fact.
        A cause or contribution requires forward and depicted. Never infer causation from a repeated word.
        For an explicit interaction IN THE LATER EXCERPT ONLY, select two different names from its people list.
        Use from for the actor, to for the recipient. Use null for both if fewer than two names or if uncertain.
        Never infer reciprocity or a witness. Give a reason in one sentence under 120 characters.
        Return {"rows":[{"id":1,"kind":"unrelated","eventOrder":"unknown","basis":"reported",
        "from":null,"to":null,"reason":"..."}]}. At most one row per supplied id.
        """;

    internal static Pair[] Select(ImportedBook source,LiteraryReading reading,ManuscriptIndex index,
        string depth,CancellationToken token)
    {
        int limit=WholeBookHierarchy.Budget(depth)*2;
        var positions=source.Chapters.SelectMany(c=>c.Paragraphs.Select(p=>(p.Id,c.Number)))
            .Index().ToDictionary(p=>p.Item.Id,p=>(p.Index,p.Item.Number));
        var goals=reading.Observations.Where(o=>o.Basis=="source").OrderByDescending(o=>o.Importance)
            .Select(o=>o.Evidence).DistinctBy(e=>e.ParagraphId).Take(64);
        var all=source.Chapters.SelectMany(c=>c.Paragraphs).Where(p=>p.Text.Length>=12).ToArray();
        var seeds=goals.Concat(StudioSource.Sample(all,64).Select(p=>new StudioEvidence(p.Id,ManuscriptIndex.Excerpt(p.Text))))
            .DistinctBy(e=>e.ParagraphId);
        var candidates=new List<(Pair Pair,int Distance,int Rank)>();
        foreach (var seed in seeds)
        {
            token.ThrowIfCancellationRequested();
            var a=positions[seed.ParagraphId];
            int rank=0;
            foreach (var other in index.Related(seed,4))
            {
                var b=positions[other.ParagraphId];
                if (other.Quote==seed.Quote || other.Quote.Length<8 || seed.Quote.Length<8) continue;
                candidates.Add((a.Index<b.Index ? new(seed,other) : new(other,seed),Math.Abs(a.Number-b.Number),rank++));
            }
        }
        var used=new HashSet<string>();
        var pairs=new List<Pair>();
        foreach (var item in candidates.OrderBy(c=>c.Rank).ThenByDescending(c=>c.Distance))
        {
            var p=item.Pair;
            if (used.Contains(p.Earlier.ParagraphId) || used.Contains(p.Later.ParagraphId)) continue;
            pairs.Add(p);
            used.Add(p.Earlier.ParagraphId);
            used.Add(p.Later.ParagraphId);
            if (pairs.Count==limit) break;
        }
        // A brief work may exhaust distinct endpoints with budget left.
        // Revisit a strong bridge once, keeping the original comparisons.
        // A connection can have more than one cause or more than one payoff.
        if (pairs.Count<limit)
        {
            var considered=pairs.Select(p=>(p.Earlier.ParagraphId,p.Later.ParagraphId)).ToHashSet();
            var revisited=new HashSet<string>();
            var related=candidates.Where(c=>!considered.Contains((c.Pair.Earlier.ParagraphId,c.Pair.Later.ParagraphId)))
                .Select(c=>(c.Pair,c.Distance,Shared:SharedTerms(c.Pair))).Where(c=>c.Shared>=2)
                .OrderByDescending(c=>c.Shared).ThenByDescending(c=>c.Distance);
            foreach (var item in related)
            {
                var pair=item.Pair;
                if (revisited.Contains(pair.Earlier.ParagraphId) || revisited.Contains(pair.Later.ParagraphId)) continue;
                pairs.Add(pair);
                revisited.Add(pair.Earlier.ParagraphId);
                revisited.Add(pair.Later.ParagraphId);
                if (pairs.Count==limit) break;
            }
        }
        return pairs.ToArray();

        static int SharedTerms(Pair pair) => StudioSource.Key(pair.Earlier.Quote).Split(' ')
            .Intersect(StudioSource.Key(pair.Later.Quote).Split(' ')).Count(t=>t.Length>=4);
    }

    internal static async Task<ConnectionStudy?> ReadAsync(ImportedBook source,LiteraryReading reading,
        IEnumerable<CastProfile> cast,IStoryProvider provider,string cache,string depth,
        IProgress<StudioProgress>? progress,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (source.Chapters.Count<2) return null;
        var profiles=cast.Where(p=>p.Id!=FullBookCompiler.BaselineId).ToArray();
        var index=new ManuscriptIndex(source,reading,token,profiles);
        var names=ManuscriptCast.UniqueNames(profiles);
        var pairs=Select(source,reading,index,depth,token);
        if (pairs.Length==0) return null;
        var folder=Directory.CreateDirectory(Path.Combine(cache,"connections-v1")).FullName;
        var writer=new StudioModelCalls(LiteraryAnalysis.Extractor(provider),folder);
        var critic=new StudioModelCalls(LiteraryAnalysis.Critic(provider),folder);
        var findings=new List<NarrativeConnection>();
        int failed=0;
        foreach (var batch in pairs.Chunk(Batch))
        {
            token.ThrowIfCancellationRequested();
            progress?.Report(new("Checking narrative connections",findings.Count+failed,pairs.Length,
                "Comparing source passages independently for event order, reported claims and alternative explanations."));
            var rows=batch.Select((p,i)=>new {id=i+1,earlier=p.Earlier.Quote,later=p.Later.Quote,
                people=profiles.SelectMany(person=>person.Aliases.Prepend(person.Name))
                    .Where(n=>StudioSource.Short(n,80) && p.Later.Quote.Contains(n,StringComparison.Ordinal) &&
                        names.ContainsKey(StudioSource.Key(n)) && BookProjectImporter.ContainsPhrase(p.Later.Quote,n))
                    .DistinctBy(n=>names[StudioSource.Key(n)].Id).Take(8).ToArray()}).ToArray();
            var schema=Schema(rows.Length,rows.Where(r=>r.people.Length>=2).SelectMany(r=>r.people).Distinct().ToArray());
            async Task<ILookup<int,Opinion>> Ask(StudioModelCalls client,string role)
            {
                try
                {
                    var answer=await client.ReadAsync<Answer>("narrative connections",StoryTask.Reasoning,
                        role+"\n"+Brief,new {rows},a=>StudioSource.Require(a.Rows is {Count:<=Batch},"Use only the supplied ids."),
                        token,maxTokens:1000,singleAttempt:true,responseSchema:schema);
                    return answer.Rows.OfType<Opinion>().ToLookup(r=>r.Id);
                }
                catch (InvalidDataException ex) when (StudioModelCalls.IsInvalidReply(ex,true))
                { return Array.Empty<Opinion>().ToLookup(r=>r.Id); }
            }
            var first=await Ask(writer,"NUMA_CONNECTIONS. Identify the strongest textual connection.");
            if (!first.Any()) { failed+=batch.Length; continue; }
            var last=await Ask(critic,"NUMA_CONNECTION_CHALLENGE. Independently test for coincidence, mistaken attribution and hindsight.");
            foreach (var (position,pair) in batch.Index())
            {
                bool Eligible(Opinion o)=>Valid(o,pair) && (o.From==null ||
                    rows[position].people.Contains(o.From) && rows[position].people.Contains(o.To));
                if (first[position+1].ToArray() is not [var a] || last[position+1].ToArray() is not [var b] ||
                    !Eligible(a) || !Eligible(b)) { failed++; continue; }
                bool agree=a.Kind==b.Kind && a.Basis==b.Basis && a.EventOrder==b.EventOrder && a.From==b.From && a.To==b.To;
                findings.Add(new(pair.Earlier,pair.Later,a.Kind,a.EventOrder,a.Basis,a.From,a.To,a.Reason,b.Reason,
                    !agree ? "disputed" : a.Kind=="unrelated" ? "withheld" :
                    a.Kind=="ambiguity" || a.Basis=="hypothesis" ? "ambiguous" : "supported"));
            }
        }
        var study=new ConnectionStudy(2,source.Sha256,pairs.Length,failed,findings,"")
            {Attempts=pairs.Select(p=>new ConnectionPair(p.Earlier.ParagraphId,p.Later.ParagraphId)).ToArray()};
        return study with {Fingerprint=ManuscriptCast.Hash(study)};
    }

    private static JsonElement Schema(int count,string[] names)
    {
        var empty=new {type="null"};
        object participant=names.Length==0 ? empty :
            new {anyOf=new object[]{empty,new {type="string",@enum=names}}};
        var item=new {type="object",additionalProperties=false,
            required=new[]{"id","kind","eventOrder","basis","from","to","reason"},
            properties=new {id=new {type="integer",@enum=Enumerable.Range(1,count)},kind=new {type="string",@enum=Kinds},
                eventOrder=new {type="string",@enum=Orders},basis=new {type="string",@enum=Bases},
                from=participant,to=participant,reason=new {type="string",maxLength=220}}};
        return JsonSerializer.SerializeToElement(new {type="object",additionalProperties=false,required=new[]{"rows"},
            properties=new {rows=new {type="array",items=item,maxItems=count}}});
    }

    private static bool Valid(Opinion row,Pair pair)
    {
        bool Named(string name)=>StudioSource.Short(name,80) && name.Any(char.IsLetter) &&
            pair.Later.Quote.Contains(name,StringComparison.Ordinal) && BookProjectImporter.ContainsPhrase(pair.Later.Quote,name);
        return Kinds.Contains(row.Kind) && Orders.Contains(row.EventOrder) && Bases.Contains(row.Basis) &&
            StudioSource.Short(row.Reason,220) && EditorialEvidenceChecks.HasSourceFigures(row.Reason,pair.Earlier.Quote,pair.Later.Quote) &&
            (row.From==null && row.To==null || row.From!=null && row.To!=null && Named(row.From) && Named(row.To) &&
                StudioSource.Key(row.From)!=StudioSource.Key(row.To)) &&
            (row.Kind is not ("cause" or "contribution") || row.EventOrder=="forward" && row.Basis=="depicted");
    }

    internal static bool Valid(ConnectionStudy study,ImportedBook source)
    {
        if (study.Version is not (1 or 2) || study.SourceHash!=source.Sha256 || study.Selected is <1 or >32 ||
            study.Failed<0 || study.Findings==null || study.Findings.Count!=study.Selected-study.Failed ||
            study.Fingerprint!=ManuscriptCast.Hash(study with {Fingerprint=""})) return false;
        var positions=source.Chapters.SelectMany(c=>c.Paragraphs.Select(p=>(c.Number,p.Id,p.Text)))
            .Index().ToDictionary(p=>p.Item.Id,p=>(p.Index,p.Item.Number,p.Item.Text));
        var seen=new HashSet<ConnectionPair>();
        if (study.Version==2 && (study.Attempts==null || study.Attempts.Count!=study.Selected ||
            study.Attempts.Any(a=>a?.Earlier==null || a.Later==null ||
                !positions.TryGetValue(a.Earlier,out var earlier) || !positions.TryGetValue(a.Later,out var later) ||
                earlier.Index>=later.Index || earlier.Number==later.Number) ||
            study.Attempts.Distinct().Count()!=study.Selected)) return false;
        bool Cite(StudioEvidence e)=>e?.ParagraphId!=null && StudioSource.Short(e.Quote,360) &&
            positions.TryGetValue(e.ParagraphId,out var p) && p.Text.Contains(e.Quote,StringComparison.Ordinal);
        return study.Findings.All(f=>f!=null && Cite(f.Earlier) && Cite(f.Later) &&
            positions[f.Earlier.ParagraphId].Index<positions[f.Later.ParagraphId].Index &&
            positions[f.Earlier.ParagraphId].Number!=positions[f.Later.ParagraphId].Number &&
            seen.Add(new(f.Earlier.ParagraphId,f.Later.ParagraphId)) &&
            (study.Version==1 || study.Attempts!.Contains(new ConnectionPair(f.Earlier.ParagraphId,f.Later.ParagraphId))) &&
            (f.Decision=="disputed" || f.Decision==(f.Kind=="unrelated" ? "withheld" :
                f.Kind=="ambiguity" || f.Basis=="hypothesis" ? "ambiguous" : "supported")) &&
            StudioSource.Short(f.Challenge,220) &&
            Valid(new Opinion(1,f.Kind,f.EventOrder,f.Basis,f.From,f.To,f.Reading),new(f.Earlier,f.Later)));
    }
}
