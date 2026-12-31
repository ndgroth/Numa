using Numa.Core;

namespace Numa.Web.Services;

public sealed record ClosingMoment(int Turn,int Chapter,string Outcome);
public sealed record ClosingMaterial(string Kind,string? Character,string Text)
{
    public string? Question { get; init; }
}
public sealed record ReadingAfterword(string? Epilogue,IReadOnlyList<ClosingMoment> Decisions,
    IReadOnlyList<string> OpenQuestions,IReadOnlyList<string> Relationships)
{
    public IReadOnlyList<ClosingMaterial> Material { get; init; }=[];
}
public sealed record ClosingReceipt(int Version,int Revision,string Actor,int[] Decisions);

internal static class EndingAgent
{
    private sealed record CloseReading : IAgentQuestion<ClosingReceipt>;
    private sealed record PivotalChoices : IAgentQuestion<int[]>;

    private static Scene? FinalPage(PublishedBook book,SavedRun save)
    {
        var state=save.State;
        if (state.BookId!=book.Book.Id || state.Edition!=book.Book.Edition || book.Digest!=save.EditionDigest ||
            state.Turns.Count!=state.Revision || state.Branch!=null || ReadingWorld.Position(state)>=0 ||
            book.Book.FindScene(state.SceneId) is not {Ending:true} scene || scene.ViewpointId=="source-narrator" ||
            scene.Interventions.Count!=0 || !AuthorialIntegrity.CanRewrite(book.Book,scene) ||
            save.Moments.LastOrDefault() is not {Detour:null,ReadThrough:null} last ||
            last.SceneId!=scene.Id || last.Minute!=state.Minute || last.ViewpointId!=scene.ViewpointId ||
            RecordedTurn.At(book.Book,save,save.Moments.Count-1) is not {} head ||
            head.Number!=state.Revision || head.Turn.Minute!=last.Minute || head.Elapsed is null or <0) return null;
        return scene;
    }

    private static IEnumerable<ClosingMoment> Delivered(PublishedBook book,SavedRun save,Scene scene,
        bool includeTyped=true,HashSet<string>? decisions=null)
    {
        foreach (var (step,_) in ContinuityHistory.Confirmed(book.Book,save,scene,true,4096,default))
        {
            int index=save.Moments.Count-1+step.Number-save.State.Revision;
            if (step.After is not {Wording:null,Expansion:null,ReadThrough:null} ||
                ContinuityHistory.DeliveredOutcome(book.Book,save,step,index) is not { Length:>0 and <=600 } text ||
                !PassageSafety.Allows(book.Book,scene,save.State,text)) continue;
            var action=RecordedTurn.AuthoredAction(book.Book,step.Origin,step.Turn.ActionId);
            // A typed instruction can resolve to an ordinary published decision.
            // Include only its independently authored, actually delivered result.
            // Exclude free text, generated paraphrases and any echo of the input.
            if (step.Typed && (!includeTyped || action==null || action.Passage!=text || step.Turn.Passage!=text ||
                step.After.Request is not {Length:>0} prompt || StoryEngine.MatchText(prompt) is not {Length:>0} input ||
                StoryEngine.MatchText(text).Contains(input,StringComparison.Ordinal))) continue;
            if (action!=null && !RecordedTurn.IsControl(action)) decisions?.Add(action.Id);
            yield return new(step.Number,step.Origin.Chapter,text);
        }
    }

    internal static async Task<SavedRun> PrepareAsync(PublishedBook book,SavedRun save)
    {
        if (FinalPage(book,save) is not {} scene) return save;
        using var bus=ReadingWork.Current?.OpenAgents() ?? AgentBus.Offline();
        bus.Handle<PivotalChoices,int[]>(AgentDirectory.PivotalChoices, (_,_,token)=>
        {
            token.ThrowIfCancellationRequested();
            var causes=ReadingKnowledge.Causes(book,save);
            var events=Delivered(book,save,scene).DistinctBy(m=>m.Outcome).ToArray();
            var choices=events.OrderByDescending(c=>causes.Weight(c.Turn)).ThenByDescending(c=>c.Turn)
                .DistinctBy(c=>c.Chapter).Concat(events).DistinctBy(c=>c.Turn).Take(5)
                .Select(c=>c.Turn).Order().ToArray();
            return ValueTask.FromResult(choices);
        });
        bus.Handle<CloseReading,ClosingReceipt>(AgentDirectory.CloseReading,
            async (context,_,token)=>new(2,save.State.Revision,scene.ViewpointId,
                await context.AskAsync(new PivotalChoices(),token)));
        var receipt=await bus.AskAsync(AgentRole.Orchestrator,new CloseReading(),chapter:scene.Chapter);
        var moments=new List<Moment>(save.Moments);
        moments[^1]=moments[^1] with {Closing=receipt};
        return save with {Moments=moments};
    }

    internal static ReadingAfterword? Project(PublishedBook book,SavedRun save)
    {
        if (FinalPage(book,save) is not {} scene || save.Moments[^1].Closing is not
            {Version:1 or 2,Decisions.Length:<=5} receipt || receipt.Actor!=scene.ViewpointId ||
            receipt.Revision!=save.State.Revision) return null;
        var state=save.State;
        bool Safe(string line)=>PassageSafety.Allows(book.Book,scene,state,line);
        var decisions=new HashSet<string>(StringComparer.Ordinal);
        var selected=Delivered(book,save,scene,receipt.Version>=2,decisions).Where(m=>receipt.Decisions.Contains(m.Turn))
            .OrderBy(m=>m.Turn).ToArray();
        if (!selected.Select(m=>m.Turn).SequenceEqual(receipt.Decisions)) return null;
        bool Allowed(FactDefinition f)=>FactVisibility.ForViewpoint(f,scene) &&
            book.Book.AuthorPolicy?.ProtectedFacts.Contains(f.Id)!=true &&
                (f.Relationship is not {} rel || !AuthorialIntegrity.CharacterProtected(book.Book,rel.From) &&
                    !AuthorialIntegrity.CharacterProtected(book.Book,rel.To) &&
                    !CharacterReality.Masked(scene,state,rel.To));
        var visible=ReadingContext.VisibleFacts(book.Book,scene,state).Where(Allowed).ToArray();
        var relationships=visible.Where(f=>f.Relationship!=null && Safe(f.Label)).Select(f=>f.Label).Distinct().Take(5).ToArray();
        var open=NarrativeThreads.Snapshot(book.Book,scene,state)
            .Where(t=>t.Open && t.Kind!="intention").Select(t=>t.Development ?? t.Label)
            .Where(s=>s.Length is >0 and <=240 && Safe(s)).Distinct().Take(4).ToArray();
        string? epilogue=null;
        var material=new List<ClosingMaterial>();
        if (book.Book.AuthorPolicy is { Epilogue:true } policy)
        {
            var earned=visible.Select(f=>f.Id).ToHashSet(StringComparer.Ordinal);
            var paragraphs=new List<string>();
            string? KnownName(string id)
            {
                if (AuthorialIntegrity.CharacterProtected(book.Book,id) || CharacterReality.Masked(scene,state,id)) return null;
                if (id==scene.ViewpointId) return scene.ViewpointName;
                if (scene.People.FirstOrDefault(p=>p.Id==id) is { } person) return person.Name;
                var name=book.Book.Characters.FirstOrDefault(c=>c.Id==id)?.Name;
                return !string.IsNullOrWhiteSpace(name) && visible.Any(f=>f.Relationship?.To==id && Safe(f.Label) &&
                    f.Label.Contains(name,StringComparison.Ordinal)) ? name : null;
            }

            var used=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            // A hidden condition cannot win a group or authorize an alternative
            // by its absence. Evaluate only facts visible to this viewpoint.
            foreach (var rule in (policy.ClosingRules ?? []).OrderByDescending(r=>r.Priority))
            {
                if (used.Contains(rule.Group) || !rule.Requires.All(earned.Contains) ||
                    !rule.Decisions.All(decisions.Contains) || !rule.Forbids.All(id=>
                        book.Book.FactsById.TryGetValue(id,out var fact) && Allowed(fact) && !earned.Contains(id)) ||
                    !Safe(rule.Text) || rule.Question!=null && !Safe(rule.Question)) continue;
                var character=rule.CharacterId==null ? null : KnownName(rule.CharacterId);
                if (rule.CharacterId!=null && (string.IsNullOrWhiteSpace(character) || !Safe(character))) continue;
                used.Add(rule.Group);
                if (rule.Kind=="epilogue") paragraphs.Add(rule.Text);
                else if (material.Count<8)
                    material.Add(new(rule.Kind,character,rule.Text) {Question=rule.Question});
            }
            var lines=paragraphs.Concat(visible.Select(f=>policy.EpiloguePassages.GetValueOrDefault(f.Id))
                .OfType<string>().Where(Safe)).Distinct().Take(3).ToArray();
            if (lines.Length>0) epilogue=string.Join("\n\n",lines);
        }
        return selected.Length+open.Length+relationships.Length+material.Count==0 && epilogue==null ? null :
            new(epilogue,selected,open,relationships) {Material=material};
    }
}
