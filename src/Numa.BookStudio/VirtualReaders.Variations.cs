using Numa.Core;
using Numa.Web.Services;
using System.Text.Json;

namespace Numa.BookStudio;

public static partial class VirtualReaders
{
    // Probes are terminal, read-only steps. Save only their recipe. Rebuild
    // both branches on replay so a report never contains private state.
    private static void GatherProbes(Run run,Planner plan,Dictionary<(string Kind,string Scene),Run> probes,bool consequences)
    {
        if (run.Scene.ViewpointId == "source-narrator" || run.Scene.Interventions.Count != 0 ||
            !ReaderIntentions.Available(run.Scene,run.Save.State)) return;
        var state = run.Save.State;
        void Record(string kind)
        {
            if (probes.Count < 18 && probes.Keys.Count(k => k.Kind == kind) < (run.Connected ? 1 : 3))
                probes.TryAdd((kind,run.Scene.Id),run);
        }
        if (run.Connected) run.GatherReasoning(Record);
        if (state.SocialHistory.LastOrDefault(s => s.Inquiry != null) is { Response:"pending" } q &&
            q.Revision == state.Revision && q.SceneId == run.Scene.Id &&
            run.Scene.World?.Social?.Conversations.FirstOrDefault(c => c.Key == q.Inquiry!.Rule)?.Answers is { } replies &&
            replies.Count(a => !a.Signal && a.Outcome == "answered" && a.Explanation != null) == 2 &&
            q.Inquiry!.Question.Contains(" or ",StringComparison.OrdinalIgnoreCase))
        {
            Record("paraphrases");
            Record("negation");
            Record("ambiguity");
        }
        if (PrivateWitness(run.Scene,state) != null) Record("privacy");
        if (DirectEvidence(run.Scene,state) != null) Record("chronology");
        if (LostOpportunity(state,plan) >= 0) Record("replanning");
        if (consequences) run.GatherConsequences(Record);
    }

    private static string? PrivateWitness(Scene scene,Reading state) =>
        state.CharacterMemories.LastOrDefault(m => m.CharacterId != scene.ViewpointId &&
            m.SubjectId == m.CharacterId && m.Kind == "account-observed")?.CharacterId ??
        scene.People.FirstOrDefault(p => p.Id != scene.ViewpointId && !CharacterReality.Masked(scene,state,p.Id))?.Id;

    private static CharacterMemory? DirectEvidence(Scene scene,Reading state) =>
        state.CharacterMemories.LastOrDefault(m => m.CharacterId == scene.ViewpointId &&
            m is { Kind:"account-observed", Topic:not null, ReportedBy:null, ObservedAt:>0 } &&
            KnowledgeHistory.Current(state,m) && KnowledgeHistory.Preferred(state,m.CharacterId,m.Topic) == m);

    private static int LostOpportunity(Reading state,Planner plan) =>
        state.Events.FindIndex(e => e.Outcome == EventOutcome.Pending && e.DueMinute > state.Minute &&
            e.DueMinute - state.Minute <= 1440 && plan.EventRules[e.RuleId].Initiative?.MessageId is { } message &&
            state.SocialHistory.FindLast(s => s.Message?.Id == message)?.Message?.Sender == plan.Scenes[state.SceneId].ViewpointId);

    private sealed partial class Run
    {
        private async Task VerifyAsync(VirtualStep step,CancellationToken token)
        {
            var initial = Snapshot();
            var state = Save.State;
            var scene = Scene;
            SavedRun Copy() => JsonSerializer.Deserialize<SavedRun>(initial,Json)!;
            async Task<SavedRun> Try(string input)
            {
                token.ThrowIfCancellationRequested();
                return await PreviewNavigation.AdvanceAsync(edition,Copy(),null,input,()=>null);
            }
            string? mismatch = null;
            string code = "contradiction";
            object? result = null;
            switch (step.Input)
            {
                case "measurements" or "assertions" or "observations" or "conclusions" or "corrections" or
                     "intentions" or "deadlines":
                    (code,mismatch,result) = await CheckReasoningAsync(step.Input,Copy(),token);
                    break;
                case "hidden-outcomes" or "elapsed-work" or "repeat-work" or "reply-meaning" or
                     "role-expiry" or "inferences" or "instructions":
                    (code,mismatch,result) = await CheckConsequenceAsync(step.Input,Copy(),token);
                    break;
                case "paraphrases":
                case "negation":
                case "ambiguity":
                {
                    if (state.SocialHistory.LastOrDefault(c => c.Inquiry != null) is not
                        { Response:"pending", Inquiry: { } inquiry } question || question.SceneId != scene.Id ||
                        scene.World?.Social?.Conversations.FirstOrDefault(c => c.Key == inquiry.Rule)?.Answers is not { } answers ||
                        answers.Where(a => !a.Signal && a.Outcome == "answered" && a.Explanation != null).ToArray()
                            is not [var a,var b])
                        throw new InvalidOperationException("The binary question is no longer pending.");
                    if (step.Input == "ambiguity")
                    {
                        foreach (var phrase in new[] { "That one.", "Yes." })
                        {
                            try
                            {
                                await Try(phrase);
                                mismatch = "An ambiguous answer silently committed a choice.";
                            }
                            catch (ClarificationNeeded clarification) when (clarification.Options.Distinct().Count() >= 2)
                            {
                                result = clarification.Options;
                            }
                            catch (InvalidOperationException) { mismatch = "An ambiguous answer gave no clarification."; }
                        }
                        break;
                    }
                    async Task<(string? Meaning,string Result)> Outcome(string input)
                    {
                        var after = (await Try(input)).State;
                        var change = after.SocialHistory.FindLast(c => c.Inquiry?.Started == inquiry.Started &&
                            c.ActorId == question.ActorId && c.Key == question.Key && c.Revision == after.Revision);
                        return (change?.Inquiry?.Explanation,Fingerprint(new { change?.Response,after.Minute,after.SceneId,
                            after.Facts, motives=after.SocialHistory.Where(c => c.Revision == after.Revision &&
                                c.Interpretations != null).Select(c => c.Interpretations) }));
                    }
                    try
                    {
                        var first = await Outcome("The first one.");
                        var second = await Outcome("The second one.");
                        var effects = new[] { first,second };
                        result = effects.Select(e => new { e.Meaning,e.Result });
                        if (first.Meaning == null || second.Meaning == null || first.Meaning == second.Meaning)
                            mismatch = "The two sides of a heard question were not distinguished.";
                        else if (step.Input == "negation")
                        {
                            if (await Outcome("Not the first one.") != second || await Outcome("Not the second one.") != first)
                                mismatch = "Negating a binary answer did not select the opposite meaning.";
                        }
                        else foreach (var choice in new[] { a,b })
                        {
                            var exact = await Outcome(choice.Phrases[0]);
                            if (exact.Meaning != choice.Explanation || !effects.Contains(exact) ||
                                await Outcome("I mean " + choice.Phrases[0]) != exact ||
                                choice.Phrases.Count > 1 && await Outcome(choice.Phrases[^1]) != exact)
                                mismatch = "Equivalent replies produced different answers or decisions.";
                        }
                    }
                    catch (InvalidOperationException) { mismatch = "A variation of an available answer could not be resolved."; }
                    break;
                }
                case "privacy":
                {
                    var witness = PrivateWitness(scene,state) ?? throw new InvalidOperationException();
                    var memory = state.CharacterMemories.LastOrDefault(m => m.CharacterId == witness &&
                        m.SubjectId == witness && m.Kind == "account-observed");
                    var hidden = memory ?? new CharacterMemory(witness,witness,"account-observed",
                        "The post is empty.",scene.Id,state.Revision) { Topic="private inspection" };
                    var fork = state with { CharacterMemories=[..state.CharacterMemories,
                        hidden with { Item="The post is occupied.", Revision=state.Revision, ObservedAt=state.Minute }] };
                    string Public(Reading s) => Fingerprint(new
                    {
                        menu=StoryEngine.Suggest(edition.Book,s).Select(c => c.Label),
                        choices=StoryEngine.Available(edition.Book,s).Select(c => c.Label),
                        recall=CharacterRecall.For(scene,s).ToArray(),
                        passage=SceneContinuity.Passage(scene,s)
                    });
                    var visible = Public(state);
                    result = visible;
                    if (visible != Public(fork))
                    {
                        code = "private-knowledge";
                        mismatch = "An unwitnessed change altered the other viewpoint's current choices or recollection.";
                    }
                    break;
                }
                case "chronology":
                {
                    var direct = DirectEvidence(scene,state) ?? throw new InvalidOperationException();
                    var old = direct with { ObservedAt=direct.ObservedAt-1, ReceivedAt=state.Minute, Kind="account-heard",
                        ReportedBy=PrivateWitness(scene,state) ?? "earlier-source", Item="Not " + direct.Item,
                        EvidenceSource="test/earlier" };
                    var prior = state.CharacterMemories.Where(m => m != direct).ToList();
                    string? Preferred(CharacterMemory one,CharacterMemory two) =>
                        KnowledgeHistory.Preferred(state with { CharacterMemories=[..prior,one,two] },
                            direct.CharacterId,direct.Topic!)?.Item;
                    result = Preferred(old,direct);
                    if (Preferred(direct,old) != direct.Item || Preferred(old,direct) != direct.Item)
                        mismatch = "A late report displaced a newer direct inspection.";
                    break;
                }
                case "replanning":
                {
                    int i = LostOpportunity(state,plan);
                    if (i < 0) throw new InvalidOperationException();
                    var pending = state.Events[i];
                    var id = plan.EventRules[pending.RuleId].Initiative!.MessageId!;
                    var history = state.SocialHistory.Where(c => c.Message?.Id != id).ToList();
                    var fork = state with { SocialHistory=history };
                    var after = PhysicalItems.Wait(edition.Book,fork,$"wait {pending.DueMinute-state.Minute} minutes")
                        ?.State ?? throw new InvalidOperationException();
                    var response = after.Events[i];
                    result = response.Outcome;
                    if (response.Outcome == EventOutcome.Applied && plan.EventRules[response.RuleId].Initiative?.MessageId == id ||
                        after.SocialHistory.Any(c => c.Message?.SourceId == id))
                        mismatch = "A character answered after the required message was removed.";
                    break;
                }
                default: throw new InvalidDataException("Unknown comparison step.");
            }
            if (mismatch==null && result is "unreached") Probed=false;
            if (!initial.AsSpan().SequenceEqual(Snapshot())) mismatch = "A comparison modified the original reading.";
            var receipt = Fingerprint(new { step.Input,result,mismatch });
            if (mismatch != null) Fail(code,mismatch);
            if (step.Receipt != null && receipt != step.Receipt) Fail("contradiction","The paired check changed on replay.");
            Steps[^1] = step with { Receipt=receipt };
        }
    }

    // One-step reduction to a fixed point. Each retained command is replayed
    // from a fresh opening and gets a new receipt. No arbitrary state is saved.
    private static async Task<VirtualPath> ReduceAsync(StoryPackage package,PublishedBook edition,Planner plan,
        VirtualPath path,CancellationToken token)
    {
        if (path.Failure is not { } failure || path.Steps.Count < 2) return path;
        for (int drop = path.Steps.Count - 1; drop >= 0; drop--)
        {
            token.ThrowIfCancellationRequested();
            var run = new Run(edition,plan,path.Scenario,path.Id) { Probed=true };
            run.Open(package);
            for (int i=0; i<path.Steps.Count && !run.Finished; i++)
            {
                if (i == drop) continue;
                var step = path.Steps[i];
                if (step.SceneId != run.Scene.Id) break;
                await run.ExecuteAsync(step with { Receipt=null },token);
            }
            if (run.Failure is not { } hit || hit.Code != failure.Code || hit.SceneId != failure.SceneId ||
                hit.Message != failure.Message) continue;
            path = run.Report(ProbeLimit+1) with { Strategy=path.Strategy };
            drop = path.Steps.Count;
        }
        return path;
    }
}
