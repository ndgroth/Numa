using System.Text.Json;
using System.Text.Json.Serialization;
using Numa.Core;

namespace Numa.BookStudio;

// Private editorial hypotheses tied to the exact words of one published
// choice and passage. The critic's alternative never enters the scene.
internal sealed record ThemeAnnotation(int Chapter,InterpretationSite Site,string OutcomeCue,
    string Focus,string Reading,string Alternative,string Question)
{
    public ProposedReturn? Revisit { get; init; }
    public IReadOnlyList<ProposedTreatment> Treatments { get; init; }=[];
    public InteriorMoment? Interior { get; init; }
    public ProposedExpectation? Expectation { get; init; }
    public ProposedSubtext? Subtext { get; init; }
    public ProposedAttention? Attention { get; init; }
    public ProposedAdaptation? Adaptation { get; init; }
    public ProposedExchange? Exchange { get; init; }
    internal LiteraryTreatment Bind(ProposedTreatment row)=>new(row.Kind,row.Level,OutcomeCue,row.Paragraph)
        {AfterAction=Site.ActionId};
    internal bool Valid(BookEdition book) =>
        Chapter>0 && Site!=null && Site.Valid(book) && book.FindScene(Site.SceneId) is {} scene &&
        Chapter==scene.Chapter && StudioSource.Short(OutcomeCue,220) && OutcomeCue.Length>=6 &&
        Exchange?.Valid(scene)!=false &&
        Exchange?.FollowThrough?.Valid(book,scene)!=false &&
        (Exchange?.FollowThrough is not {} plan || Exchange.Address is not {} address ||
            address.Withheld!=null && address.Bind().Permits(plan.Attempt) && address.Bind().Permits(plan.Summons)) &&
        (Exchange?.Capability==null || Exchange.Capability.Bind(book,scene,Exchange)!=null) &&
        (Exchange?.Address==null || Exchange.Address.Valid(book,scene,
            Exchange.Rule() with {Appraisal=Exchange.Capability?.Bind(book,scene,Exchange)})) &&
        (Interior==null || Interior.EarlierSceneId==null && Interior.Expectation==null && Interior.Purpose==null &&
            Interior.Suspicion==null && Interior.Attention==null && Interior.Perception==null && Interior.Adaptation==null &&
            Interior.Cue==Site.Quote &&
            Interior.Kind is "imagined" or "rehearsed" or "witnessed" &&
            StudioSource.Short(Interior.Thought,900) && StudioSource.Short(Interior.Hope,240) &&
            StudioSource.Short(Interior.Fear,240) && Interior.Hope!=Interior.Fear &&
            (Interior.Desire==null || StudioSource.Short(Interior.Desire,240))) &&
        scene.Actions.Any(a=>a.Id==Site.ActionId && a.Passage.Contains(OutcomeCue,StringComparison.Ordinal)) &&
        Treatments is {Count:<=12} && Treatments.All(t=>t!=null && Bind(t).ValidOutcome(scene)) &&
        Treatments.DistinctBy(t=>(t.Kind,t.Level)).Count()==Treatments.Count &&
        Treatments.DistinctBy(t=>t.Paragraph).Count()==Treatments.Count &&
        StudioSource.Short(Focus,80) && StudioSource.Short(Reading,600) && StudioSource.Short(Alternative,600) &&
        StudioSource.Short(Question,420) && Reading!=Alternative &&
        (Revisit==null || Revisit.Earlier is {} first && first.Valid(book) &&
            book.FindScene(first.SceneId) is {} prior && prior.Chapter<Chapter &&
            prior.ViewpointId==scene.ViewpointId && prior.HistoryScope==scene.HistoryScope &&
            NarrativeReturn.ValidReflection(Revisit.Reflection,Revisit.Techniques));
}

internal sealed record ProposedReturn(InterpretationSite Earlier,string Reflection,IReadOnlyDictionary<string,string> Techniques);
internal sealed record ProposedTreatment(string Kind,int Level,string Paragraph);
internal sealed record ProposedSubtext(int EarlierChapter,string Surface,string Purpose,string Alternative,
    string Observer,string Observable,string Suspicion,string Adjustment)
{
    public ProposedPerception? Perception { get; init; }
    internal bool Valid(BookEdition book,ThemeAnnotation target,IReadOnlyList<ThemeAnnotation> readings) =>
        EarlierChapter>0 && EarlierChapter<target.Chapter &&
        Perception?.Valid(book,target)!=false &&
        StudioSource.Short(Observer,120) && Observer.Trim()==Observer && !Observer.Any(char.IsControl) &&
        new[]{Surface,Purpose,Alternative,Observable,Suspicion,Adjustment}.All(s=>
            s is {Length:>=6 and <=360} && s.Trim()==s && !s.Any(char.IsControl)) &&
        new[]{Surface,Purpose,Alternative}.Distinct(StringComparer.OrdinalIgnoreCase).Count()==3 &&
        Suspicion!=Observable && readings.Where(r=>r.Chapter==EarlierChapter).Take(2).ToArray() is [var prior] &&
        book.FindScene(prior.Site.SceneId) is {} first && book.FindScene(target.Site.SceneId) is {} last &&
        first.ViewpointId==last.ViewpointId && first.HistoryScope==last.HistoryScope;
}

internal sealed record ProposedSignal(int Chapter,string Effect,string Meaning);
internal sealed record ProposedExpectation(string Question,string Hope,string Fear,IReadOnlyList<ProposedSignal> Signals,
    string Interpretation,string Alternative)
{
    internal PersonalExpectation Bind(ThemeAnnotation target,IReadOnlyList<ThemeAnnotation> readings)
    {
        static bool Line(string? s,int max=220)=>s is {Length:>=6} && s.Length<=max && s.Trim()==s && !s.Any(char.IsControl);
        if (Signals is not {Count:>=2 and <=6} || !Line(Question) || !Line(Hope) || !Line(Fear) ||
            Hope==Fear || !Line(Interpretation,420) || !Line(Alternative,420) || Interpretation==Alternative)
            throw new InvalidDataException($"Check the competing expectations in chapter {target.Chapter}.");
        var entries=new List<PersonalSignal>();
        foreach (var signal in Signals)
        {
            if (signal==null || signal.Chapter>=target.Chapter ||
                readings.Where(r=>r.Chapter==signal.Chapter).Take(2).ToArray() is not [var prior])
                throw new InvalidDataException($"Each expectation in chapter {target.Chapter} needs an unambiguous earlier reading.");
            entries.Add(new(prior.Site.SceneId,prior.Site.ActionId,prior.OutcomeCue,signal.Effect,signal.Meaning));
        }
        return new(entries);
    }
}

internal sealed record ChapterThemeRegister(int Version,string BookId,string Edition,string ManuscriptSha256,
    IReadOnlyList<ThemeAnnotation> Readings)
{
    public IReadOnlyList<VoiceProposal> Voices { get; init; }=[];
    internal static async Task<IReadOnlyList<ThemeAnnotation>> LoadAsync(string directory,string name,BookEdition book,
        string manuscript,CancellationToken token) =>
        (await LoadStudyAsync(directory,name,book,manuscript,token)).Readings;

    internal static async Task<ChapterThemeRegister> LoadStudyAsync(string directory,string name,BookEdition book,
        string manuscript,CancellationToken token)
    {
        if (name.Length is 0 or >120 || !name.EndsWith(".json",StringComparison.Ordinal) ||
            name.Any(c=>!char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_' or '.')) || name.StartsWith('.'))
            throw new InvalidDataException("Choose a chapter register beside the rehearsal.");
        var file=Path.Combine(directory,name);
        if (!File.Exists(file) || (File.GetAttributes(file)&FileAttributes.ReparsePoint)!=0)
            throw new InvalidDataException("A linked chapter register is unavailable.");
        await using var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read,4096,true);
        if (stream.Length>4*1024*1024) throw new InvalidDataException("A chapter register can use up to 4 MiB.");
        var study=await JsonSerializer.DeserializeAsync<ChapterThemeRegister>(stream,new JsonSerializerOptions(StudioWorkspace.Json)
            { UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,AllowDuplicateProperties=false },token);
        if (study is not {Version:1,Readings.Count:>0 and <=5000} || study.BookId!=book.Id || study.Edition!=book.Edition ||
            !string.Equals(study.ManuscriptSha256,manuscript,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The chapter register must identify this publication and manuscript.");
        var decisions=new HashSet<(string,string)>();
        foreach (var (index,row) in study.Readings.Index())
        {
            token.ThrowIfCancellationRequested();
            if (row==null || !row.Valid(book) || !decisions.Add((row.Site.SceneId,row.Site.ActionId)))
                throw new InvalidDataException($"Check the chapter and choice evidence at entry {index+1}.");
        }
        var count=0;
        foreach (var row in study.Readings.Where(r=>r.Expectation!=null))
        {
            token.ThrowIfCancellationRequested();
            if (++count>128 || !row.Expectation!.Bind(row,study.Readings).Valid(book,book.FindScene(row.Site.SceneId)!))
                throw new InvalidDataException($"Check the route, order and outcome evidence for the expectation in chapter {row.Chapter} (limit 128).");
        }
        count=0;
        foreach (var row in study.Readings.Where(r=>r.Subtext!=null))
        {
            token.ThrowIfCancellationRequested();
            if (++count>128 || !row.Subtext!.Valid(book,row,study.Readings))
                throw new InvalidDataException($"Check the earlier decision, observer and competing purposes for chapter {row.Chapter} (limit 128).");
        }
        count=0;
        foreach (var row in study.Readings.Where(r=>r.Attention!=null))
        {
            token.ThrowIfCancellationRequested();
            if (++count>128 || !row.Attention!.Valid(book,row,study.Readings))
                throw new InvalidDataException($"Check the sensory evidence and earlier decision for chapter {row.Chapter} (limit 128).");
        }
        count=0;
        foreach (var row in study.Readings.Where(r=>r.Adaptation!=null))
        {
            token.ThrowIfCancellationRequested();
            if (++count>128 || row.Adaptation!.Bind(book,row,study.Readings)==null)
                throw new InvalidDataException($"Check the earlier experiences and the routine in chapter {row.Chapter} (limit 128).");
        }
        if (study.Voices is not {Count:<=64} || study.Voices.Any(v=>v==null || !v.Valid(book)) ||
            study.Voices.DistinctBy(v=>(v.SourceScene,v.ActorId)).Count()!=study.Voices.Count)
            throw new InvalidDataException("Review the evidence, speaker, listener and vocabulary of each conversation period.");
        return study;
    }
}
