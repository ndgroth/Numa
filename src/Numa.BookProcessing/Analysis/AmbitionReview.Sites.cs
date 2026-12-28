using Numa.Core;

namespace Numa.BookStudio;

internal static partial class AmbitionReview
{
    private static bool Ready(StudioDraft draft,ImportedBook source) =>
        draft.IncludesCompleteSource && draft.Literary!=null && draft.Literary.SourceHash==source.Sha256 &&
        draft.Scenes!=null && draft.Cast!=null && draft.Setting?.ExcludedTerms!=null && draft.EventRules!=null &&
        draft.Cast.All(c=>c?.Id!=null && c.Name!=null && c.Aliases!=null && !c.Aliases.Contains(null!)) &&
        draft.Cast.DistinctBy(c=>c.Id).Count()==draft.Cast.Count &&
        draft.Scenes.All(s=>s?.Viewpoint!=null && s.Passage!=null && s.Present!=null && s.Participants!=null &&
            s.Evidence!=null && s.Choices!=null && !s.Evidence.Contains(null!) && !s.Choices.Contains(null!) &&
            s.Participants.All(p=>p?.Evidence!=null && !p.Evidence.Contains(null!)));

    private static Site[] Sites(StudioDraft draft,ImportedBook source,CancellationToken token,bool complete=true,
        bool select=false)
    {
        int maximum=Math.Min(SegmentLimit*Limit,InitiativeReview.AvailableEventRules(draft)/RulesPerPlan);
        if (maximum<=0) return [];
        var cast=draft.Cast.Where(p=>p.Id!=FullBookCompiler.BaselineId).ToDictionary(p=>p.Id);
        var names=ManuscriptCast.UniqueNames(cast.Values);
        var index=new SceneEvidenceIndex(source);
        var events=draft.EventRules.Select(r=>r.SiteSceneId)
            .Concat(draft.Calendar?.Routines.Select(r=>r.SceneId) ?? []).ToHashSet(StringComparer.Ordinal);
        var reserved=new HashSet<(string,int)>();
        foreach (var goal in draft.Initiatives?.Goals ?? [])
        {
            reserved.Add((goal.Viewpoint,goal.Order));
            foreach (var visit in goal.Revisits ?? []) reserved.Add((goal.Viewpoint,visit.Order));
        }
        foreach (var branch in draft.Histories?.Paths ?? []) reserved.Add((branch.Viewpoint,branch.OriginOrder));
        var busy=draft.EventRules.Select(r=>r.ActorId)
            .Concat(draft.Calendar?.Schedules?.Select(s=>s.ActorId) ?? []).ToHashSet(StringComparer.Ordinal);
        var approved=(draft.ApprovedConversations ?? []).Select(c=>c.Id).ToHashSet(StringComparer.Ordinal);
        var masked=draft.Scenes.SelectMany(s=>s.World?.Reality?.Rule.Identities ?? [])
            .Where(i=>i.Mode!="recognized").SelectMany(i=>new[]{ i.ObserverId,i.SubjectId })
            .ToHashSet(StringComparer.Ordinal);
        var priority=(draft.Literary!.WholeBook?.Findings ?? [])
            .Where(f=>f.Decision=="supported" && f.Category=="conflict")
            .Select(f=>f.Earlier.ParagraphId).ToHashSet(StringComparer.Ordinal);
        var candidates=new List<Site>();
        foreach (var group in draft.Scenes.Where(s=>cast.ContainsKey(s.Viewpoint)).GroupBy(s=>s.Viewpoint))
        {
            var route=group.OrderBy(s=>s.Order).ToArray();
            if (route.DistinctBy(s=>s.Order).Count()!=route.Length || masked.Contains(group.Key)) continue;
            bool Available(AdaptedScene s,int i) => !events.Contains(EditionCompiler.RouteSceneId(group.Key,i)) &&
                !reserved.Contains((group.Key,s.Order)) && s.InterventionAfter==null && s.InterventionQuote==null &&
                s.ReviewFindings is {Count:0} && s.Possessions is {Count:0} && s.LocationClaims is {Count:0} &&
                s.SituationChanges is not {Count:>0} && s.SituationEvidence is not {Count:>0} &&
                s.World?.Plans is not {Count:>0} && s.World?.Social?.Conversations is not {Count:>0} &&
                s.Choices.Count is >0 and <=12 && StudioSource.Short(s.Passage,1800);
            for (int i=0;i<route.Length-1;i++)
            {
                token.ThrowIfCancellationRequested();
                var scene=route[i];
                if (scene.Participants.Count<2 || !Available(scene,i)) continue;
                // Stop at the first return, including a protected or unusable scene.
                int back=i+1;
                int end=Math.Min(route.Length,i+1+ReturnLimit);
                while (back<end && !AlternativeHistories.SameSite(scene,route[back])) back++;
                if (back==end) continue;
                var later=route[back];
                if (later.Chapter<=scene.Chapter || !Available(later,back)) continue;
                var context=index.Through(scene,DialogueAttribution.Lookback);
                var opening=Visible(scene,context,complete ? index : null);
                if (opening.Length==0) continue;
                var people=new List<Participant>();
                foreach (var actor in scene.Participants)
                {
                    if (actor.PersonId==scene.Viewpoint || !scene.Present.Contains(actor.PersonId) ||
                        !(actor.ObservesActions || actor.CanConverse) || !cast.TryGetValue(actor.PersonId,out var person) ||
                        masked.Contains(person.Id) || busy.Contains(person.Id) ||
                        scene.World?.Reality?.Rule.Encounters.Any(e=>e.ActorId==person.Id)==true ||
                        !actor.Evidence.Any(e=>context.Any(part=>part.ParagraphId==e.ParagraphId &&
                            StudioSource.Short(e.Quote,1200) && part.Text.Contains(e.Quote,StringComparison.Ordinal)))) continue;
                    var name=person.Aliases.Prepend(person.Name).FirstOrDefault(n=>StudioSource.Short(n,120) &&
                        names.GetValueOrDefault(StudioSource.Key(n))?.Id==person.Id &&
                        opening.Any(e=>Named(e.Quote,n)));
                    if (name!=null) people.Add(new(person.Id,name));
                }
                if (people.Count is <2 or >6 || people.DistinctBy(p=>p.Id).Count()!=people.Count ||
                    approved.Count>0 && people.Any(x=>people.Any(y=>x.Id!=y.Id &&
                        approved.Contains(ConversationSite.PairId(scene,x.Id,y.Id))))) continue;
                var remaining=Visible(later,index.Through(later,DialogueAttribution.Lookback),complete ? index : null);
                if (remaining.Length==0) continue;
                candidates.Add(new(scene,later,cast[group.Key].Name,people.ToArray(),opening,remaining));
            }
        }
        return select ? SelectSites(candidates,maximum,priority,token) : candidates.ToArray();
    }

    // The attribution index may use earlier dialogue to identify a local
    // participant. Only narrative also visible in the actual role passage
    // can authorize an outcome. Preserve the exact source position.
    private static StudioEvidence[] Visible(AdaptedScene scene,IReadOnlyList<ParticipationPassage> context,
        SceneEvidenceIndex? index)
    {
        var result=new List<StudioEvidence>();
        foreach (var part in context)
        {
            var text=part.Narrative.Trim();
            // A short citation can end in the middle of a visible sentence.
            // Restore only the exact, unquoted role passage at this position.
            if (index!=null && part.FocusStart>=0 && scene.Evidence.FirstOrDefault() is {} cue &&
                scene.Passage.Length>cue.Quote.Length && scene.Passage.Length<=1200 &&
                scene.Passage.StartsWith(cue.Quote,StringComparison.Ordinal) &&
                index.Locate(cue,scene.Chapter,out var paragraph,out int end))
            {
                int start=end-cue.Quote.Length;
                if (paragraph.Text.AsSpan(start).StartsWith(scene.Passage,StringComparison.Ordinal) &&
                    !SceneEvidenceIndex.BreaksScene(scene.Passage) &&
                    SceneEvidenceIndex.Narration(paragraph.Text,start,start+scene.Passage.Length)==scene.Passage)
                    text=scene.Passage;
            }
            if (text.Length<8 || ParticipationImport.Nonlocal(text)) continue;
            if (scene.Passage.Contains(text,StringComparison.Ordinal))
                result.Add(new(part.ParagraphId,text));
            else if (text.Contains(scene.Passage,StringComparison.Ordinal))
                result.Add(new(part.ParagraphId,scene.Passage));
            else result.AddRange(scene.Evidence.Where(e=>e.ParagraphId==part.ParagraphId &&
                    StudioSource.Short(e.Quote,1200) && text.Contains(e.Quote,StringComparison.Ordinal) &&
                    scene.Passage.Contains(e.Quote,StringComparison.Ordinal)));
        }
        return result.Distinct().TakeLast(6).ToArray();
    }
}
