using System.Text.RegularExpressions;

namespace Numa.BookStudio;

// Source order is authoritative here. A recollection or an account can
// point backwards without changing when it was disclosed to the reader.
public sealed record LiteraryScene(string Start,int Paragraphs,string? TimeCue,int Direct,int Inferred,int Open);
public sealed record ChapterReading(int Number,int Paragraphs,int Observations,IReadOnlyList<LiteraryScene> Scenes,
    int Supported,int Ambiguous,bool Sampled);
public sealed record SequenceReading(IReadOnlyList<string> ParagraphIds,int Proposals,int Reviewed,int Unverified);
public sealed record CharacterJourney(string Name,int Mentions,IReadOnlyList<int> Moments);
public sealed record WholeBookHierarchy(int Version,string Depth,IReadOnlyList<ChapterReading> Chapters,
    IReadOnlyList<SequenceReading> Sequences,IReadOnlyList<CharacterJourney> Journeys,string ObservationHash,string Fingerprint)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public int Panels => Sequences.Count;

    internal static string Normalize(string? depth) => depth?.Trim().ToLowerInvariant() switch
    {
        "advanced"=>"advanced","comprehensive"=>"comprehensive",_=>"standard"
    };
    internal static int Budget(string depth) => depth switch { "advanced"=>8,"comprehensive"=>16,_=>4 };

    internal static WholeBookHierarchy Build(ImportedBook source,LiteraryReading reading,WholeBookReview review,
        string depth,IReadOnlyList<SequenceReading> sequences,CancellationToken token)
    {
        var samples=review.Evidence.Select(e=>e.ParagraphId).ToHashSet(StringComparer.Ordinal);
        var notes=reading.Observations.ToLookup(o=>o.Evidence.ParagraphId);
        var decisions=review.Findings.SelectMany(f=>new[]{f.Earlier,f.Later}.Select(e=>(e.ParagraphId,Finding:f)))
            .ToLookup(p=>p.ParagraphId,p=>p.Finding);
        var chapters=new List<ChapterReading>();
        foreach (var chapter in source.Chapters)
        {
            token.ThrowIfCancellationRequested();
            List<LiteraryScene> scenes=[];
            var found=new HashSet<WholeBookFinding>();
            int count=0,direct=0,inferred=0,open=0;
            bool sampled=false;
            string start="";
            string? cue=null;
            void Finish()
            {
                if (count>0) scenes.Add(new(start,count,cue,direct,inferred,open));
                count=direct=inferred=open=0;
            }
            foreach (var p in chapter.Paragraphs)
            {
                token.ThrowIfCancellationRequested();
                var lead=p.Text[..Math.Min(p.Text.Length,360)];
                var time=TimeSignal.Match(lead);
                if (count==0 || SceneEvidenceIndex.BreaksScene(lead) || time.Success)
                {
                    Finish();
                    start=p.Id;
                    cue=time.Success ? time.Value : null;
                }
                count++;
                sampled|=samples.Contains(p.Id);
                found.UnionWith(decisions[p.Id]);
                foreach (var note in notes[p.Id])
                {
                    if (note.Basis=="source") direct++;
                    else if (note.Basis=="inference") inferred++;
                    else open++;
                }
            }
            Finish();
            chapters.Add(new(chapter.Number,chapter.Paragraphs.Count,scenes.Sum(s=>s.Direct+s.Inferred+s.Open),scenes,
                found.Count(f=>f.Decision=="supported"),found.Count(f=>f.Decision=="ambiguous"),sampled));
        }
        // Display source names, never resolve identities from a name alone.
        // Moments are offsets in this exact reading's observation list.
        var journeys=reading.Observations.Index().Where(p=>p.Item.Basis!="proposal")
            .SelectMany(p=>p.Item.People.Select(name=>(name,p.Index,p.Item.Chapter)))
            .GroupBy(p=>p.name,StringComparer.Ordinal).Where(g=>g.DistinctBy(p=>p.Chapter).Skip(1).Any())
            .OrderByDescending(g=>g.Count()).ThenBy(g=>g.Key,StringComparer.Ordinal).Take(256)
            .Select(g=>new CharacterJourney(g.Key,g.Count(),StudioSource.Sample(g.Select(p=>p.Index).ToArray(),24))).ToArray();
        var result=new WholeBookHierarchy(1,depth,chapters,sequences,journeys,Bind(reading.Observations),"");
        return result with {Fingerprint=result.Stamp(review)};
    }

    private static readonly Regex TimeSignal=new(
        @"^\s*(?:(?:\w+\s+){0,3}(?:years?|months?|days?|hours?)\s+(?:earlier|before|ago|later)|meanwhile|elsewhere|in those days|back then|(?:\w+\s+){1,2}(?:remembered|recalled))\b",
        RegexOptions.IgnoreCase|RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);

    private string Stamp(WholeBookReview review) =>
        ManuscriptCast.Hash(new {hierarchy=this with {Fingerprint=""},review=review with {Hierarchy=null}});

    internal bool Valid(WholeBookReview review,ImportedBook source)
    {
        if (Version!=1 || review.Version!=2 || Depth!=Normalize(Depth) ||
            Chapters==null || Chapters.Count!=source.Chapters.Count || Journeys is not {Count:<=256} ||
            Sequences is not {Count:>=1 and <=16} || Panels>Budget(Depth) ||
            Sequences.Any(s=>s?.ParagraphIds is not {Count:>=1 and <=36} || s.Proposals is <0 or >8 ||
                s.Reviewed<0 || s.Reviewed>s.Proposals || s.Unverified is <0 or >7) ||
            Sequences.Sum(s=>s.Proposals)!=review.Proposals || Sequences.Sum(s=>s.Reviewed)!=review.Findings.Count ||
            Sequences.Sum(s=>s.Unverified)!=review.Unverified ||
            !Sequences.SelectMany(s=>s.ParagraphIds).ToHashSet().SetEquals(review.Evidence.Select(e=>e.ParagraphId)) ||
            Chapters.Zip(source.Chapters).Any(p=>p.First==null || p.First.Number!=p.Second.Number ||
                p.First.Paragraphs!=p.Second.Paragraphs.Count || p.First.Scenes==null ||
                p.First.Scenes.Any(s=>s==null || s.Paragraphs<=0) ||
                p.First.Scenes.Sum(s=>(long)s.Paragraphs)!=p.First.Paragraphs) ||
            Chapters.Count(c=>c.Sampled)!=review.RepresentedChapters) return false;
        int offset=0;
        foreach (var panel in Sequences)
        {
            var ids=panel.ParagraphIds.ToHashSet(StringComparer.Ordinal);
            if (ids.Count!=panel.ParagraphIds.Count || review.Findings.Skip(offset).Take(panel.Reviewed).Any(f=>
                !ids.Contains(f.Earlier.ParagraphId) || !ids.Contains(f.Later.ParagraphId) ||
                f.Challenge!=null && !ids.Contains(f.Challenge.ParagraphId))) return false;
            offset+=panel.Reviewed;
        }
        return Fingerprint==Stamp(review);
    }

    // Applying a supported finding can increase importance without changing
    // the evidence. Rebinding the observer or the status of a claim cannot.
    private static string Bind(IReadOnlyList<LiteraryObservation> notes) =>
        ManuscriptCast.Hash(notes.Select(n=>new {n.Chapter,n.Evidence,n.Basis,n.Kind,n.People,n.Observer}));

    internal bool Matches(IReadOnlyList<LiteraryObservation> notes) =>
        Chapters.Sum(c=>(long)c.Observations)==notes.Count && ObservationHash==Bind(notes) &&
        Journeys.All(j=>j?.Moments is {Count:>=2 and <=24} &&
            j.Moments.All(i=>i>=0 && i<notes.Count && notes[i].People.Contains(j.Name)));
}
