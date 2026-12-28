using Numa.Core;
using Numa.Web.Services;

namespace Numa.BookStudio;

public static partial class FullRoleEnrichment
{
    private sealed record CitedAction(string Quote,string Label,string Outcome);
    private sealed record Actions(List<CitedAction> Choices);
    private sealed record Approval(bool First,bool Second,bool Later,bool Distinct,bool RequiresFirst,bool ViewpointSafe);
    private sealed record SitePair(Work Opening,Work Return,int Priority);
    private sealed record Anchors(string First,string Second);
    private const string AnchorRequest = """
        NUMA_DECISION_ANCHORS. Two independently reviewed choices already exist. For each, locate a different
        exact phrase of 8 to 80 characters from the passage that its label or outcome uses verbatim.
        The first phrase must not appear in the second choice. Return {"first":"...","second":"..."}.
        If the actions do not use distinct details return two empty strings. Never rewrite a choice.
        """;

    private const string OpeningRequest = """
        NUMA_DECISION_OPENING. The supplied passage stays exactly as written. Propose two different, voluntary
        actions the named viewpoint can take immediately afterward. Use the language and point of view of the text.
        The first should attend to one concrete detail. The second should pursue a different objective.
        For each action copy a different exact phrase of 8 to 80 characters from the passage into quote.
        Include that phrase verbatim in its label or outcome. Keep the first detail out of the second option.
        Use an active label under 100 characters and one concrete sentence of outcome under 300 characters.
        Neither option may change ownership, move a person, invent speech or history, establish a new fact or
        promise, assume another person's thoughts, or hint at future events. Do not rewrite the scene.
        Return {"choices":[{"quote":"...","label":"...","outcome":"..."},{"quote":"...","label":"...","outcome":"..."}]}.
        Return {"choices":[]} if two safe actions are not supported.
        """;
    private const string ReturnRequest = """
        NUMA_DECISION_RETURN. In the new passage, propose one concrete optional action made possible by what
        the viewpoint did earlier. Use only this passage and the performed action. The original route stays open.
        The new action must use the earlier detail in a different way, such as testing an account against it.
        A reminder, repetition or an action available without the earlier choice does not qualify.
        Copy an exact phrase of 8 to 80 characters from the NEW passage into quote. Include this phrase and the
        earlier detail verbatim across the new label and outcome. Match the source language and point of view.
        No inventions about the world, private thoughts, transfers, promises or changes to the established story.
        Return {"choices":[{"quote":"...","label":"active label under 100 characters","outcome":"one sentence under 300 characters"}]}.
        Return {"choices":[]} if the evidence cannot support this.
        """;
    private const string DecisionReview = """
        NUMA_DECISION_REVIEW. Review each proposed action independently against its own source passage and
        exact citation. Approve only grounded, natural actions in the author's language, usable as written.
        The first and second are alternatives, each followed by the unmodified story. Reject unsupported
        dialogue, commitments, invented biography or transfers. Check who is present and knows each fact.
        Distinct requires different concrete objectives, not synonyms. RequiresFirst requires the later
        action to use a result of the FIRST action that neither the second nor ordinary continuation supplies.
        Shared wording or remembering the scene alone is insufficient. ViewpointSafe requires that no later
        knowledge reaches the opening and no one gains another person's unspoken thoughts.
        Return {"first":true,"second":true,"later":true,"distinct":true,"requiresFirst":true,"viewpointSafe":true}.
        Set any unsupported or uncertain judgment to false.
        """;

    // Work on at most one pair per route. Never turn a private interpretation
    // into a prompt, or send the later passage to the opening writer.
    private static async Task<int> RecoverDecisionsAsync(IEnumerable<Work> unresolved,AdaptedScene[] result,
        WholeBookReview review,SettingProfile setting,IStoryProvider provider,string directory,
        IProgress<StudioProgress>? progress,CancellationToken token)
    {
        const int routeLimit = 3;
        var preferred = review.Findings.Where(f => f.Decision == "supported")
            .Select(f => (f.Earlier.ParagraphId,f.Later.ParagraphId)).ToHashSet();
        static StudioEvidence Focus(Work w) => w.Scene.Evidence[0];
        static bool SourceOnly(Work w) =>
            w.Scene is { Choices.Count: >0 and <=3, World:null, SourceContext:not null, Evidence.Count: >0 } s &&
            s.Choices.All(c => c.ChoiceEvidence == null && !c.OptionalInteraction && c.TargetOrder == null) &&
            LiteraryCue.Anchored(s.Passage,Focus(w).Quote) && LiteraryCue.Anchored(s.SourceContext,Focus(w).Quote);

        var routes = new List<SitePair>();
        foreach (var route in unresolved.Where(SourceOnly).GroupBy(w => w.Scene.Viewpoint))
        {
            token.ThrowIfCancellationRequested();
            var sites = route.OrderBy(w => w.Scene.Order).ToArray();
            SitePair? best = null;
            for (int i=0;i<sites.Length-1;i++)
            for (int j=i+1;j<sites.Length && j<=i+8;j++)
            {
                var a = sites[i];
                var b = sites[j];
                if (a.Scene.Chapter >= b.Scene.Chapter || Focus(a).Quote == Focus(b).Quote) continue;
                int score = preferred.Contains((Focus(a).ParagraphId,Focus(b).ParagraphId)) ? 10 : 0;
                score += 6-a.Scene.Choices.Count-b.Scene.Choices.Count;
                if (best == null || score > best.Priority) best = new(a,b,score);
            }
            if (best != null) routes.Add(best);
        }
        var selected = routes.OrderByDescending(r => r.Priority).Take(routeLimit).ToArray();
        int retained = 0;
        foreach (var (index,pair) in selected.Index())
        {
            token.ThrowIfCancellationRequested();
            var opening = pair.Opening;
            var later = pair.Return;
            progress?.Report(new("Reviewing a missing decision",index,selected.Length,
                $"Checking two alternatives for {opening.RoleName} in section {opening.Scene.Chapter}."));
            var revision = Digest(opening.Hash + later.Hash);
            var writer = new StudioModelCalls(LiteraryAnalysis.Extractor(provider),directory,revision);
            var critic = new StudioModelCalls(LiteraryAnalysis.Critic(provider),directory,revision);
            try
            {
                var actor = opening.RoleName;
                var passage = Focus(opening).Quote;
                var existing = result[opening.Index].Choices.Where(c => c.RecoveredFromReview).ToArray();
                Actions start;
                if (existing is [var priorFirst,var priorSecond])
                {
                    if (existing.Any(c => !string.IsNullOrEmpty(c.CallbackLabel))) continue;
                    var anchors = await writer.ReadAsync<Anchors>("decision anchors",StoryTask.Reasoning,AnchorRequest,
                        new { actor,passage,choices=existing.Select(c => new { c.Label,c.Outcome }) },
                        r => Validate(opening,Anchored(r),2),token,maxTokens:280,singleAttempt:true,structured:true);
                    start = Anchored(anchors);
                    Actions Anchored(Anchors r) => new([new(r.First,priorFirst.Label,priorFirst.Outcome),
                        new(r.Second,priorSecond.Label,priorSecond.Outcome)]);
                }
                else if (existing.Length == 0)
                    start = await writer.ReadAsync<Actions>("decision opening",StoryTask.Prose,OpeningRequest,
                        new { actor, passage },r => Validate(opening,r,2),token,maxTokens:500,singleAttempt:true,structured:true);
                else continue;
                if (start.Choices is not [var first,var second] || Same(first,second) ||
                    StudioSource.Key(first.Quote) == StudioSource.Key(second.Quote) ||
                    MentionsAction(second,first.Quote)) continue;
                var next = Focus(later).Quote;
                var follow = await writer.ReadAsync<Actions>("decision return",StoryTask.Prose,ReturnRequest,
                    new { actor, performed=first, passage=next },r => Validate(later,r,1),token,
                    maxTokens:320,singleAttempt:true,structured:true);
                if (follow.Choices is not [var action] || Same(action,first) || Same(action,second) ||
                    !MentionsAction(action,first.Quote) || StudioSource.Key(action.Quote) == StudioSource.Key(first.Quote) ||
                    result[later.Index].Choices.Any(c => StudioSource.Key(c.CallbackLabel) == StudioSource.Key(action.Label) ||
                        StudioSource.Key(c.Label) == StudioSource.Key(action.Label))) continue;
                var verdict = await critic.ReadAsync<Approval>("decision review",StoryTask.Reasoning,DecisionReview,
                    new { actor, passage,first,second, laterPassage=next,later=action },_ => { },token,
                    maxTokens:230,singleAttempt:true,structured:true);
                if (verdict is not { First:true, Second:true, Later:true, Distinct:true, RequiresFirst:true, ViewpointSafe:true }) continue;
                var primary = (existing.Length > 0 ? existing[0] : Bind(first)) with
                {
                    CallbackLabel=action.Label,CallbackOutcome=action.Outcome,
                    CallbackTarget=new(later.Scene.Order,new(Focus(later).ParagraphId,action.Quote))
                };
                var alternative = existing.Length > 0 ? existing[1] : Bind(second);
                var scene = result[opening.Index];
                result[opening.Index] = scene with
                {
                    Evidence=scene.Evidence.Append(primary.ChoiceEvidence!).Append(alternative.ChoiceEvidence!).Distinct().ToList(),
                    Choices=existing.Length == 0 ? [..scene.Choices,primary,alternative] :
                        scene.Choices.Select(c => ReferenceEquals(c,existing[0]) ? primary : c).ToList()
                };
                if (existing.Length == 0) retained++;

                SceneChoice Bind(CitedAction choice) => new(choice.Label,choice.Outcome,"",null,null,"","")
                {
                    ChoiceEvidence=new(Focus(opening).ParagraphId,choice.Quote),RecoveredFromReview=true
                };
            }
            catch (InvalidDataException ex) when (StudioModelCalls.IsInvalidReply(ex,true) ||
                writer.CacheOnlyMode || critic.CacheOnlyMode)
            {
                // Incomplete optional work cannot displace the source route.
            }
        }
        return retained;

        void Validate(Work work,Actions reply,int count)
        {
            if (reply.Choices == null || reply.Choices.Count != 0 && reply.Choices.Count != count ||
                reply.Choices.Any(c => c == null || !StudioSource.Short(c.Label,100) || !StudioSource.Short(c.Outcome,300) ||
                    c.Quote is not { Length: <=80 } || !LiteraryCue.Anchored(Focus(work).Quote,c.Quote) ||
                    !MentionsAction(c,c.Quote) || c.Label.Any(char.IsControl) || c.Outcome.Any(char.IsControl) ||
                    !FitsSource(work,new(c.Label,c.Outcome),setting) ||
                    work.Scene.AdditionalExploration?.ConflictsWith([c.Label]) == true))
                throw new InvalidDataException("A recovered decision requires distinct, cited actions.");
        }

        static bool MentionsAction(CitedAction action,string quote) =>
            action.Label.Contains(quote,StringComparison.OrdinalIgnoreCase) || action.Outcome.Contains(quote,StringComparison.OrdinalIgnoreCase);
        static bool Same(CitedAction a,CitedAction b) => StudioSource.Key(a.Label) == StudioSource.Key(b.Label) ||
            StudioSource.Key(a.Outcome) == StudioSource.Key(b.Outcome);
    }
}
