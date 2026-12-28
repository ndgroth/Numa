using System.Text.Json;
using System.Text.Json.Serialization;
using Numa.Web.Services;

namespace Numa.BookStudio;

// Private working interpretations. Only the priority of a cited source passage
// and a predefined writing technique may guide adaptation.
public sealed record ReadingInsight(string Aspect, string Basis, string Interpretation, string Technique,
    int Importance, StudioEvidence Evidence, StudioEvidence? Earlier)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public EditorialEvidence? Verification { get; init; }
}
public sealed record ReadingAssessment(int Version, IReadOnlyList<ReadingInsight> Findings, int Passes,
    int Unverified, string? ReaderPriority)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public int PartialPasses { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public int RejectedFindings { get; init; }
}

internal static class CloseReading
{
    internal const int Version = 1;
    private const int Limit = 18;
    private sealed record Entry(int Index, int Chapter, string Quote, string Context, string Kind,
        string Basis, string? Observer);
    private sealed record Idea(string Aspect, string Basis, string Interpretation, string Technique, int Importance,
        int Evidence, int? Earlier = null);
    private sealed record Ideas([property:JsonConverter(typeof(LiteraryRows<Idea>))] List<Idea?> Findings);
    private sealed record Review(JsonElement[] Retain, JsonElement[] Uncertain);

    private const string Read = """
        NUMA_CLOSE_READING. Reread these source moments from the specified editorial perspective.
        Identify changes in meaning, not summaries. Consider the book's actual genre and narrative distance.
        For mystery distinguish testimony from proof, for historical fiction distinguish common custom from law,
        for fantasy infer limits on power, for other genres adapt to their own conventions. Do not force a genre.
        Return {"findings":[{"aspect":"subtext","basis":"inference","interpretation":"brief explanation",
        "technique":"gesture","importance":2,"evidence":3,"earlier":1}]} using source indices.
        At most six findings in the book's language, 300 characters each. Use only requested aspects.
        Use two distinct passages, earlier then evidence, for patterns, proposed history, contradictions,
        foreshadowing, thematic or genre readings. Optional earlier is null for a local insight.
        Unreliable testimony does not establish truth. Describe the apparent speaker, observer and uncertainty.
        Do not attribute intentions to a real author. Distinguish an inferred theme from facts.
        Basis is inference or hypothesis. A proposed unwritten history is always hypothesis.
        Technique is gesture, evidence, motive, constraint, voice or restraint. Importance 3 is pivotal,
        2 reinforces a pattern, 1 supplies texture. Omit unsupported findings. Empty findings are valid.
        """;
    private const string Assess = """
        NUMA_CLOSE_CRITIC. Independently test each interpretation using the original numbered quotations
        and context. Check the speaker and observer, chronology, alternative meanings, genre assumptions,
        authorial voice, and whether a late fact has been attributed too early. Exclude unsupported
        causation, contradictions created by mixing speakers and invented biography presented as certain.
        Retain a possible shared past only as uncertain. Never resolve a disputed claim by repetition.
        Return {"retain":[1],"uncertain":[2]} with disjoint one-based finding numbers. Omit rejected numbers.
        """;

    internal static async Task<LiteraryReading> AssessAsync(ImportedBook source, LiteraryReading reading,
        IStoryProvider provider, string cache, string? priority, IProgress<StudioProgress>? progress, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (LiteraryAnalysis.Problems(reading,source) is [var fault,..]) throw new InvalidDataException(fault);
        if (reading.Observations.Count == 0) return reading;
        if (!ImportFeedback.Valid(priority)) priority = null;
        var sourceText = source.Chapters.SelectMany(c=>c.Paragraphs).Select((p,i)=>(p.Id,p.Text,Order:i))
            .ToDictionary(p=>p.Id);
        var ordered = reading.Observations.Where(o=>o.Basis!="proposal")
            .OrderBy(o=>sourceText[o.Evidence.ParagraphId].Order)
            .ThenBy(o=>sourceText[o.Evidence.ParagraphId].Text.IndexOf(o.Evidence.Quote,StringComparison.Ordinal))
            .DistinctBy(o=>(o.Evidence.ParagraphId,Offset:sourceText[o.Evidence.ParagraphId].Text.IndexOf(o.Evidence.Quote,StringComparison.Ordinal))).ToArray();
        if (ordered.Length==0) return reading;
        var calls = new StudioModelCalls(provider,Directory.CreateDirectory(cache).FullName);
        var critic = new StudioModelCalls(LiteraryAnalysis.Critic(provider),cache);
        var retained = new List<ReadingInsight>();
        var passes = new List<(string[] Aspects,string[] Priority)>
        {
            (["genre","theme","voice","foreshadowing"],["clue","promise","revelation","choice","constraint"]),
            (["subtext","testimony","history","contradiction"],["belief","relationship","motive","revelation","promise"])
        };
        // A large manuscript or several contested accounts earn one additional rereading.
        if (ordered.Length > 90 || ordered.Count(o=>o.Kind=="belief" || o.Basis=="hypothesis")>=4)
            passes.Add(priority switch
            {
                "voice" => (["voice","genre","theme"],["relationship","event","motive"]),
                "world" => (["world","contradiction","history"],["routine","object","institution","place","constraint"]),
                "characters" => (["subtext","history","testimony"],["motive","relationship","belief"]),
                _ => (["foreshadowing","contradiction","world"],["clue","choice","promise","constraint","revelation"])
            });
        int failed=0,partial=0,rejected=0;
        foreach (var (passIndex,(aspects,kinds)) in passes.Index())
        {
            token.ThrowIfCancellationRequested();
            progress?.Report(new("Rereading the manuscript",passIndex,passes.Count,
                "Checking " + string.Join(", ",aspects) + " against earlier and later passages."));
            var candidates = ordered.Where(o=>kinds.Contains(o.Kind))
                .OrderByDescending(o=>o.Importance).ThenBy(o=>retained.Any(r=>r.Evidence==o.Evidence))
                .DistinctBy(o=>o.Chapter).ToArray();
            var chosen = StudioSource.Sample(ordered,6).Concat(candidates).Concat(ordered.OrderByDescending(o=>o.Importance))
                .DistinctBy(o=>o.Evidence).Take(Limit).Select(o=>o.Evidence).ToHashSet();
            var selection = ordered.Where(o=>chosen.Contains(o.Evidence)).ToArray();
            var entries = selection.Select((o,i) =>
            {
                var text = sourceText[o.Evidence.ParagraphId].Text;
                var quote = o.Evidence.Quote;
                return new Entry(i+1,o.Chapter,quote,LiteraryAnalysis.Context(text,text.IndexOf(quote,StringComparison.Ordinal),
                    quote.Length),o.Kind,o.Basis,o.Observer);
            }).ToArray();
            try
            {
                var ideas = await calls.ReadAsync<Ideas>("literary perspectives",StoryTask.Reasoning,Read,
                    new { aspects,entries }, result =>
                    {
                        if (result.Findings is not { Count: <= 6 }) throw new InvalidDataException("Supply up to six insights.");
                        var numbers = result.Findings.OfType<Idea>().ToLookup(i=>(i.Aspect,i.Evidence,i.Earlier));
                        for (var n=0;n<result.Findings.Count;n++)
                        {
                            var item = result.Findings[n];
                            if (item == null || item.Basis is not ("inference" or "hypothesis") ||
                                !aspects.Contains(item.Aspect) || item.Evidence<1 || item.Evidence>selection.Length ||
                                item.Earlier is int earlier && (earlier < 1 || earlier >= item.Evidence) ||
                                numbers[(item.Aspect,item.Evidence,item.Earlier)].Count()!=1 ||
                                !Valid(Materialize(item,selection)))
                                result.Findings[n]=null;
                        }
                        if (result.Findings.Count>0 && result.Findings.All(i=>i==null))
                            throw new InvalidDataException("Check the requested aspects, chronology, technique, importance and uncertainty.");
                    },token,maxTokens:2000,structured:true);
                if (ideas.Findings.Count==0) continue;
                var invalid = await ReviewAsync(critic,ideas,aspects,entries,selection,retained,token);
                if (invalid>0) { partial++; rejected+=invalid; }
            }
            catch (InvalidDataException ex) when (StudioModelCalls.IsInvalidReply(ex)) { failed++; }
        }
        // A later reading can challenge an earlier one. A disputed finding
        // cannot direct a scene merely because it was proposed first.
        var findings = retained.GroupBy(r=>(r.Aspect,r.Evidence,r.Earlier))
            .Select(g=>g.Distinct().Count()==1 ? g.First() : g.First() with { Basis="hypothesis" }).ToArray();
        return Apply(reading,new(Version,findings,passes.Count,failed,priority)
            { PartialPasses=partial, RejectedFindings=rejected });
    }

    internal static LiteraryReading Apply(LiteraryReading reading,ReadingAssessment assessment)
    {
        var priorityBySource = assessment.Findings.Where(f=>f.Basis=="inference" && f.Importance==3)
            .SelectMany(f=>new[]{f.Evidence,f.Earlier}).OfType<StudioEvidence>().ToHashSet();
        return reading with
        {
            Assessment = assessment,
            Observations = reading.Observations.Select(o=>priorityBySource.Contains(o.Evidence) && o.Basis=="source"
                ? o with { Importance=3 } : o).ToArray()
        };
    }

    // Dropping a malformed idea must not redirect approvals to its neighbour.
    // Two decimal places per passage cover the maximum of 18 entries.
    private static async Task<int> ReviewAsync(StudioModelCalls critic, Ideas ideas, string[] aspects,
        Entry[] entries, LiteraryObservation[] selection, List<ReadingInsight> retained, CancellationToken token)
    {
        const string stage = "literary perspectives review";
        var accepted = ideas.Findings.OfType<Idea>().ToArray();
        int excluded = ideas.Findings.Count-accepted.Length;
        object input = new { entries,ideas.Findings };
        var legacy = excluded==0 && (accepted.Length==1 || critic.HasCheckpoint(stage,StoryTask.Reasoning,Assess,input));
        var proposals = accepted.Index().ToDictionary(row=>legacy ? row.Index+1 :
            (Array.IndexOf(aspects,row.Item.Aspect)+1)*10000 + row.Item.Evidence*100 + (row.Item.Earlier ?? 0),
            row=>row.Item);
        var prompt=Assess;
        if (!legacy)
        {
            input=new { entries, findings=proposals.Select(p=>new { finding=p.Key, proposal=p.Value }) };
            prompt=Assess.Replace("one-based finding numbers.",
                "printed finding identifiers. Copy the exact number from finding, never its position in the array.",
                StringComparison.Ordinal);
            if (!critic.HasCheckpoint(stage,StoryTask.Reasoning,prompt,input))
                prompt=prompt.Replace("""{"retain":[1],"uncertain":[2]}""","""{"retain":[],"uncertain":[]}""",
                    StringComparison.Ordinal)+"\nThe only available finding identifiers are "+string.Join(", ",proposals.Keys)+
                    ". Assign each supported finding to one array. Return empty arrays if none qualify.";
        }
        (int Number,bool Uncertain)[] clean=[];
        int bad=0;
        // A position in the original array is unsafe after a bad row was
        // removed. Constrain structured decoders to the surviving IDs too.
        var choices = new { type="array",items=new { type="integer",@enum=proposals.Keys.ToArray() } };
        var schema = JsonSerializer.SerializeToElement(new
        {
            type="object",properties=new { retain=choices,uncertain=choices },
            required=new[] { "retain","uncertain" },additionalProperties=false
        });
        await critic.ReadAsync<Review>(stage,StoryTask.Reasoning,prompt,input, review =>
        {
            if (review.Retain == null || review.Uncertain == null || review.Retain.Length + review.Uncertain.Length>12)
                throw new InvalidDataException("Supply both arrays of finding numbers.");
            static int Number(JsonElement row) => row.ValueKind==JsonValueKind.Number && row.TryGetInt32(out int n) ? n : 0;
            var rows = review.Retain.Select(r=>(Number:Number(r),Uncertain:false))
                .Concat(review.Uncertain.Select(r=>(Number:Number(r),Uncertain:true))).ToArray();
            clean=rows.GroupBy(r=>r.Number).Where(g=>g.Count()==1 && proposals.ContainsKey(g.Key)).Select(g=>g.Single()).ToArray();
            bad=rows.Length-clean.Length;
            if (bad>0 && clean.Length==0)
                throw new InvalidDataException("Use only these finding identifiers, at most once each: "+string.Join(", ",proposals.Keys)+".");
        },token,maxTokens:450,responseSchema:schema);
        foreach (var row in clean)
        {
            var finding = Materialize(proposals[row.Number],selection);
            retained.Add(row.Uncertain ? finding with { Basis="hypothesis" } : finding);
        }
        return excluded+bad;
    }

    // Neither the private genre theory nor a later discovery goes to the scene
    // writer. The review selects a technique, never externally supplied prose.
    internal static string? Direction(ReadingAssessment? assessment, AdaptedScene scene)
    {
        var technique = assessment?.Findings.Where(f=>f.Basis=="inference" && f.Earlier==null &&
                scene.Evidence.Any(e=>e.ParagraphId==f.Evidence.ParagraphId &&
                    e.Quote.Contains(f.Evidence.Quote,StringComparison.Ordinal)) &&
                scene.Passage.Contains(f.Evidence.Quote,StringComparison.Ordinal))
            .MaxBy(f=>f.Importance)?.Technique ??
            assessment?.Findings.FirstOrDefault(f=>f.Aspect=="genre" && f.Basis=="inference")?.Technique;
        return technique switch
        {
            "gesture" => "Explore the visible gesture without deciding what another character meant.",
            "evidence" => "Let the reader test a local observation or account without presuming it is true.",
            "motive" => "Offer competing ways for this character to pursue a visible objective.",
            "constraint" => "Let the reader explore an established cost, custom or limit.",
            "voice" => "Preserve the narrative distance and offer a choice in the idiom of this exchange.",
            "restraint" => "Leave room for silence. Do not invent a confrontation to fill a pause.",
            _ => null
        };
    }

    private static ReadingInsight Materialize(Idea item,LiteraryObservation[] selection)
    {
        var current = selection[item.Evidence-1];
        var earlier = item.Earlier is int i ? selection[i-1] : null;
        var uncertain = current.Basis=="hypothesis" || earlier?.Basis=="hypothesis" || item.Aspect=="history";
        return new(item.Aspect,uncertain ? "hypothesis" : item.Basis,item.Interpretation,item.Technique,
            item.Importance,current.Evidence,earlier?.Evidence);
    }

    private static bool Valid(ReadingInsight item) =>
        item is { Aspect:"genre" or "theme" or "voice" or "foreshadowing" or "testimony" or "history" or
            "subtext" or "contradiction" or "world", Basis:"inference" or "hypothesis",
            Technique:"gesture" or "evidence" or "motive" or "constraint" or "voice" or "restraint",
            Importance: >=1 and <=3, Evidence:not null } &&
        StudioSource.Short(item.Interpretation,300) && (item.Aspect!="history" || item.Basis=="hypothesis") &&
        (item.Earlier!=null || item.Aspect is "subtext" or "testimony" or "world" or "voice");

    internal static bool Valid(ReadingAssessment assessment,Dictionary<StudioEvidence,(int Order,int Offset)> citations) =>
        assessment is { Version:Version or 2, Passes: >= 2 and <= 3, Findings.Count: <= 18, Unverified: >= 0 } &&
        assessment.PartialPasses>=0 && assessment.RejectedFindings>=assessment.PartialPasses &&
        assessment.Unverified <= assessment.Passes-assessment.PartialPasses &&
        (assessment.ReaderPriority==null || ImportFeedback.Valid(assessment.ReaderPriority)) &&
        assessment.Findings.All(f=>Valid(f) && citations.TryGetValue(f.Evidence,out var b) &&
            (f.Earlier==null || citations.TryGetValue(f.Earlier,out var a) && a.CompareTo(b)<0) &&
            (assessment.Version == 1 ? f.Verification == null :
                f.Verification is { Passed:true } proof &&
                EditorialEvidenceChecks.Valid(proof,f.Earlier?.Quote ?? "",f.Evidence.Quote,"") &&
                EditorialEvidenceChecks.HasSourceFigures(f.Interpretation,f.Earlier?.Quote ?? "",f.Evidence.Quote,proof)));
}
