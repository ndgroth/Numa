using Numa.Core;

namespace Numa.BookStudio;

internal static partial class LiterarySpecialists
{
    // First-person narration and two named people in prose warrant inspection
    // even when there is no playable encounter. They cannot establish a cast
    // identity, a conversation, a witness or an opportunity for the reader.
    private const string Narrator="First-person narration";

    private sealed partial class Participants
    {
        internal Contact? Resolve(string name) =>
            names.GetValueOrDefault(StudioSource.Key(name)) is {} role && name==role.Name
                ? new(role.Id,name) : null;

        internal bool Pair(Contact actor,Contact other,int first,int last)
        {
            bool Stable(Contact person) => people.Speakers.At(first).Identify(person.Name)==person.Id &&
                people.Speakers.At(last).Identify(person.Name)==person.Id &&
                draft.CastIdentities?.ActorFor(person.Id,first)==draft.CastIdentities?.ActorFor(person.Id,last);
            return people.DistinctPeople(first,actor.Id,other.Id) && people.DistinctPeople(last,actor.Id,other.Id) &&
                Stable(actor) && Stable(other);
        }

        internal bool SourcePair(SpecialistFinding f,SceneEvidenceIndex index)
        {
            if (f.EarlierChapter>=f.Chapter || f.EarlierOrder!=f.EarlierChapter || f.Order!=f.Chapter ||
                !ExactSentence(index,f.EarlierChapter,f.Earlier) || !ExactSentence(index,f.Chapter,f.Later)) return false;
            string first=f.Earlier.Quote,last=f.Later.Quote;
            if (f.Viewpoint==FullBookCompiler.BaselineId)
                return draft.Cast.Any(p=>p.Id==f.Viewpoint) && f.Participant==null &&
                    f.Area is "literary" or "world" or "continuity" or "structure" or "causality" &&
                    FirstPerson(first) && FirstPerson(last) &&
                    Grounded(f.Area,Narrator,first,last,f.Interpretation,f.Alternative);
            return f.Area=="relationships" && f.Participant!=null &&
                cast.TryGetValue(f.Viewpoint,out var actor) && cast.TryGetValue(f.Participant,out var other) &&
                Resolve(actor.Name) is {} a && Resolve(other.Name) is {} b && Pair(a,b,f.EarlierChapter,f.Chapter) &&
                !ParticipationImport.Nonlocal(first) && !ParticipationImport.Nonlocal(last) &&
                Named(first,b.Name) && Named(last,b.Name) &&
                Grounded(f.Area,a.Name,first,last,f.Interpretation,f.Alternative);
        }
    }

    private static bool FirstPerson(string text) => Named(text,"I") || Named(text,"Je") || Named(text,"je");

    private static bool ExactSentence(SceneEvidenceIndex index,int chapter,StudioEvidence evidence) =>
        evidence is {ParagraphId:not null,Quote.Length:>=8 and <=240} &&
        index.Locate(evidence,chapter,out var p,out int end) &&
        p.Text.Length<=4096 && LiteraryCue.Anchored(p.Text,evidence.Quote) &&
        SceneEvidenceIndex.Narration(p.Text,end-evidence.Quote.Length,end)==evidence.Quote &&
        FullBookCompiler.Sentences(p.Text).Contains(evidence.Quote);

    private static LiteraryDirection.RouteMoment SourceMoment(int chapter,string label,StudioEvidence evidence) =>
        new(chapter,chapter,evidence,[label],StudioSource.Key(evidence.Quote),null);

    // Select complete sentences before sampling. The display sample can
    // have only reported dialogue or names in separate sentences.
    private static Focus? Relationship(StudioDraft draft,ImportedBook source,SceneEvidenceIndex index,
        Participants people,CancellationToken token)
    {
        var records=new Dictionary<(Contact First,Contact Second),(LiteraryDirection.RouteMoment Opening,
            LiteraryDirection.RouteMoment Latest,int Count)>();
        foreach (var (chapter,paragraph,names) in CastNetwork.CoMentions(draft,source,token))
        foreach (var line in FullBookCompiler.Sentences(paragraph.Text))
        {
            if (line.Length is <8 or >240 || ParticipationImport.Nonlocal(line)) continue;
            var contacts=names.Where(name=>Named(line,name)).Select(people.Resolve).OfType<Contact>().ToArray();
            if (contacts is not [var a,var b]) continue;
            var evidence=new StudioEvidence(paragraph.Id,line);
            if (!ExactSentence(index,chapter,evidence) || !people.Pair(a,b,chapter,chapter)) continue;
            var current=SourceMoment(chapter,a.Name,evidence);
            if (records.TryGetValue((a,b),out var prior))
            {
                if (prior.Latest.Chapter!=chapter && current.Key!=prior.Opening.Key)
                    records[(a,b)]=(prior.Opening,current,prior.Count+1);
            }
            else if (records.Count<512) records.Add((a,b),(current,current,1));
        }
        foreach (var ((a,b),(first,last,_)) in records.Where(p=>p.Value.Count>1)
            .OrderByDescending(p=>p.Value.Count).ThenByDescending(p=>p.Value.Latest.Chapter-p.Value.Opening.Chapter))
        {
            if (LiteraryDirection.CommonLabel(first,last)==null || !people.Pair(a,b,first.Chapter,last.Chapter)) continue;
            return new("relationships",a.Id,a.Name,b,first,last,[first.Evidence.Quote],[last.Evidence.Quote],true);
        }
        return null;
    }

    private static void SourceCandidates(StudioDraft draft,ImportedBook source,SceneEvidenceIndex index,
        Participants people,List<(Focus Focus,int Rank)> candidates,CancellationToken token)
    {
        if (source.Chapters.Count<2) return;
        if (!candidates.Any(c=>c.Focus.Area=="relationships") && draft.Cast.Count>=3 &&
            Relationship(draft,source,index,people,token) is {} comparison)
            candidates.Add((comparison,1));
        if (!draft.Cast.Any(p=>p.Id==FullBookCompiler.BaselineId)) return;
        var firstPerson=new List<LiteraryDirection.RouteMoment>();
        foreach (var chapter in source.Chapters)
        {
            token.ThrowIfCancellationRequested();
            StudioEvidence? best=null;
            foreach (var p in chapter.Paragraphs)
            {
                if (p.Text.Length>4096 || !FirstPerson(p.Text)) continue;
                foreach (var line in FullBookCompiler.Sentences(p.Text))
                {
                    if (line.Length is <24 or >120 || line.Length<=(best?.Quote.Length??0) || !FirstPerson(line)) continue;
                    var evidence=new StudioEvidence(p.Id,line);
                    if (ExactSentence(index,chapter.Number,evidence)) best=evidence;
                }
            }
            if (best!=null) firstPerson.Add(SourceMoment(chapter.Number,Narrator,best));
        }
        var sample=StudioSource.Sample(firstPerson,16);
        for (int i=0;i<sample.Length-1;i++)
        for (int j=i+1;j<sample.Length;j++)
        {
            var first=sample[i];
            var last=sample[j];
            if (LiteraryDirection.CommonLabel(first,last)==null) continue;
            int shared=first.Key.Split(' ').Intersect(last.Key.Split(' ')).Count(w=>w.Length>=5);
            foreach (var area in new[]{"literary","world","continuity","structure","causality"})
            {
                int rank=(j-i)*4/(sample.Length-1)+Math.Min(6,shared*2)+(area=="literary" ? 6 : 0);
                candidates.Add((new(area,FullBookCompiler.BaselineId,Narrator,null,first,last,
                    [first.Evidence.Quote],[last.Evidence.Quote],true),rank));
            }
        }
    }
}
