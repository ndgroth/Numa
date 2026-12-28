using Numa.Core;

namespace Numa.BookStudio;

internal static partial class GroupReview
{
    private static bool Ready(StudioDraft draft,ImportedBook source) =>
        draft.IncludesCompleteSource && source.Chapters.Count>=2 && draft.Cast is {Count:>=4} &&
        draft.Scenes!=null && (draft.Literary==null || draft.Literary.SourceHash==source.Sha256) &&
        draft.Cast.All(p=>p?.Id!=null && p.Name!=null && p.Aliases!=null && !p.Aliases.Contains(null!)) &&
        draft.Cast.DistinctBy(p=>p.Id).Count()==draft.Cast.Count &&
        draft.Cast.Count(p=>p.Id!=FullBookCompiler.BaselineId)>=4;

    private sealed class Attribution
    {
        private readonly ParticipationImport people;
        private readonly Dictionary<string,CastProfile> names;
        private readonly string[] labels;

        internal Attribution(StudioDraft draft,ImportedBook source)
        {
            people=new(draft,source);
            var cast=draft.Cast.Where(p=>p.Id!=FullBookCompiler.BaselineId).ToArray();
            names=ManuscriptCast.UniqueNames(cast);
            labels=cast.SelectMany(p=>p.Aliases.Prepend(p.Name)).Where(s=>Text(s,100))
                .Distinct(StringComparer.Ordinal).ToArray();
        }

        internal string? Resolve(int chapter,string label)
        {
            if (!Text(label,100) || !names.TryGetValue(StudioSource.Key(label),out var person) ||
                label!=person.Name && !person.Aliases.Contains(label) ||
                !people.Resolved(chapter,person.Id) ||
                people.Speakers.At(chapter).Identify(label)!=person.Id) return null;
            return person.Id;
        }

        internal string[] Names(Passage passage)=>labels.Where(n=>Named(passage.Evidence.Quote,n) &&
            Resolve(passage.Chapter,n)!=null).Take(24).ToArray();

        internal bool Distinct(GroupMember[] members,int earlier,int later) =>
            members.All(a=>members.Where(b=>b!=a).All(b=>
                people.DistinctPeople(earlier,a.RoleId,b.RoleId) &&
                people.DistinctPeople(later,a.RoleId,b.RoleId))) &&
            members.DistinctBy(m=>m.RoleId).Count()==4;
    }

    private static bool Text(string? text,int length) => text!=null && StudioSource.Short(text,length) &&
        text==text.Trim() && text.Any(char.IsLetter) && !text.Any(char.IsControl);

    private static bool Named(string text,string name) => text.Contains(name,StringComparison.Ordinal) &&
        BookProjectImporter.ContainsPhrase(text,name);

    // Select only exact visible narrative belonging to a role. Never send the
    // cast dossier, identity map, source-only context or the narrator route.
    private static IEnumerable<Passage> Passages(StudioDraft draft,ImportedBook source,
        CancellationToken token,IReadOnlySet<string>? required=null)
    {
        var roles=draft.Cast.Where(c=>c.Id!=FullBookCompiler.BaselineId).Select(c=>c.Id).ToHashSet();
        var index=new SceneEvidenceIndex(source);
        var seen=new HashSet<(string,int,int)>();
        foreach (var scene in draft.Scenes)
        {
            token.ThrowIfCancellationRequested();
            if (scene==null || !roles.Contains(scene.Viewpoint) || scene.Passage==null ||
                scene.ReviewFindings is not {Count:0} || scene.Evidence?.FirstOrDefault() is not {} cue ||
                cue.ParagraphId==null || required?.Contains(cue.ParagraphId)==false ||
                !Text(cue.Quote,ExcerptLimit) || !scene.Passage.Contains(cue.Quote,StringComparison.Ordinal) ||
                !index.Locate(cue,scene.Chapter,out var paragraph,out int end)) continue;
            int start=end-cue.Quote.Length;
            var text=scene.Passage.Length<=ExcerptLimit && scene.Passage.StartsWith(cue.Quote,StringComparison.Ordinal) &&
                paragraph.Text.AsSpan(start).StartsWith(scene.Passage,StringComparison.Ordinal)
                ? scene.Passage : cue.Quote;
            if (!seen.Add((cue.ParagraphId,start,text.Length)) ||
                paragraph.Text.IndexOf(text,start+1,StringComparison.Ordinal)>=0 ||
                text.Length<8 || !Text(text,ExcerptLimit) || ParticipationImport.Nonlocal(text) ||
                SceneEvidenceIndex.Narration(paragraph.Text,start,start+text.Length)!=text) continue;
            yield return new(scene.Chapter,paragraph.Index,start,new(cue.ParagraphId,text));
        }
    }

    private static Passage[] Select(StudioDraft draft,ImportedBook source,CastNetworkReport network,CancellationToken token)
    {
        var groups=network.Groups.SelectMany(g=>g.Moments).Select(m=>m.Evidence.ParagraphId).ToHashSet();
        var gaps=network.Priorities.Select(p=>p.Evidence.ParagraphId).ToHashSet();
        var repeated=network.People.Where(p=>p.Chapters>1).SelectMany(p=>p.Moments)
            .Select(m=>m.Evidence.ParagraphId).ToHashSet();
        int Weight(Passage p) => (groups.Contains(p.Evidence.ParagraphId) ? 4 : 0) +
            (gaps.Contains(p.Evidence.ParagraphId) ? 2 : 0)+(repeated.Contains(p.Evidence.ParagraphId) ? 1 : 0);
        var scenes=Passages(draft,source,token).GroupBy(p=>p.Evidence.ParagraphId)
            .Select(g=>g.MaxBy(p=>p.Evidence.Quote.Length)!).OrderBy(p=>p.Chapter).ThenBy(p=>p.Paragraph).ToArray();
        // Keep chronological coverage even when all prominent people meet in one chapter.
        var chapters=scenes.GroupBy(p=>p.Chapter).Select(g=>g.MaxBy(Weight)!).ToArray();
        return StudioSource.Sample(chapters,Limit/2).Concat(scenes.OrderByDescending(Weight))
            .Distinct().Take(Limit).OrderBy(p=>p.Chapter).ThenBy(p=>p.Paragraph).ToArray();
    }

    private static GroupStudy? Bind(ImportedBook source,Passage[] passages,Attribution attribution,Proposal idea)
    {
        if (idea is not { First:{ One:not null,Two:not null } first,Second:{ One:not null,Two:not null } second,
                Earlier.Quote:not null,Later.Quote:not null,Relation:"cooperate" or "compete",Interpretation.Length:>=12 } ||
            !Text(first.Name,100) || !Text(second.Name,100) || !Text(idea.Interpretation,320) ||
            StudioSource.Key(first.Name)==StudioSource.Key(second.Name) ||
            !Named(idea.Earlier.Quote,first.Name) || !Named(idea.Earlier.Quote,second.Name) ||
            !Named(idea.Later.Quote,first.Name) || !Named(idea.Later.Quote,second.Name) ||
            StudioSource.Key(idea.Earlier.Quote)==StudioSource.Key(idea.Later.Quote)) return null;

        Passage? Cite(int number,string quote)
        {
            if (number<1 || number>passages.Length || !Text(quote,240)) return null;
            var passage=passages[number-1];
            if (!LiteraryCue.Anchored(passage.Evidence.Quote,quote)) return null;
            return passage with { Start=passage.Start+passage.Evidence.Quote.IndexOf(quote,StringComparison.Ordinal),
                Evidence=new(passage.Evidence.ParagraphId,quote) };
        }
        if (Cite(idea.Earlier.Source,idea.Earlier.Quote) is not {} earlier ||
            Cite(idea.Later.Source,idea.Later.Quote) is not {} later || earlier.Chapter>=later.Chapter) return null;

        GroupMember? Assign(Party group,Party other,Member member)
        {
            if (Cite(member.Source,member.Quote) is not {} passage || passage.Chapter>earlier.Chapter ||
                attribution.Resolve(passage.Chapter,member.Name) is not {} role ||
                !Named(member.Quote,group.Name) || !Named(member.Quote,member.Name) ||
                Named(member.Quote,other.Name) || Named(group.Name,member.Name) ||
                passage.Chapter==earlier.Chapter && (passage.Paragraph>earlier.Paragraph ||
                    passage.Paragraph==earlier.Paragraph && passage.Start+member.Quote.Length>earlier.Start))
                return null;
            return new(role,member.Name,passage.Chapter,passage.Evidence);
        }
        if (Assign(first,second,first.One) is not {} a || Assign(first,second,first.Two) is not {} b ||
            Assign(second,first,second.One) is not {} c || Assign(second,first,second.Two) is not {} d ||
            !attribution.Distinct([a,b,c,d],earlier.Chapter,later.Chapter)) return null;
        var study=new GroupStudy(Version,source.Sha256,"",new(first.Name,[a,b]),new(second.Name,[c,d]),
            idea.Relation,idea.Interpretation,earlier.Chapter,earlier.Evidence,later.Chapter,later.Evidence);
        return study with {Fingerprint=ManuscriptCast.Hash(study)};
    }

    // Rebind just the citations used by this study. Do not rebuild the cast
    // network while validating the editorial view or compiling an edition.
    internal static bool Valid(StudioDraft draft,ImportedBook source)
    {
        if (draft.Groups is not {} study) return true;
        if (!Ready(draft,source) || study.Version!=Version || study.SourceHash!=source.Sha256 ||
            study is not {First.Members:[{Evidence.Quote:not null} a,{Evidence.Quote:not null} b],
                Second.Members:[{Evidence.Quote:not null} c,{Evidence.Quote:not null} d],
                Earlier.Quote:not null,Later.Quote:not null} ||
            study.Fingerprint!=ManuscriptCast.Hash(study with {Fingerprint=""})) return false;
        var required=new[]{a.Evidence,b.Evidence,c.Evidence,d.Evidence,study.Earlier,study.Later}
            .Select(e=>e.ParagraphId).ToHashSet();
        var sites=Passages(draft,source,default,required).Distinct().ToArray();
        int Number(int chapter,StudioEvidence evidence)=>1+Array.FindIndex(sites,p=>p.Chapter==chapter &&
            p.Evidence.ParagraphId==evidence.ParagraphId && LiteraryCue.Anchored(p.Evidence.Quote,evidence.Quote));
        Member From(GroupMember member)=>new(member.Name,Number(member.Chapter,member.Evidence),member.Evidence.Quote);
        var idea=new Proposal(new(study.First.Name,From(a),From(b)),new(study.Second.Name,From(c),From(d)),
            new(Number(study.EarlierChapter,study.Earlier),study.Earlier.Quote),
            new(Number(study.LaterChapter,study.Later),study.Later.Quote),study.Relation,study.Interpretation);
        return Bind(source,sites,new(draft,source),idea)?.Fingerprint==study.Fingerprint;
    }
}
