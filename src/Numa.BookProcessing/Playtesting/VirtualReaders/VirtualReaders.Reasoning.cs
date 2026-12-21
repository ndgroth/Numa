using Numa.Core;
using Numa.Web.Services;

namespace Numa.BookStudio;

public static partial class VirtualReaders
{
    private sealed partial class Run
    {
        public bool Connected => edition.Book.FormatVersion >= 21;

        // The reader can reach the same place with very different knowledge.
        // Gather a recipe only where a relevant decision has become possible.
        public void GatherReasoning(Action<string> record)
        {
            var state = Save.State;
            if (Scene.World?.Reality is { } rules && rules.Impressions.Any(c => c.ObserverId == Scene.ViewpointId &&
                (c.ActionId == null || Options.Any(a => a.Id == c.ActionId))))
            {
                if (rules.Calculations?.Any(c=>c.ActorId==Scene.ViewpointId)==true) record("measurements");
                if (rules.Claims?.Any(c=>c.ActorId==Scene.ViewpointId)==true) record("assertions");
                if (rules.Deductions.Any(d => d.ActorId==Scene.ViewpointId && d.Discussion != null)) record("conclusions");
            }
            if (Scene.Actions.FirstOrDefault(a=>a.Message?.Corrects!=null)?.Message is { } update &&
                (Options.Any(a=>a.Message is { Kind:"send" } op && (op.Id==update.Corrects || op.Id==update.Id)) ||
                Scene.World?.Reality?.Impressions.Any(c=>c.ObserverId==Scene.ViewpointId &&
                    c.ActionId!=null && Options.Any(a=>a.Id==c.ActionId))==true))
                record("corrections");
            if (ObservationTests(state).Any()) record("observations");
            if (LostOpportunity(state,plan) >= 0 && Scene.Actions.Any(a => a.Message?.Kind=="read") &&
                state.Directives.Count < 8) record("intentions");
            if (ScheduleTest(state) != null) record("deadlines");
        }

        private IEnumerable<(StoryAction Action,ObservationRule Rule)> ObservationTests(Reading state)
        {
            if (edition.Book.Observations is not { Count:>0 } rules) yield break;
            foreach (var action in Options.Where(a=>a.Add.Count>0 && a.Timing==null).Take(24))
            foreach (var rule in rules)
                if (action.Add.Contains(rule.FactId) && !state.Facts.Contains(rule.FactId) &&
                    ObservableChanges.CanObserve(edition.Book,Scene,Scene.ViewpointId,rule))
                    yield return (action,rule);
        }

        private void AuditReasoning(SavedRun prior)
        {
            var state = Save.State;
            foreach (var group in state.CharacterMemories.Skip(prior.State.CharacterMemories.Count)
                .Where(m => m.Change != null && m.Topic != null)
                .GroupBy(m => (m.CharacterId,m.Topic)))
            {
                var latest = group.Last();
                if (KnowledgeHistory.Current(state,latest) &&
                    KnowledgeHistory.Preferred(state,latest.CharacterId,latest.Topic!) is { } belief &&
                    belief.Revision < latest.Revision && belief.Item != latest.Item)
                    Fail("contradiction","An observed change left an older belief in control of a decision.");
            }
            foreach (var receipt in state.ExperienceHistory.Skip(prior.State.ExperienceHistory.Count)
                .Where(e=>e.SceneId==Scene.Id && e.Kind is "calculation" or "assertion" or "claim")
                .GroupBy(e=>(e.ActorId,e.Key)).Select(g=>g.Last()))
                if (!CharacterReality.Verifies(Scene,state,receipt))
                    Fail("contradiction","A conclusion or calculated value disagrees with the actor's current evidence.");
            foreach (var m in state.CharacterMemories.Skip(prior.State.CharacterMemories.Count)
                .Where(m=>m.EvidenceVersion>0 && m.Topic!=null))
                if (KnowledgeHistory.Preferred(state,m.CharacterId,m.Topic!) is { } held &&
                    CorrectionHistory.Superseded(state,held))
                    Fail("contradiction","A recipient still relies on a superseded account after understanding its correction.");
            foreach (var evt in state.Events.Where(e=>e.Outcome==EventOutcome.Applied && e.ResolvedRevision==state.Revision))
                if (plan.EventRules[evt.RuleId].Forecast?.Schedule is { WithinMinutes: { } limit } window &&
                    (long)window.WorkMinutes+window.TravelMinutes+window.ReturnMinutes+
                        window.PreparationMinutes+window.ReserveMinutes > limit)
                    Fail("contradiction","A scheduled plan was chosen even though its required time exceeds the available interval.");
        }

        private (Reading At,string Query,ScheduleAdvice Advice)? ScheduleTest(Reading state)
        {
            var role=state.SocialHistory.LastOrDefault(s=>s.ActorId==Scene.ViewpointId && s.Team!=null)?.Team;
            if (role is not { Status:"accepted",Deadline:not null } || role.Worker!=Scene.ViewpointId) return null;
            var book=edition.Book;
            IEnumerable<Reading> Places()
            {
                yield return state;
                foreach (var move in Options.Where(a=>a.To!=null && plan.Scenes[a.To].ViewpointId==Scene.ViewpointId &&
                    plan.Scenes[a.To].Actions.Any(w=>w.Timing?.Activity!=null)).Take(3))
                    yield return StoryEngine.Apply(book,state,move.Id);
            }
            foreach (var at in Places())
            foreach (var work in StoryEngine.Available(book,at).Where(a=>a.Timing?.Activity!=null).Take(4))
            {
                string query=$"Can I {work.Label} and still get back in time to {role.Task}?";
                if (GoalPlanning.Schedule(book,at,query) is { } advice) return (at,query,advice);
            }
            return null;
        }

        // Test actual transmissions twice. Neither run borrows the original
        // sender's knowledge, or reaches into a sealed physical carrier.
        private (string Code,string? Failure,object? Result) CheckCorrection(Reading state,
            CharacterRealityRules? rules,CancellationToken token)
        {
            const string kind="corrections";
            var book=edition.Book;
            var revised=Scene.Actions.First(a=>a.Message?.Corrects!=null).Message!;
            var first=revised.Corrects!;
            IReadOnlyList<StoryAction> Pool(Reading at) => StoryEngine.Available(book,at);
            bool Send(string id)
            {
                if (state.SocialHistory.Any(c=>c.ActorId==Scene.ViewpointId &&
                    c.Message is { SenderStatus:"sent" } m && m.Id==id)) return true;
                if (Pool(state).FirstOrDefault(a=>a.Message?.Id==id && a.Message.Kind=="send" &&
                    a.To==null) is not { } entry) return false;
                state=StoryEngine.Apply(book,state,entry.Id);
                return true;
            }
            bool sent=Send(first), corrected=sent && Send(revised.Id);
            foreach (var cue in (rules?.Impressions ?? []).Where(i=>i.ObserverId==Scene.ViewpointId && i.ActionId!=null).Take(24))
            {
                if (corrected) break;
                token.ThrowIfCancellationRequested();
                if (Pool(state).FirstOrDefault(a=>a.Id==cue.ActionId && a.To==null) is not { } step) continue;
                state=StoryEngine.Apply(book,state,step.Id);
                sent=sent || Send(first);
                corrected=sent && Send(revised.Id);
            }
            if (!corrected || Pool(state).FirstOrDefault(a=>a.To!=null &&
                plan.Scenes[a.To].ViewpointId==revised.RecipientId && plan.Scenes[a.To].Actions.Any(x=>
                    x.Message?.Id==revised.Id && x.Message.Kind=="understand")) is not { } transfer)
                return (kind,null,"unreached");
            state=StoryEngine.Apply(book,state,transfer.Id);
            int due=state.SocialHistory.Where(c=>c.Message!=null && (c.Key==first || c.Key==revised.Id))
                .Max(c=>c.Message!.DeliveryMinute) ?? state.Minute;
            if (due>state.Minute && due-state.Minute<=1440)
                state=PhysicalItems.Wait(book,state,$"wait {due-state.Minute} minutes")?.State ?? state;
            var original=state.SocialHistory.Last(c=>c.Message?.Id==first).Message!;
            var source=Correspondence.Source(state,original);
            var results=new List<string>();
            foreach (var order in new[] {new[] { first,revised.Id }, new[] { revised.Id,first }})
            {
                var branch=state;
                foreach (var id in order)
                foreach (var operation in new[] { "read","understand" })
                {
                    if (Pool(branch).FirstOrDefault(a=>a.Message?.Id==id && a.Message.Kind==operation)
                        is not { } step) return (kind,null,"unreached");
                    branch=StoryEngine.Apply(book,branch,step.Id);
                }
                var viewer=revised.RecipientId!;
                var update=branch.CharacterMemories.LastOrDefault(m=>m.CharacterId==viewer &&
                    m.Topic==revised.Topic && m.EvidenceSource==source &&
                    m.EvidenceVersion==original.EvidenceVersion+1);
                var previous=branch.CharacterMemories.LastOrDefault(m=>m.CharacterId==viewer &&
                    m.Topic==revised.Topic && m.EvidenceSource==source && m.EvidenceVersion==original.EvidenceVersion);
                var held=KnowledgeHistory.Preferred(branch,viewer,revised.Topic!);
                if (update==null || previous==null || !CorrectionHistory.Superseded(branch,previous) ||
                    KnowledgeHistory.Current(branch,previous) || held!=null && CorrectionHistory.Superseded(branch,held))
                    return (kind,"A received correction was ignored. The recipient must stop relying on the superseded version.",null);
                if (!KnowledgeHistory.Current(branch,update) || held==null) return (kind,null,"unreached");
                results.Add(held.Item);
            }
            return (kind,results[0]==results[1] ? null :
                "The old version overrode a correction when it was read last. Compare evidence versions before using receipt order.",results);
        }

        private async Task<(string Code,string? Failure,object? Result)> CheckReasoningAsync(
            string kind,SavedRun copy,CancellationToken token)
        {
            var state=copy.State;
            var book=edition.Book;
            var actor=Scene.ViewpointId;
            static InvalidOperationException Missing() => new("This test no longer has a suitable starting point.");
            IEnumerable<StoryAction> Pool(Reading at) => StoryEngine.Available(book,at);
            Reading Apply(Reading at,StoryAction action) => StoryEngine.Apply(book,at,action.Id);
            if (kind=="observations")
            {
                int count=0;
                foreach (var (action,rule) in ObservationTests(state))
                {
                    var changed=Apply(state,action);
                    count++;
                    if (changed.Facts.Contains(rule.FactId) &&
                        KnowledgeHistory.Preferred(changed,actor,rule.Topic)?.Item!=rule.Text)
                        return (kind,"A character made a visible change but still holds the old account. Review the observation binding.",null);
                }
                if (count==0) throw Missing();
                return (kind,null,count);
            }
            if (kind=="deadlines")
            {
                var (at,query,advice)=ScheduleTest(state) ?? throw Missing();
                bool Invalid(Reading s,ScheduleAdvice p)
                {
                    long left=p.DeadlineMinute-(long)s.Minute-p.WorkMinutes-p.PreparationMinutes-
                        p.TravelMinutes-p.ReserveMinutes-p.DutyMinutes;
                    return left!=p.Slack || p.Feasible && (left<0 ||
                        StoryEngine.MatchAction(StoryEngine.Available(book,s),p.Options.FirstOrDefault() ?? "")==null);
                }
                if (Invalid(at,advice))
                    return (kind,"A plan's stated spare time or first step is impossible. Include work, travel, preparation and the outstanding duty.",null);
                if (advice is { Feasible:true,Slack:>=0 and <1440 })
                {
                    var late=PhysicalItems.Wait(book,at,$"wait {advice.Slack+1} minutes")?.State;
                    if (late!=null && GoalPlanning.Schedule(book,late,query) is { } revised && Invalid(late,revised))
                        return (kind,"The itinerary still fits after its available margin was spent.",null);
                }
                return (kind,null,advice);
            }
            if (kind=="intentions")
            {
                if (LostOpportunity(state,plan)<0) throw Missing();
                var armed=await PreviewNavigation.AdvanceAsync(edition,copy,null,"When a reply arrives, open it.",()=>null);
                int revision=armed.State.Revision;
                var restored=System.Text.Json.JsonSerializer.Deserialize<SavedRun>(
                    System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(armed,Json),Json)!;
                var waited=await PreviewNavigation.AdvanceAsync(edition,restored,null,"wait 24 hours",()=>null);
                var after=waited.State;
                var delivered=after.SocialHistory.Where(c=>c.Revision>revision && c.ActorId==actor &&
                    c.Message is { IsReply:true,RecipientStatus:"delivered" } m && m.Recipient==actor)
                    .Select(c=>c.Message!.Id).ToHashSet();
                var eligible=Pool(after).Where(a=>a.Message is { Kind:"read" } op && delivered.Contains(op.Id))
                    .Take(2).ToArray();
                var ready=ReaderIntentions.Visible(book,Scene.At(after),after).FirstOrDefault(c=>c.Id==revision);
                if (ready==null || delivered.Any(id=>Correspondence.Status(after,id,actor)!="delivered") ||
                    eligible is [var open] && ready.ReadyAction!=open.Id)
                    return (kind,"A saved intention disappeared, opened mail without confirmation or missed an eligible delivery after reload.",null);
                if (eligible.Length!=1 && ready.ReadyAction!=null)
                    return (kind,"A private, absent or ambiguous delivery enabled the future action.",null);
                return (kind,null,ready.ReadyAction);
            }

            if (kind=="corrections") return CheckCorrection(state,Scene.World?.Reality,token);
            var rules=Scene.World?.Reality ?? throw Missing();
            var results = new List<string>();
            // Only play a live local prerequisite. A comparison can require
            // both an enabling action and an actual account of the subject.
            void PrepareEvidence(StoryAction target)
            {
                var tried=new HashSet<string>();
                for (int i=0;i<4;i++)
                {
                    token.ThrowIfCancellationRequested();
                    var options=Pool(state).Where(a=>a.To==null).ToArray();
                    if (options.Any(a=>a.Id==target.Id)) break;
                    var prerequisite=options.FirstOrDefault(a=>!tried.Contains(a.Id) &&
                        a.Add.Any(f=>target.Requires.Contains(f) && !state.Facts.Contains(f))) ??
                        options.FirstOrDefault(a=>!tried.Contains(a.Id) && target.KnowledgeRequires is { } known &&
                            a.Account?.Topic==known.Topic && a.Account.Basis!="cover");
                    if (prerequisite==null) break;
                    tried.Add(prerequisite.Id);
                    state=Apply(state,prerequisite);
                    if (state.SceneId!=Scene.Id) break;
                }
            }
            foreach (var cue in rules.Impressions.Where(i=>i.ObserverId==actor && i.ActionId!=null).Take(24))
            {
                token.ThrowIfCancellationRequested();
                if (book.FormatVersion>=22 && kind=="conclusions" &&
                    Scene.Actions.FirstOrDefault(a=>a.Id==cue.ActionId) is { KnowledgeRequires:not null } target)
                {
                    PrepareEvidence(target);
                    if (state.SceneId!=Scene.Id) break;
                }
                if (Pool(state).FirstOrDefault(a=>a.Id==cue.ActionId && a.To==null) is not { } act) continue;
                state=Apply(state,act);
                if (state.SceneId!=Scene.Id) break;
                if (kind=="conclusions")
                {
                    foreach (var d in rules.Deductions.Where(d=>d.ActorId==actor && d.Discussion!=null &&
                        CharacterReality.Supported(Scene,state,actor,d.Key)))
                    {
                        var offered=Pool(state).Select(a=>a.Id).ToHashSet();
                        var expected=DeductionDialogue.Actions(book,Scene.At(state),state,d.Key).ToArray();
                        if (DeductionDialogue.Basis(Scene,state,d.Key).Count==0 || expected.Length==0 ||
                            expected.Any(action=>!offered.Contains(action.Id)))
                            return (kind,"A significant deduction has no usable explanation or action. Check its evidence and listener.",null);
                        results.Add(d.Key);
                    }
                    continue;
                }
                var found=CharacterReality.ReasoningFindings(Scene,state,actor);
                foreach (var f in found.Where(f=>kind=="measurements" ? f.Kind=="calculation" : f.Kind=="assertion"))
                {
                    var receipt=state.ExperienceHistory.FindLast(e=>e.SceneId==Scene.Id && e.Key==f.Key && e.ActorId==actor);
                    if (receipt==null || !CharacterReality.Verifies(Scene,state,receipt))
                        return (kind,"A reported calculation or claim disagrees with the available evidence.",null);
                    results.Add(f.Text);
                }
                if (kind=="assertions")
                foreach (var claim in (rules.Claims ?? []).Where(c=>c.ActorId==actor))
                {
                    var parts=found.Where(f=>claim.Assertions.Any(p=>p.Key==f.Key)).ToArray();
                    if (parts.Any(p=>p.State=="supported") && parts.Any(p=>p.State=="contradicted") &&
                        found.FirstOrDefault(f=>f.Key==claim.Key)?.State is not ("mixed" or "selective"))
                        return (kind,"A mixed statement was rejected or accepted as a whole. Preserve the verdict for each assertion.",null);
                }
            }
            return (kind,null,results.Count==0 ? "unreached" : results.ToArray());
        }
    }
}
