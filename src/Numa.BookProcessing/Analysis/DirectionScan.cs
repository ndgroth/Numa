using Numa.Core;

namespace Numa.BookStudio;

// Private editorial coverage. An absent dimension is a question for the
// editor, never a diagnosis or evidence of what a character knows.
public sealed record DirectionScan(int Chapters,int ObservedChapters,int RecurringRoles,
    IReadOnlyList<DirectionRole> Roles,IReadOnlyList<DirectionTarget> Targets,IReadOnlyList<DirectionGap> Gaps);
public sealed record DirectionRole(string ActorId,string Name,int Appearances,
    IReadOnlyList<string> Supported,IReadOnlyList<string> Missing);
public sealed record DirectionTarget(string ActorId,string Name,string Area,int Chapter,int Order,
    StudioEvidence Evidence,int EarlierChapter,int EarlierOrder,StudioEvidence Earlier);
public sealed record DirectionGap(int Chapter,StudioEvidence Evidence,string Reason);

internal static partial class LiteraryDirection
{
    private static readonly string[] ScanDimensions=["desire","fear","boundary","intention","conflict"];
    private const int ScanTargetLimit=8;
    private const int ScanRoleLimit=256;
    internal sealed record RouteMoment(int Chapter,int Order,StudioEvidence Evidence,string[] Names,string Key,string? Identity);

    internal static DirectionScan Scan(StudioDraft draft,ImportedBook source,CancellationToken token=default,
        IReadOnlyList<string>? priorities=null)
    {
        token.ThrowIfCancellationRequested();
        if (!ReadyForScan(draft,source)) return new(0,0,0,[],[],[]);
        var index=new SceneEvidenceIndex(source);
        var observed=new HashSet<int>();
        var pivotal=new HashSet<string>(StringComparer.Ordinal);
        var pressures=new HashSet<string>(StringComparer.Ordinal);
        foreach (var observation in draft.Literary?.Observations ?? [])
        {
            token.ThrowIfCancellationRequested();
            if (observation is not {Basis:"source",Evidence:{ParagraphId:not null,Quote.Length:>0} citation} ||
                !index.Locate(citation,observation.Chapter,out var paragraph,out _) ||
                !LiteraryCue.Anchored(paragraph.Text,citation.Quote)) continue;
            observed.Add(observation.Chapter);
            if (observation.Importance==3 || observation.Kind is "choice" or "clue" or "revelation" or "promise")
                pivotal.Add(citation.ParagraphId);
            if (observation.Kind is "belief" or "motive" or "relationship" or "constraint")
                pressures.Add(citation.ParagraphId);
        }

        if (draft.Literary?.Connections is {} links && NarrativeConnections.Valid(links,source))
            foreach (var finding in links.Findings.Where(f=>f.Decision!="withheld"))
            {
                var selected=finding.Decision=="supported" && finding.Kind is "cause" or "contribution" ? pivotal : pressures;
                selected.Add(finding.Earlier.ParagraphId);
                selected.Add(finding.Later.ParagraphId);
            }
        bool usable=CharacterStudies.Problems(draft,source).Count==0;
        var routes=RouteEvidence(draft,source,index,null,token).ToLookup(r=>r.Actor,r=>r.Moment);
        var roles=new List<DirectionRole>();
        foreach (var person in draft.Cast)
        {
            token.ThrowIfCancellationRequested();
            if (!routes.Contains(person.Id)) continue;
            var moments=routes[person.Id].ToArray();
            var dimensions=new HashSet<string>(StringComparer.Ordinal);
            if (usable)
                foreach (var finding in CharacterStudies.UsableFindings(person.Study))
                {
                    if (finding.Basis is not ("source" or "inference") ||
                        !index.Locate(finding.Evidence,finding.Chapter,out _,out _)) continue;
                    dimensions.Add(finding.Aspect);
                    pressures.Add(finding.Evidence.ParagraphId);
                }
            roles.Add(new(person.Id,person.Name,moments.DistinctBy(m=>m.Chapter).Count(),
                ScanDimensions.Where(dimensions.Contains).ToArray(),ScanDimensions.Where(d=>!dimensions.Contains(d)).ToArray()));
        }
        var snapshot=roles.OrderByDescending(r=>r.Appearances>1).ThenByDescending(r=>r.Missing.Count)
            .ThenByDescending(r=>r.Appearances).ThenBy(r=>r.ActorId,StringComparer.Ordinal).Take(ScanRoleLimit).ToArray();
        var choices=new HashSet<(string,int)>();
        if (priorities?.Any(p=>p is "Character depth" or "Reader agency" or "Continuity")==true)
            foreach (var scene in draft.Scenes)
            {
                token.ThrowIfCancellationRequested();
                if (scene is {Choices.Count:>=2} && scene.Choices.Count(c=>c!=null &&
                    ConsequenceEditing.Eligible(scene,c))>=2) choices.Add((scene.Viewpoint,scene.Order));
            }
        var targets=ChooseComparisons(snapshot,routes,observed,pivotal,pressures,token,priorities??[],choices);
        var gaps=new List<DirectionGap>();
        foreach (var chapter in StudioSource.Sample(source.Chapters.Where(c=>!observed.Contains(c.Number)).ToArray(),24))
        {
            token.ThrowIfCancellationRequested();
            if (chapter.Paragraphs.FirstOrDefault(p=>!string.IsNullOrWhiteSpace(p.Text)) is not {} p) continue;
            int length=Math.Min(p.Text.Length,240);
            if (char.IsHighSurrogate(p.Text[length-1])) length--;
            gaps.Add(new(chapter.Number,new(p.Id,p.Text[..length]),"No direct observation was retained for this section."));
        }
        return new(source.Chapters.Count,observed.Count,roles.Count(r=>r.Appearances>1),snapshot,targets,gaps);
    }

    private static bool ReadyForScan(StudioDraft draft,ImportedBook source) =>
        draft.IncludesCompleteSource && draft.Cast!=null && draft.Scenes!=null &&
        (draft.Literary==null || draft.Literary.SourceHash==source.Sha256) &&
        draft.Cast.All(c=>c?.Id!=null && c.Name!=null && c.Aliases!=null && !c.Aliases.Contains(null!)) &&
        draft.Cast.DistinctBy(c=>c.Id).Count()==draft.Cast.Count;

    // Rebind only the selected scene pairs. No global selection, provider,
    // character interpretation or adapted prose is needed to verify a citation.
    internal static bool CurrentTargets(StudioDraft draft,ImportedBook source,IReadOnlyList<DirectionTarget> targets)
    {
        if (!ReadyForScan(draft,source) || targets is not {Count:<=ScanTargetLimit} ||
            targets.Any(t=>t is not {ActorId:not null,Name:not null,Earlier:not null,Evidence:not null,
                Area:"character" or "narrative" or "consistency"})) return false;
        if (targets.Count==0) return true;
        var required=targets.SelectMany(t=>new[]{(t.ActorId,t.EarlierOrder),(t.ActorId,t.Order)}).ToHashSet();
        var rows=RouteEvidence(draft,source,new(source),required,default)
            .ToDictionary(r=>(r.Actor,r.Moment.Order),r=>r.Moment);
        var pairs=new HashSet<(string,string)>();
        return targets.All(t=>rows.TryGetValue((t.ActorId,t.EarlierOrder),out var first) &&
            rows.TryGetValue((t.ActorId,t.Order),out var last) && t.EarlierChapter==first.Chapter &&
            t.Chapter==last.Chapter && t.Earlier==first.Evidence && t.Evidence==last.Evidence &&
            CommonLabel(first,last)==t.Name && pairs.Add((first.Key,last.Key)));
    }

    internal static string? CommonLabel(RouteMoment first,RouteMoment last) =>
        first.Chapter<last.Chapter && first.Order<last.Order && first.Identity==last.Identity &&
        first.Key!=last.Key && first.Evidence.ParagraphId!=last.Evidence.ParagraphId
            ? first.Names.FirstOrDefault(name=>last.Names.Contains(name,StringComparer.Ordinal)) : null;

    internal static IEnumerable<(string Actor,RouteMoment Moment)> RouteEvidence(StudioDraft draft,
        ImportedBook source,SceneEvidenceIndex index,IReadOnlySet<(string,int)>? required,CancellationToken token)
    {
        var cast=draft.Cast.Where(c=>c.Id!=FullBookCompiler.BaselineId).ToDictionary(c=>c.Id);
        var names=ManuscriptCast.UniqueNames(cast.Values);
        var people=new ParticipationImport(draft,source);
        var unique=new HashSet<(string,int)>();
        var conflicts=new HashSet<(string,int)>();
        foreach (var scene in draft.Scenes)
        {
            token.ThrowIfCancellationRequested();
            if (scene==null || required?.Contains((scene.Viewpoint,scene.Order))==false) continue;
            if (!unique.Add((scene.Viewpoint,scene.Order))) conflicts.Add((scene.Viewpoint,scene.Order));
        }
        foreach (var scene in draft.Scenes)
        {
            token.ThrowIfCancellationRequested();
            if (scene?.Viewpoint==null || required?.Contains((scene.Viewpoint,scene.Order))==false ||
                conflicts.Contains((scene.Viewpoint,scene.Order)) || !cast.TryGetValue(scene.Viewpoint,out var actor) ||
                !people.Resolved(scene.Chapter,scene.Viewpoint) || scene.ReviewFindings is not {Count:0} ||
                scene.Passage==null || scene.Evidence?.FirstOrDefault() is not {ParagraphId:not null,Quote.Length:>=8 and <=480} cue ||
                !scene.Passage.Contains(cue.Quote,StringComparison.Ordinal) ||
                !index.Locate(cue,scene.Chapter,out var paragraph,out int end)) continue;

            int start=end-cue.Quote.Length;
            var text=scene.Passage.Length<=480 && scene.Passage.StartsWith(cue.Quote,StringComparison.Ordinal) &&
                paragraph.Text.AsSpan(start).StartsWith(scene.Passage,StringComparison.Ordinal)
                ? scene.Passage : cue.Quote;
            if (text.Any(char.IsControl) || text!=text.Trim() ||
                paragraph.Text.IndexOf(text,start+1,StringComparison.Ordinal)>=0 ||
                scene.Passage.IndexOf(text,StringComparison.Ordinal)!=scene.Passage.LastIndexOf(text,StringComparison.Ordinal) ||
                ParticipationImport.Nonlocal(text))
                continue;
            var narration=SceneEvidenceIndex.Narration(paragraph.Text,start,start+text.Length);
            var speakers=people.Speakers.At(scene.Chapter);
            // A line tagged with this speaker is evidence of their words.
            // A name inside another person's speech cannot create a route.
            if (narration!=text && (SpeechAttribution.QuotationRanges(text).Take(2).ToArray() is not [var quote] ||
                speakers.Attributed(text) is not [var tag] || tag.CharacterId!=actor.Id ||
                tag.Start!=quote.Start.Value || tag.Length!=quote.End.Value-tag.Start ||
                !narration.AsSpan(0,tag.Start).SequenceEqual(text.AsSpan(0,tag.Start)) ||
                !narration.AsSpan(quote.End.Value).SequenceEqual(text.AsSpan(quote.End.Value)))) continue;
            var labels=actor.Aliases.Prepend(actor.Name).Where(name=>StudioSource.Short(name,120) &&
                narration.Contains(name,StringComparison.Ordinal) && BookProjectImporter.ContainsPhrase(narration,name) &&
                names.GetValueOrDefault(StudioSource.Key(name))?.Id==actor.Id &&
                speakers.Identify(name)==actor.Id)
                .Distinct(StringComparer.Ordinal).Take(8).ToArray();
            if (labels.Length==0) continue;
            // Do not spend a review on the same line with a different
            // counter, punctuation mark, capitalization or spacing.
            var key=string.Join(' ',StudioSource.Key(text).Split(' ').Where(w=>w.Any(char.IsLetter)));
            yield return (actor.Id,new(scene.Chapter,scene.Order,new(cue.ParagraphId,text),labels,key,
                draft.CastIdentities?.ActorFor(actor.Id,scene.Chapter)));
        }
    }
}
