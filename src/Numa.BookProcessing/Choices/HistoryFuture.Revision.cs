using Numa.Web.Services;
using System.Text.Json;

namespace Numa.BookStudio;

internal static partial class AlternativeHistories
{
    private const string ReviseFuture = """
        NUMA_CHANGED_FUTURE_REVISION. Write one complete, corrected future using input.replyShape.
        The input contains the original evidence. Apply the corrections to the indicated parts of the story.
        If previous is supplied, its text is a rejected proposal, never evidence. Keep what works.
        Do not quote the corrections or describe the review. A change of label alone cannot fix an outcome.
        If either path remains unsupported, return {"future":null}.

        """ + FuturePrompt;

    // Never echo raw model output, exception messages or editorial notes into
    // a repair request. These are the only instructions a verdict can select.
    private static string[] Corrections(FutureDecision decision)
    {
        var fixes=new List<string>();
        if (!decision.Caused)
            fixes.Add("Show how the missing event changes the later outcome without bringing it back.");
        if (!decision.Independent)
            fixes.Add("Keep the independent passages intact and make both paths consistent with them.");
        if (!decision.Chronology)
            fixes.Add("Connect consecutive moments without moving the clock or announcing the next event early.");
        if (!decision.Viewpoint)
            fixes.Add("Use only what the viewpoint can observe here after each decision.");
        if (!decision.Responsive)
            fixes.Add("Give pursuit and concession different observable consequences in the replacement passages.");
        if (!decision.DistinctEnding)
            fixes.Add("Write a different ending that works for both decisions even without optional contact.");
        return fixes.ToArray();
    }

    private static async Task<HistoryFuture?> ReviewFutureAsync(FutureContext context,AlternativeHistory path,
        object input,StudioModelCalls writer,StudioModelCalls critic,EditorialOrchestration? routing,CancellationToken token)
    {
        DraftFuture? previous=null;
        FutureDecision? rejection=null;
        string[] corrections=[];
        for (int attempt=0;attempt<2;attempt++)
        {
            token.ThrowIfCancellationRequested();
            bool revised=attempt==1;
            object request=revised ? new
            {
                input,corrections,
                previous=previous==null ? null : new { previous.Continue,previous.Scenes,previous.Ending,previous.PursuitEnding }
            } : input;
            if (!FitsFutureRequest(request)) return null;
            int specialist=-1;
            FutureProposal response;
            try
            {
                void Validate(FutureProposal reply)
                {
                    if (reply.Future is not {} candidate) return;
                    _=BindFuture(context,path,candidate);
                    if (revised) CheckRevision(candidate,previous,rejection,corrections);
                }
                var stage=revised ? "changed future revision" : "changed future";
                var prompt=revised ? ReviseFuture : FuturePrompt;
                // A failed literary test can redirect the existing revision.
                // No extra writer is contacted after a refusal, an empty reply
                // or an already completed ordinary revision.
                var alternate=revised && routing!=null &&
                    !writer.HasCheckpoint(stage,StoryTask.Prose,prompt,request) &&
                    await writer.ReadRejectionAsync(stage,StoryTask.Prose,prompt,request,token)==null
                    ? await routing.RequestAsync<FutureProposal>(path.Viewpoint,path.LaterChapter,
                        "Revision of a changed future",corrections[0],StoryTask.Prose,prompt,request,3300,Validate,token)
                    : null;
                if (alternate is { UseStandard:false })
                {
                    if (alternate.Value==null) return null;
                    specialist=alternate.Index;
                    response=alternate.Value;
                    routing!.Complete(specialist,response.Future==null ? "The writer declined the revision." :
                        "The revised passage did not receive approval.",0);
                }
                else response=await writer.ReadAsync<FutureProposal>(stage,StoryTask.Prose,prompt,request,
                    Validate,token,maxTokens:3300,singleAttempt:true,structured:true);
            }
            catch (InvalidDataException ex) when (!revised && StudioModelCalls.IsInvalidReply(ex) && !StudioModelCalls.IsEmpty(ex))
            {
                // Invalid JSON and structurally unsafe drafts supply no
                // reusable prose. Start from the exact chapter outline.
                corrections=[
                    "Rebuild from replyShape with the same keys, chapter order and null fields.",
                    "Give each command an alias and a separate action that does not repeat the next passage.",
                    "Replace the impossible consequence with two distinct outcomes and leave preserved rows empty."
                ];
                continue;
            }
            if (response.Future is not {} idea) return null;

            // Both reviews are blind to all feedback and earlier attempts.
            // Recompute the available source actions for the current bridge.
            var remaining=context.Sites.Skip(context.Chapters.Length)
                .Take(idea.Return==null ? 0 : context.Tail.Length).Select(s => new
            {
                s.Chapter,s.Passage,s.Exploration,s.AdditionalExploration,
                actions=s.Choices.Select(a => new { a.Label,a.Outcome,a.Knowledge,a.CallbackLabel,a.CallbackOutcome,a.Minutes })
            }).ToArray();
            var reviewInput=new { input,idea,remaining };
            if (!FitsFutureRequest(reviewInput)) return null;
            var verdict=await critic.ReadAsync<FutureDecision>(revised ? "changed future revision review" : "changed future review",
                StoryTask.Reasoning,FutureCritic,reviewInput,_=>{},token,maxTokens:540,singleAttempt:true,structured:true);
            corrections=Corrections(verdict);
            if (corrections.Length==0)
            {
                var approved=BindFuture(context,path,idea);
                if (verdict.PursuitEarned!=true) approved=approved with { Version=1,PursuitEnding=null };
                routing?.Complete(specialist,"The revised passage passed independent literary review.",1);
                return verdict.SafeReturn ? approved : approved with { Return=null };
            }
            previous=idea;
            rejection=verdict;
        }
        return null;
    }

    private static bool FitsFutureRequest(object request) =>
        JsonSerializer.SerializeToUtf8Bytes(request,StudioModelCalls.Options).Length<=48*1024;

    private static void CheckRevision(DraftFuture current,DraftFuture? previous,FutureDecision? rejection,
        string[] corrections)
    {
        const string invalid="The revision must address the rejected consequences and omit editorial instructions.";
        static IEnumerable<string> Replacements(DraftFuture draft) => draft.Scenes
            .SelectMany(row => new[] { row.Passage,row.PursuedPassage }).OfType<string>().Select(StudioSource.Key);
        static IEnumerable<string> Ending(DraftFuture draft) =>
            [StudioSource.Key(draft.Ending.Outcome),StudioSource.Key(draft.Ending.Passage)];
        static IEnumerable<string> Consequences(DraftFuture draft) => Replacements(draft).Concat(Ending(draft))
            .Append(StudioSource.Key(draft.Continue.Passage)).Concat(draft.Scenes.Where(s=>s.Forward!=null)
                .Select(s=>StudioSource.Key(s.Forward!.Passage)));

        if (previous!=null)
        {
            Require(!Consequences(current).SequenceEqual(Consequences(previous)),invalid);
            if (rejection is { DistinctEnding:false })
                Require(!Ending(current).SequenceEqual(Ending(previous)),invalid);
            if (rejection is { Responsive:false } && previous.Scenes.Any(s=>s.Passage!=null))
                Require(!Replacements(current).SequenceEqual(Replacements(previous)),invalid);
        }
        var guidance=corrections.Select(StudioSource.Key).ToArray();
        var prose=Words(current.Continue).Concat([current.Ending.Title,current.Ending.Label,
            current.Ending.Outcome,current.Ending.Passage])
            .Concat(current.PursuitEnding is {} earned ? [earned.Title,earned.Label,earned.Outcome,earned.Passage] : Array.Empty<string>())
            .Concat(current.Return is {} back ? Words(back.Action) : [])
            .Concat(current.Scenes.SelectMany(s=>new[] {s.Title,s.Passage,s.PursuedPassage}.OfType<string>()
                .Concat(s.Forward is {} move ? Words(move) : [])));
        Require(!prose.Select(StudioSource.Key).Any(text=>
            guidance.Any(note=>text.Contains(note,StringComparison.Ordinal))),invalid);
    }
}
