using System.Text.Json;
using Numa.Core;

namespace Numa.Web.Services;

public sealed partial class StoryWriter
{
    // This frame stays inside the operation. Neither questions nor answers
    // can name another reading, choose a different action or fetch a chapter.
    private sealed record WritingScene(PublishedBook Book, Scene Scene, Reading Before, StoryAction Action,
        Reading After, string Previous, string Baseline, SpeakerCandidate[] Cast, SpokenQuote[] Quotes)
    {
        internal Turn Receipt => After.Turns[^1];
    }

    private const int DraftAttempts = 2;
    private sealed record ComposeOutcome : IAgentQuestion<(string? Text, List<SpokenSpan>? Speech)>;
    private sealed record DirectOutcome(bool Learned, bool Standalone) : IAgentQuestion<WriterDirection>;
    private sealed record WriterDirection(NarrationPlan Plan, NarrativeRhythm Rhythm, PassageStyle Style, string Guidance);
    private sealed record RecallForOutcome(bool IncludeEvents) : IAgentQuestion<DraftMemory>;
    private sealed record DraftMemory(string[] Visible, string[] History);
    private sealed record ExpressOutcome(bool IncludeEncounter) : IAgentQuestion<CharacterAdvice>;
    private sealed record CharacterAdvice(ProfileCadence Cadence, ProfileWritingView Viewpoint, SceneFocus? Focus,
        SocialCues Social);
    private sealed record VisibleBehaviour : IAgentQuestion<SocialCues>;
    private sealed record SocialCues(string[] Observed, string[] Beliefs, string[] Reactions);
    private sealed record CheckDraftContinuity(string Candidate) : IAgentQuestion<string?>;
    private sealed record CheckPossessions : IAgentQuestion<ItemContinuity>;
    private sealed record ReviewDraft(int Attempt, JsonElement Resolution, string Candidate, PassageStyle Style, LiteraryReport Assessment,
        List<SpokenSpan>? Speech) : IAgentQuestion<DraftVerdict>;
    private sealed record DraftVerdict(string? Rejection, RevisionPlan? Revision);
    private sealed record RequestRevision(string Criterion) : IAgentQuestion<RevisionPlan>;
    private sealed record RevisionPlan(string Instruction, bool CheckOutcome);

    private void RegisterProseAgents(AgentBus bus, WritingScene source,bool evaluate)
    {
        var (book,scene,before,action,after,_,baseline,cast,quotes) = source;
        var outcome = source.Receipt.Passage;
        bus.Handle<ComposeOutcome,(string? Text, List<SpokenSpan>? Speech)>(AgentDirectory.ComposeOutcome,
            (prose,_,token) => ComposeNarrationAsync(prose,source,token));
        bus.AllowInference<ComposeOutcome>(DraftAttempts);

        bus.Handle<DirectOutcome,WriterDirection>(AgentDirectory.DirectOutcome, async (director,request,ct) =>
        {
            var rhythm = NarrativeRhythm.For(book.Book,scene,before);
            var plan = NarrationPlan.For(book.Book,scene,before,action,outcome,baseline,rhythm,request.Learned);
            if (request.Standalone && plan.Voice.Techniques?.GetValueOrDefault("pace") != "extended")
                plan = plan with { TargetWords = NarrationPatterns.Shape(outcome).Words };
            var advice=evaluate ? ReadingQuality.Guidance(await director.AskAsync(new ReadingQuality.EvaluatePassages(),ct)) : "";
            return new WriterDirection(plan,rhythm,LiteraryReview.Profile(scene,before),
                LiteraryDirector.Guidance(Direction,false)+advice);
        });

        bus.Handle<RecallForOutcome,DraftMemory>(AgentDirectory.RecallForOutcome, (_,request,_) =>
            ValueTask.FromResult(new DraftMemory(request.IncludeEvents
                    ? CharacterRecall.For(scene,before,action.Label).Select(s => Clip(s,500)).ToArray() : [],
                LiteraryReview.History(book.Book,scene,before).ToArray())));

        bus.Handle<ExpressOutcome,CharacterAdvice>(AgentDirectory.ExpressOutcome,
            async (characters,request,token) =>
        {
            var social = request.IncludeEncounter && (scene.People.Count > 0 || before.CharacterBeliefs.Count > 0)
                ? await characters.AskAsync(new VisibleBehaviour(),token) : new SocialCues([],[],[]);
            return new(ProfileTimeline.NarrativeCadence(book.Book,scene,before,outcome,action),
                ProfileTimeline.WritingView(book.Book,scene,before,action:action),
                request.IncludeEncounter ? FocusForNarration(book.Book,scene,before,cast) : null, social);
        });
        bus.Handle<VisibleBehaviour,SocialCues>(AgentDirectory.VisibleBehaviour, (_,_,_) =>
        {
            IEnumerable<string> Visible(Reading state) => IncidentalActions.ObservableBehavior(scene,state)
                .Concat(EmotionalContinuity.ObservableBehavior(book.Book,scene,state));
            return ValueTask.FromResult(new SocialCues(Visible(before).Take(24).ToArray(),
                IncidentalActions.BeliefsFor(scene,before).Take(8).ToArray(),
                before.SceneId == after.SceneId ? Visible(after).Take(8).ToArray() : []));
        });

        // Build the physical frame only when there is a readable draft to
        // check. A revision must satisfy exactly the same custody constraints.
        ItemContinuity? physical = null;
        bus.Handle<CheckDraftContinuity,string?>(AgentDirectory.CheckDraftContinuity,
            async (continuity,draft,token) =>
        {
            physical ??= await continuity.AskAsync(new CheckPossessions(),token);
            return PassageSafety.Check(book.Book,scene,after,draft.Candidate,outcome,items:physical) switch
            {
                null => null, PassageIssue.Condition => "condition", PassageIssue.Placement => "placement",
                PassageIssue.Custody => "custody", PassageIssue.InvalidText => "invalid-text", _ => "disclosure"
            };
        });
        bus.Handle<CheckPossessions,ItemContinuity>(AgentDirectory.CheckPossessions, (_,_,_) =>
            ValueTask.FromResult(ItemContinuity.For(scene,before,baseline,inScene:true,after:after,
                style:book.Book.NarrativeStyle)));

        bus.Handle<ReviewDraft,DraftVerdict>(AgentDirectory.ReviewDraft,
            (reviewer,draft,token) => ReviewDraftAsync(reviewer,source,draft,evaluate,token));
        bus.AllowInference<ReviewDraft>(1);
        // Only a locally validated criterion can request a revision. The
        // reviewer cannot supply new directions, text or another model call.
        bus.Handle<RequestRevision,RevisionPlan>(AgentDirectory.RequestRevision, (_,request,_) =>
            ValueTask.FromResult(new RevisionPlan(RepairInstruction(request.Criterion,quotes.Length > 0),
                request.Criterion == "outcome")));
    }

    private static bool CanReviseDraft(int attempt, string reason) =>
        attempt < DraftAttempts && reason is not ("disclosure" or "no-response" or "invalid-verdict");

    private async ValueTask<DraftVerdict> ReviewDraftAsync(AgentContext reviewer, WritingScene source,
        ReviewDraft draft,bool evaluate,CancellationToken token)
    {
        var instructions = Review + QualityReview + CharacterReview +
            (source.Quotes.Length == 0 ? NarrativeReview : SpokenReview);
        if (evaluate)
            instructions+=ReadingQuality.Guidance(await reviewer.AskAsync(new ReadingQuality.EvaluatePassages(),token));
        var evidence = JsonSerializer.SerializeToElement(new
        {
            resolution=draft.Resolution, candidatePassage=draft.Candidate, assessment=draft.Assessment, literaryRequired=true,
            dialogue=DialogueForReview(draft.Candidate,draft.Speech,source.Cast) ?? Array.Empty<object>()
        }, JsonSerializerOptions.Web);
        var outcome = source.Receipt.Passage;
        // A speculative review is counted on selection only, never on a discarded branch.
        var preview=Preparation!=null && PreparationToken.CanBeCanceled;
        var forecast=preview ? null :
            NarrativePredictions.Draft(draft.Candidate,outcome,draft.Attempt,source.Quotes.Length>0);
        var voice=preview || !NarrativePredictions.SameHistory(source.Book.Book,source.Scene,source.Before)
            ? null : NarrativePredictions.Voice(draft.Style,draft.Assessment);
        var review = await AskWritingAsync(StoryTask.Reasoning,instructions,evidence,350);
        // A positive verdict cannot override a changed quantity or a missing instrument.
        var reason = ReviewProblem(review);
        // A well-formed veto is a valid review. Only the writer's own receipt
        // carries the verdict on the prose itself.
        ReadingWork.Current?.Quality(AgentRole.Reviewer,"Check consistency")
            ?.Invoke(reason is not ("no-response" or "invalid-verdict"));
        if (reason == null && (!SentenceRepair.QuantitiesMatch(outcome,draft.Candidate) ||
            !SentenceRepair.PreservesMeans(source.Baseline,outcome,draft.Candidate))) reason = "outcome";
        if (reason is not ("no-response" or "invalid-verdict"))
        {
            forecast?.Complete(reason!=null);
            voice?.Complete(review!.Value.GetProperty("literary").GetProperty("voice").GetBoolean());
        }
        var revision = reason != null && CanReviseDraft(draft.Attempt,reason)
            ? await reviewer.AskAsync(new RequestRevision(reason),token) : null;
        return new(reason,revision);
    }
}
