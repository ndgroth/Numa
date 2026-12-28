using Numa.Core;
using Numa.Web.Services;

namespace Numa.BookStudio;

// Plan the two effects before writing either decision. The opening writer
// sees only earlier source words and an allowlisted action family.
internal static partial class ConsequencePlanning
{
    private const int MaxPlans = 3;
    private const int Distance = 8;
    private sealed record Visit(int Index,int Position,AdaptedScene Scene,StudioEvidence Evidence)
    {
        internal string Id => EditionCompiler.RouteSceneId(Scene.Viewpoint,Position);
        internal string Action(int index) => EditionCompiler.RouteChoiceId(Id,index+1);
    }
    private sealed record Site(Visit Opening,Visit Later,int Skip,int Priority);
    private sealed record Link(string Cue,string Method,string Requirement,string LaterCue,string Label,string Outcome);
    private sealed record Design(string Constraint,Link First,Link Second,string Compatibility);
    private sealed record Outline(Design? Plan);
    private sealed record Response(int Recipient,string Contact,string Evidence,string Emotion,string Memory,string Behavior);
    private sealed record Move(string Label,string Outcome,string Motivation,string Cost,Response? Reaction);
    private sealed record Opening(Move First,Move Second);
    private sealed record Proposal(Opening? Choices);
    private sealed record Verdict(bool InCharacter,bool RealSacrifice,bool DistinctEffects,bool FirstEarned,
        bool SecondEarned,bool SocialEvidence,bool Compatible,bool NoForeknowledge);
    private sealed record Person(int Number,string Name);
    private sealed record Candidate(Site Site,Design Design,Opening Opening,SceneChoice First,SceneChoice Second);

    private const string Plan = """
        NUMA_PLAN_EFFECTS. Design a meaningful fork backwards, starting with two different things the viewpoint
        could optionally DO in the later passage. Both must fit the unaltered narrative. Each requires a different
        earlier action. An ordinary visit or the other action must leave the character unable to do it.
        Find a concrete constraint in the opening (time, conflicting duties, scarce resource, incompatible acts).
        The earlier cues identify two attainable, mutually exclusive uses of that opportunity.
        For each later move give the exact prerequisite privately in requirement. Pick a method for acquiring it:
        record, observe, practise, prepare, choose, request, assist, entrust, disclose or withhold.
        A later move must USE the distinctive result. Seeing the same object, changing tone, thinking again
        or citing who made a choice does not qualify. Avoid unsupported equipment, rights or characters.
        Neither move may change an established event, choose for another character, or invent an answer.
        Copy constraint and each distinct cue verbatim from openingEvidence. Copy each laterCue verbatim from
        laterEvidence. Each quote must also appear in its respective passage. Use 6 to 100 characters per quote.
        Include each laterCue exactly in the corresponding public label or outcome. Use the book's language
        and viewpoint. Labels are actions up to 100 characters. Outcomes are one sentence up to 300 characters.
        Limit requirement to 200 characters. Explain in compatibility (<=300) why both paths AND skipping fit.
        Return {"plan":{"constraint":"...","first":{"cue":"...","method":"record","requirement":"...",
        "laterCue":"...","label":"...","outcome":"..."},"second":{"cue":"...","method":"observe","requirement":"...",
        "laterCue":"...","label":"...","outcome":"..."},"compatibility":"..."}}.
        Return {"plan":null} if either prerequisite is unearned or both could be acquired.
        """;
    private const string Write = """
        NUMA_PLAN_OPENING. Write two immediate alternatives at the supplied passage, using first and second in order.
        Follow each method. Make the character take the action. Its result must be specific and observable.
        Use each assigned cue verbatim in its own label or outcome. Never grant the result of the other option.
        Keep the source passage intact. No guesses about the future, invented permissions, solutions, dialogue,
        transfers, forced reactions or changes to established events. Respect the source language and voice.
        Labels are actions up to 100 characters. Outcomes are single sentences of up to 300 characters.
        For each, explain privately in motivation why this character would act now. Give the concrete benefit
        surrendered by THIS choice in cost. Each <=240 characters. Do not copy these notes into the public text.
        A reaction is optional. Only for direct, named contact with one of the supplied witnesses, give recipient
        as its number, contact as an exact clause in the outcome naming them, evidence as an exact opening quote
        naming them, emotion (<=80), their private memory and a possible observable later behavior (<=240 each).
        Do not infer a witness from proximity alone. Otherwise use reaction:null.
        Return {"choices":{"first":{"label":"...","outcome":"...","motivation":"...","cost":"...","reaction":null},
        "second":{"label":"...","outcome":"...","motivation":"...","cost":"...","reaction":null}}}.
        If the opportunity is unsupported return {"choices":null}.
        """;
    private const string Judge = """
        NUMA_PLAN_JURY. Challenge both choices against the cited passages, including the ordinary route.
        Can either later move be taken after the wrong decision or after neither? Reject if so.
        Check that both later moves have DIFFERENT uses and each opening outcome actually supplies its required
        prerequisite. Judge intentions and cost from earlier evidence only. A real tradeoff sacrifices a concrete
        benefit. Enforce time, knowledge, visibility and identity. Reject contradictions, newly invented facts,
        hidden spoilers, incompatible continuation or a mere change of wording. Check all declared social reactions:
        the named recipient must experience the act, and an inference about their reaction must be reasonable.
        With no reaction, require that the actions do not depend on a hidden witness or unsupported response.
        Return {"inCharacter":true,"realSacrifice":true,"distinctEffects":true,"firstEarned":true,
        "secondEarned":true,"socialEvidence":true,"compatible":true,"noForeknowledge":true}.
        Set any doubtful test false. A refusal is final.
        """;

    internal static async Task<StudioDraft> PrepareAsync(StudioDraft draft,ImportedBook source,IStoryProvider provider,
        string cache,IProgress<StudioProgress>? progress,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!draft.IncludesCompleteSource || draft.ConsequencePlans != null || draft.Literary?.WholeBook is not { Version:2 } whole ||
            !WholeBookAnalysis.Valid(whole,source)) return draft;
        var sites = Select(draft,whole,source,token);
        if (sites.Length == 0) return draft;
        var directory = Directory.CreateDirectory(Path.Combine(cache,"consequence-plans-v1")).FullName;
        var writer = new StudioModelCalls(LiteraryAnalysis.Extractor(provider),directory);
        var critic = new StudioModelCalls(LiteraryAnalysis.Critic(provider),directory);
        var cast = draft.Cast.ToDictionary(c => c.Id);
        var approved = new List<Candidate>();
        int proposed = 0;
        foreach (var (index,site) in sites.Index())
        {
            token.ThrowIfCancellationRequested();
            progress?.Report(new("Planning consequences",index,sites.Length,
                $"Testing alternatives from section {site.Opening.Scene.Chapter} to section {site.Later.Scene.Chapter}."));
            var start = site.Opening;
            var later = site.Later;
            var actor = cast[start.Scene.Viewpoint];
            var inputs = new
            {
                actor=actor.Name, opening=start.Scene.Passage, openingEvidence=start.Evidence.Quote,
                later=later.Scene.Evidence.Contains(later.Evidence) ? later.Scene.Passage :
                    later.Evidence.Quote+"\n\n"+later.Scene.Passage,
                laterEvidence=later.Evidence.Quote,
                ordinary=start.Scene.Choices[site.Skip].Outcome
            };
            try
            {
                var outline = await writer.ReadAsync<Outline>("consequence plan",StoryTask.Reasoning,Plan,inputs,
                    reply =>
                    {
                        if (reply.Plan is {} p && !ValidPlan(site,p,draft.Setting))
                            throw new InvalidDataException("A plan needs two independent uses and exact evidence at both encounters.");
                    },token,maxTokens:1200,singleAttempt:true,structured:true);
                if (outline.Plan is not {} plan) continue;
                proposed++;
                var witnesses = Witnesses(start,cast);
                var local = new
                {
                    inputs.actor,inputs.opening,inputs.openingEvidence,inputs.ordinary,witnesses,
                    pressures=CharacterStudies.AtFocus(actor,start.Scene).Select(p => new { p.Aspect,p.Quote }),
                    plan.Constraint, first=new { plan.First.Cue,plan.First.Method },second=new { plan.Second.Cue,plan.Second.Method }
                };
                var proposal = await writer.ReadAsync<Proposal>("planned opening",StoryTask.Prose,Write,local,
                    reply =>
                    {
                        if (reply.Choices is {} pair && !ValidOpening(site,plan,pair,draft.Setting))
                            throw new InvalidDataException("Each opening choice needs a distinct immediate result and a genuine sacrifice.");
                    },token,maxTokens:1400,singleAttempt:true,structured:true);
                if (proposal.Choices is not {} opening) continue;
                var first = Bind(site,plan.First,opening.First,witnesses,cast);
                var second = Bind(site,plan.Second,opening.Second,witnesses,cast);
                if (first == null || second == null) continue;
                var decision = await critic.ReadAsync<Verdict>("consequence jury",StoryTask.Reasoning,Judge,
                    new { inputs,witnesses,plan,opening },_ => { },token,maxTokens:400,singleAttempt:true,structured:true);
                if (decision is { InCharacter:true,RealSacrifice:true,DistinctEffects:true,FirstEarned:true,
                    SecondEarned:true,SocialEvidence:true,Compatible:true,NoForeknowledge:true })
                    approved.Add(new(site,plan,opening,first,second));
            }
            catch (InvalidDataException ex) when (StudioModelCalls.IsInvalidReply(ex,true) ||
                writer.CacheOnlyMode || critic.CacheOnlyMode) { }
        }
        token.ThrowIfCancellationRequested();
        return Rehearse(draft,source,sites.Length,proposed,approved,token);
    }

    private static Site[] Select(StudioDraft draft,WholeBookReview whole,ImportedBook source,CancellationToken token)
    {
        var index = new SceneEvidenceIndex(source);
        var links = whole.Findings.Where(f => f.Decision=="supported")
            .Select(f => (f.Earlier.ParagraphId,f.Later.ParagraphId)).ToHashSet();
        var histories = (draft.Histories?.Paths ?? []).Select(p => (p.Viewpoint,p.OriginOrder)).ToHashSet();
        var selected = new List<Site>();
        var cast = draft.Cast.ToDictionary(c => c.Id);
        foreach (var actor in draft.Scenes.Index().Where(s => s.Item.Viewpoint != FullBookCompiler.BaselineId)
            .GroupBy(s => s.Item.Viewpoint))
        {
            token.ThrowIfCancellationRequested();
            if (!cast.TryGetValue(actor.Key,out var person)) continue;
            var route = actor.OrderBy(r => r.Item.Order).ToArray();
            var reserved = route.SelectMany(r => r.Item.Choices).Where(c => c.CallbackTarget != null)
                .Select(c => c.CallbackTarget!.Order).ToHashSet();
            var usable = route.Index().Where(r => r.Index <= 112 && r.Item.Item is
                { SourceContext:not null,RoleEnriched:false,World:null,Choices.Count:>=1 and <=3,Evidence.Count:>0 } s &&
                !reserved.Contains(s.Order) && !histories.Contains((s.Viewpoint,s.Order)) &&
                s.Choices.All(c => c.ChoiceEvidence == null && !c.OptionalInteraction && !c.Local && c.TargetOrder == null) &&
                StudioSource.Short(s.Passage,1600) && StudioSource.Short(s.Evidence[0].Quote,600) &&
                s.Passage.Contains(s.Evidence[0].Quote,StringComparison.Ordinal))
                .Select(r => new Visit(r.Item.Index,r.Index,r.Item.Item,r.Item.Item.Evidence[0])).ToArray();
            var name = StudioSource.Key(person.Name);
            HashSet<string> Terms(StudioEvidence e) => StudioSource.Key(e.Quote).Split(' ',StringSplitOptions.RemoveEmptyEntries)
                .Where(w => w.Length>=4 && w != name).ToHashSet();
            // Only a retrieval signal. Permit related inflections to
            // nominate a passage, never to prove an earned action.
            static HashSet<string> Stems(HashSet<string> words) =>
                words.Where(w => w.Length>=4).Select(w => w[..Math.Min(w.Length,5)]).ToHashSet();
            var terms = usable.Select(s => Terms(s.Evidence)).ToArray();
            var stems = terms.Select(Stems).ToArray();
            var contexts = usable.Select(s => EarlierActions(s,person,index)
                .Prepend(s.Evidence).Distinct().Select(e => (Evidence:e,Terms:Terms(e)))
                .Select(p => (p.Evidence,p.Terms,Stems:Stems(p.Terms))).ToArray()).ToArray();
            Site? best = null;
            for (int i=0;i<usable.Length;i++)
            {
                var origin = usable[i];
                int skip = origin.Scene.Choices.FindIndex(c => string.IsNullOrEmpty(c.CallbackLabel) &&
                    c.Requires.Count == 0 && c.Forbids.Count == 0 && string.IsNullOrEmpty(c.Knowledge) &&
                    c.EmotionalReaction == null && c.Handoff == null && c.ArcRequires.Count == 0);
                if (skip < 0) continue;
                int motivation = CharacterStudies.AtFocus(person,origin.Scene).Length;
                for (int j=i+1;j<usable.Length;j++)
                {
                    var later = usable[j];
                    if (later.Position-origin.Position > Distance) break;
                    if (later.Scene.Chapter <= origin.Scene.Chapter) continue;
                    foreach (var context in contexts[j])
                    {
                        int priority = motivation*3 + Math.Min(4,terms[i].Count(context.Terms.Contains))*3 +
                            Math.Min(4,stems[i].Count(context.Stems.Contains))*2 +
                            (links.Contains((origin.Evidence.ParagraphId,context.Evidence.ParagraphId)) ? 16 : 0) +
                            Math.Min(3,later.Position-origin.Position);
                        if (best == null || priority > best.Priority)
                            best = new(origin,later with { Evidence=context.Evidence },skip,priority);
                    }
                }
            }
            if (best != null) selected.Add(best);
        }
        return selected.OrderByDescending(s => s.Priority).ThenBy(s => s.Opening.Index).Take(MaxPlans).ToArray();
    }

    // A character may have acted earlier in this encounter. Restrict
    // supporting quotations to their own explicitly attributed narration
    // before the focus. Do not copy dialogue or a different actor's account.
    private static IEnumerable<StudioEvidence> EarlierActions(Visit visit,CastProfile actor,SceneEvidenceIndex index)
    {
        foreach (var p in index.Through(visit.Scene))
        {
            var before = p.FocusStart >= 0 ? p.Narrative[..p.FocusStart] : p.Narrative;
            foreach (var sentence in FullBookCompiler.Sentences(before).Take(8))
            {
                var text = sentence.Trim();
                if (text.Length is < 12 or > 300 || !p.Text.Contains(text,StringComparison.Ordinal) ||
                    FullBookCompiler.NamedSubjects(text,playable:true).Take(2).ToArray() is not [{ Offset:0 } person] ||
                    person.Name != actor.Name) continue;
                yield return new(p.ParagraphId,text);
            }
        }
    }
}
