using Numa.Core;
using System.Text.Json.Serialization;

namespace Numa.BookStudio;

// Private editorial material. The compiler can use a checked response
// tendency, never an editor's wording or a future character's knowledge.
public sealed record SpecialistStudy(int Version,string SourceHash,string Fingerprint,
    IReadOnlyList<SpecialistFinding> Findings,int Readings,int Recoveries,int Disputes)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<SpecialistAssignment>? Assignments { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? Disciplines { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? ReferenceHash { get; init; }
}

public sealed record SpecialistAssignment(string Area,int EarlierChapter,int Chapter,string Outcome,
    string? Request,SpecialistContext? Context)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public ThemePair? Pair { get; init; }
}
public sealed record ThemePair(StudioEvidence Earlier,StudioEvidence Later,string? EarlierObserver,string? LaterObserver)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public SpecialistContext? CrossCheck { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public bool QuestionMatch { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public bool SemanticMatch { get; init; }
}
public sealed record SpecialistContext(int Chapter,StudioEvidence Evidence);

public sealed record SpecialistFinding(string Area,string Viewpoint,string? Participant,int EarlierOrder,
    int Order,int EarlierChapter,int Chapter,StudioEvidence Earlier,StudioEvidence Later,
    string Interpretation,string Alternative,string Decision,string Reason,string? Tendency)
{
    public bool Recovered { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public ThemeAssessment? Assessment { get; init; }
    public bool Disputed { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? Resolution { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public bool SourceOnly { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public bool Supplemented { get; init; }

    internal bool CanGuidePlay => !SourceOnly && !Supplemented && Area!="continuity" &&
        Decision=="supported" && !Disputed && !Recovered;
}

internal static partial class LiterarySpecialists
{
    internal static readonly IReadOnlyList<(string Id,string Label)> Areas =
    [
        ("relationships","Relationships"),("structure","Narrative structure"),
        ("psychology","Psychology"),("world","World-building"),
        ("literary","Literary analysis"),("causality","Causality"),
        ("continuity","Continuity"),("interactive","Interactive design")
    ];
    private const int Version=2;

    // A consistency objection cannot be bypassed through a more favourable
    // assessment from another discipline at the same encounter.
    internal static void ProtectDisputes(SpecialistStudy study,HashSet<(string ActorId,int Order)> scenes)
    {
        foreach (var finding in study.Findings.Where(f=>f is
            { Area:"continuity",SourceOnly:false,Supplemented:false,Recovered:false,Disputed:true }))
        {
            scenes.Add((finding.Viewpoint,finding.EarlierOrder));
            scenes.Add((finding.Viewpoint,finding.Order));
        }
    }

    internal static SpecialistStudy Bind(ImportedBook source,IReadOnlyList<SpecialistFinding> findings,
        int readings,int recoveries,int disputes,IReadOnlyList<SpecialistAssignment>? assignments=null,
        IReadOnlyList<string>? disciplines=null)
    {
        var study=new SpecialistStudy(disciplines!=null ? ThemeVersion : assignments==null ? 1 : Version,
            source.Sha256,"",findings.ToArray(),readings,recoveries,disputes)
            { Assignments=assignments?.ToArray(),Disciplines=disciplines?.ToArray() };
        return study with {Fingerprint=ManuscriptCast.Hash(study)};
    }

    private static bool Ready(StudioDraft draft,ImportedBook source) =>
        draft.IncludesCompleteSource && draft.Literary?.SourceHash==source.Sha256 &&
        draft.Scenes!=null && draft.Cast!=null &&
        draft.Cast.All(c=>c?.Id!=null && c.Name!=null && c.Aliases!=null && !c.Aliases.Contains(null!)) &&
        draft.Cast.DistinctBy(c=>c.Id).Count()==draft.Cast.Count;

    private static bool Text(string? words) => words is { Length:>=12 and <=320 } &&
        words==words.Trim() && words.Any(char.IsLetter) && !words.Any(char.IsControl);

    private static bool Grounded(string area,string actor,string first,string last,string interpretation,string alternative) =>
        Text(interpretation) && Text(alternative) && StudioSource.Key(interpretation)!=StudioSource.Key(alternative) &&
        StudioSource.Key(first)!=StudioSource.Key(last) &&
        (area is not ("psychology" or "relationships") || Named(first,actor) && Named(last,actor)) &&
        EditorialEvidenceChecks.HasSourceFigures(interpretation+" "+alternative,first,last);

    // A reviewer can agree with the surrounding scene while selecting a
    // fragment that omits an essential name. Only the two chosen phrases
    // survive in the finding. Do not silently use discarded context as proof.
    internal static bool NamesCited(string first,string last,params string[] claims)
    {
        foreach (var claim in claims)
        foreach (System.Text.RegularExpressions.Match term in NamedPhrase().Matches(claim))
            if (!BookProjectImporter.ContainsPhrase(first,term.Value) &&
                !BookProjectImporter.ContainsPhrase(last,term.Value)) return false;
        return true;
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"\b\p{Lu}[\p{L}’'-]+(?: +\p{Lu}[\p{L}’'-]+){1,3}\b",
        System.Text.RegularExpressions.RegexOptions.CultureInvariant,100)]
    private static partial System.Text.RegularExpressions.Regex NamedPhrase();

    internal static bool Valid(StudioDraft draft,ImportedBook source)
    {
        if (draft.Specialists is not {} study) return true;
        if (!Ready(draft,source) || study.Version is not (1 or Version) || study.Disciplines!=null || study.SourceHash!=source.Sha256 ||
            study.Readings<1 || study.Readings>(study.Version==1 ? 4 : Areas.Count) ||
            study.Findings==null || study.Findings.Count>study.Readings ||
            study.Findings.Any(f=>f==null || f.Assessment!=null || !Areas.Take(study.Version==1 ? 4 : Areas.Count).Any(a=>a.Id==f.Area) ||
                study.Version==1 && (f.SourceOnly || f.Supplemented) || f.Viewpoint==null) ||
            study.Findings.DistinctBy(f=>f.Area).Count()!=study.Findings.Count ||
            study.Recoveries!=study.Findings.Count(f=>f.Recovered) ||
            study.Disputes!=study.Findings.Count(f=>f.Disputed) ||
            !AssignmentsValid(study,source) ||
            study.Fingerprint!=ManuscriptCast.Hash(study with {Fingerprint=""})) return false;
        if (study.Findings is {Count:0}) return true;
        var required=study.Findings.Where(f=>!f.SourceOnly)
            .SelectMany(f=>new[]{(f.Viewpoint,f.EarlierOrder),(f.Viewpoint,f.Order)}).ToHashSet();
        var index=new SceneEvidenceIndex(source);
        var rows=LiteraryDirection.RouteEvidence(draft,source,index,required,default)
            .ToDictionary(r=>(r.Actor,r.Moment.Order),r=>r.Moment);
        var people=new Participants(draft,source);
        foreach (var f in study.Findings)
        {
            if (!FindingValid(f,study.Version)) return false;
            if (f.SourceOnly)
            {
                if (!people.SourcePair(f,index)) return false;
                continue;
            }
            if (!rows.TryGetValue((f.Viewpoint,f.EarlierOrder),out var first) ||
                !rows.TryGetValue((f.Viewpoint,f.Order),out var last) ||
                first.Chapter!=f.EarlierChapter || last.Chapter!=f.Chapter ||
                LiteraryDirection.CommonLabel(first,last) is not {} name ||
                !Cites(f.Earlier,first) || !Cites(f.Later,last) ||
                !Grounded(f.Area,name,f.Earlier.Quote,f.Later.Quote,f.Interpretation,f.Alternative) ||
                f.Area=="relationships" && f.Participant==null ||
                f.Participant!=null && f.Area is not ("relationships" or "psychology") ||
                f.Participant!=null && !people.Common(f.Viewpoint,first,last).Any(p=>p.Id==f.Participant &&
                    Exchange(first,f.Earlier.Quote,name,p.Name) && Exchange(last,f.Later.Quote,name,p.Name))) return false;
        }
        return true;
    }

    private static bool DetailsCited(bool theme,string first,string last,string reading,string alternate,string reason) =>
        NamesCited(first,last,reading,alternate,reason) &&
        (!theme || EditorialEvidenceChecks.HasSourceFigures(reason,first,last));

    private static bool FindingValid(SpecialistFinding f,int version) =>
        f.Earlier?.Quote!=null && f.Later?.Quote!=null && Text(f.Interpretation) && Text(f.Alternative) &&
        Text(f.Reason) && (version<2 || f.Decision!="supported" ||
            DetailsCited(version>=3,f.Earlier.Quote,f.Later.Quote,f.Interpretation,f.Alternative,f.Reason)) &&
        f.Decision is "supported" or "ambiguous" or "withheld" && f.Disputed==(f.Resolution!=null) &&
        f.Resolution is null or "primary" or "alternative" or "unresolved" &&
        (f.Resolution!="unresolved" || f.Decision=="ambiguous") &&
        (f.Resolution is not ("primary" or "alternative") || f.Decision=="supported") &&
        (f.Tendency==null || f.CanGuidePlay && f.Participant!=null && ResponsePolicy.ValidAim(f.Tendency));

    private static bool Cites(StudioEvidence citation,LiteraryDirection.RouteMoment moment) =>
        citation is { Quote.Length:>=8 and <=480 } && citation.ParagraphId==moment.Evidence.ParagraphId &&
        LiteraryCue.Anchored(moment.Evidence.Quote,citation.Quote) &&
        (citation==moment.Evidence || PassageIndex.Phrases(moment.Evidence.Quote).Contains(citation.Quote));

    private static bool Named(string text,string name)=>text.Contains(name,StringComparison.Ordinal) &&
        BookProjectImporter.ContainsPhrase(text,name);
}
