using System.Text.Json.Serialization;

namespace Numa.Core;

// A cue in the later passage can bring back the reader's own experience.
// This is a private action. The original speaker need not be present.
public sealed record ResponseRecall(string SceneId,string Cue,string Label,string Passage,int Minutes=0);

public sealed partial class StoryAction
{
    [JsonIgnore] internal int? RememberedResponse { get; init; }
}

internal sealed partial class ResponseIndex
{
    private const int Horizon=4096;
    private readonly ILookup<string,CharacterResponse> recalls;

    private static void ValidateRecall(BookEdition book,CharacterResponse rule,Scene cause,Scene effect,
        ResponseRecall recall,int format)
    {
        if (format<BookEdition.ThematicFormat || !Text(recall.SceneId,200) ||
            book.FindScene(recall.SceneId) is not {Ending:false,Interventions.Count:0,ReplyReturn:null} later ||
            later.ViewpointId!=rule.SubjectId || later.Chapter<=effect.Chapter ||
            later.HistoryScope!=effect.HistoryScope || cause.HistoryScope!=effect.HistoryScope ||
            cause.Interventions.Count!=0 || effect.Interventions.Count!=0 ||
            !Text(recall.Cue,240) || recall.Cue.Length<6 || !later.Passage.Contains(recall.Cue,StringComparison.Ordinal) ||
            !Text(recall.Label,160) || !Text(recall.Passage,600) || recall.Minutes is <0 or >60 ||
            SpeechAttribution.QuotationRanges(recall.Passage).Any() ||
            later.Actions.Any(a=>ReaderIntentions.EquivalentCommands(a.Label,recall.Label) ||
                a.Aliases.Any(alias=>ReaderIntentions.EquivalentCommands(alias,recall.Label))))
            throw new BookValidationException($"Check the later cue, viewpoint and private action of '{rule.Id}'.");
    }

    private static string RecallId(int revision) => $"revisit-response-{revision}";

    internal static bool MatchesRecall(CharacterResponse rule,Turn turn,int from) =>
        rule.Recall is {} recall && turn.OfferRevision==from && turn.ActionId==RecallId(from) &&
        turn.FromSceneId==recall.SceneId && turn.SceneId==recall.SceneId &&
        turn.Passage==recall.Passage && turn.Label==recall.Label;

    private IEnumerable<StoryAction> Recalls(Scene scene,Reading state)
    {
        foreach (var outcome in ObservedMoves(scene,state)) yield return outcome.Choice();
        if (!recalls.Contains(scene.Id) || state.SceneId!=scene.Id || state.Turns.Count==0 ||
            state.Turns.Count!=state.Revision || state.Branch!=null || ReadingWorld.Position(state)>=0) yield break;
        var now=SceneContinuity.Passage(scene,state);
        foreach (var rule in recalls[scene.Id])
        {
            var recall=rule.Recall!;
            if (scene.ViewpointId!=rule.SubjectId || state.Minute>int.MaxValue-recall.Minutes ||
                !now.Contains(recall.Cue,StringComparison.Ordinal)) continue;
            for (int i=state.Turns.Count-1;i>=Math.Max(0,state.Revision-Horizon);i--)
            {
                var turn=state.Turns[i];
                if (turn.Revision!=i+1 || turn.Minute>state.Minute ||
                    rule.ExpiresMinutes is int span && state.Minute-turn.Minute>=span ||
                    rule.Repair?.Matches(turn)==true && turn.Response?.Witnesses.Contains(rule.ActorId)==true) break;
                if (turn.OfferRevision is int used && MatchesRecall(rule,turn,used)) break;
                if (!rule.Effect.Matches(turn) || turn.Response?.ResponseId==null) continue;
                if (turn.Response.ResponseId!=rule.Id || turn.Response.CauseRevision is not int cause ||
                    cause<1 || cause>turn.Revision || cause<=state.Revision-Horizon ||
                    !turn.Passage.EndsWith("\n\n"+rule.Passage,StringComparison.Ordinal)) break;
                var cue=state.Turns[cause-1];
                if (cue.Revision!=cause || !rule.Cause.Matches(cue) || cue.Minute>turn.Minute ||
                    cue.Response?.Witnesses.Contains(rule.ActorId)!=true ||
                    rule.WitnessId!=null && !cue.Response.Witnesses.Contains(rule.WitnessId) ||
                    rule.ExpiresMinutes is int limit && state.Minute-cue.Minute>=limit) break;
                yield return new StoryAction
                {
                    Id=RecallId(turn.Revision),Label=recall.Label,Passage=recall.Passage,Minutes=recall.Minutes,
                    RememberedResponse=turn.Revision,RememberPassage=true,Quiet=true
                };
                break;
            }
        }
    }

    internal void OfferRecalls(BookEdition book,Scene scene,Reading state,List<StoryAction> choices)
    {
        if (!recalls.Contains(scene.Id) && !laterChoices.Contains(scene.Id)) return;
        foreach (var action in Recalls(scene,state))
            ConsequenceActions.TryOffer(book,scene,state,choices,action);
    }
}
