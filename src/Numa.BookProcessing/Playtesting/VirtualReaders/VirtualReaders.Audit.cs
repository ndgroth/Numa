using System.Security.Cryptography;
using System.Text.Json;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.BookStudio;

public static partial class VirtualReaders
{
    private sealed partial class Run
    {
        private void Inspect(SavedRun? prior)
        {
            var state = Save.State;
            var scene = Scene;
            var moment = Save.Moments[^1];
            var menu = moment.Menu ?? [];
            var offered = StoryEngine.Available(edition.Book,state);
            if (!scene.Ending && menu.Count == 0 && !offered.Any(a => ReadingControls.PassageLink(a) ||
                ReaderTurn.OffersViewpoint(edition, Save, a.Id)))
                Fail("dead-end","There is no way forward before the ending.");
            if (menu.Count > StoryEngine.MaximumSuggestions || menu.DistinctBy(c=>c.Id).Count() != menu.Count ||
                menu.Any(c=>!offered.Any(a=>a.Id==c.Id && a.Label==c.Label)))
                Fail("impossible-action","A suggestion is duplicated, unavailable or exceeds the menu limit.");

            if (prior != null)
            {
                var old = prior.State;
                var turn = state.Turns[^1];
                var command = Steps[^1];
                if (state.Revision!=old.Revision+1 || turn.FromSceneId!=old.SceneId || turn.SceneId!=scene.Id ||
                    state.Minute<old.Minute || command.Kind is "choice" or "intervention" && command.Input!=ActionTiming.SelectedActionId(turn))
                    Fail("contradiction","The turn receipt, location or clock disagrees with the command.");
                var selected = Options.FirstOrDefault(a=>a.Id==turn.ActionId);
                if (selected!=null && state.Minute-old.Minute!=WorldRules.Duration(plan.Scenes[old.SceneId],selected))
                    Fail("contradiction","The journey took a different amount of time from the eligible action.");
                if (state.Events.Count<old.Events.Count || state.Events.Any(e=>e.Outcome==EventOutcome.Pending && e.DueMinute<=state.Minute) ||
                    state.Progress.Count<old.Progress.Count || state.SituationHistory.Count<old.SituationHistory.Count ||
                    state.DevelopmentHistory.Count<old.DevelopmentHistory.Count || state.Additions.Count<old.Additions.Count ||
                    turn.ActionId!=StoryEnvironment.ActionId && state.Environment!=old.Environment)
                    Fail("forgotten-event","A scheduled or recorded change was lost or passed its due time.");
                if (selected?.EmotionalEffect is { } reaction && !state.CharacterMemories.Any(m=>
                    m.TriggerActionId==selected.Id && m.CharacterId==reaction.CharacterId && m.SubjectId==plan.Scenes[old.SceneId].ViewpointId))
                    Fail("forgotten-event","The participant has no memory of the recorded encounter.");
                if (old.PersonalItems.Any(i=>!state.PersonalItems.Any(j=>j.Id==i.Id && (!i.Consumed || j.Consumed))) ||
                    state.PersonalItems.Where(i=>i.SourceId!=null).GroupBy(i=>i.SourceId).Any(g=>g.Count()>1))
                    Fail("contradiction","The same object disappeared, returned after consumption or acquired two identities.");
            }
            Options = offered;
            if (Failure != null) return;
            if (Strategy == InteractionSearch) AuditInteractions(edition.Book, prior, offered);
            if (Connected && prior != null) AuditReasoning(prior);
            if (Failure != null) return;

            // Inspect the active perspective only. Never copy a hidden label or
            // an unpublished quotation into the diagnostic or the replay path.
            if (scene.ViewpointId!="source-narrator" && scene.Interventions.Count==0)
            {
                var visible = PassageLayout.VisibleText(edition,Save);
                CheckDisclosure(visible,menu);
                if (moment.Detour==null && moment.SourceOffset==null &&
                    (prior==null || prior.State.SceneId!=scene.Id) &&
                    !moment.Text.Contains(SceneContinuity.Passage(scene,state),StringComparison.Ordinal))
                    Fail("contradiction","The arrival does not contain this branch's resolved opening.");
            }
            if (!scene.Ending)
            {
                // Three visits with identical opportunities and no meaningful
                // progress distinguish a loop from an intentional return.
                var key = Fingerprint(new
                {
                    scene.Id, state.Minute, state.Facts, state.Environment,
                    items=state.PersonalItems.Select(i=>new {i.Name,i.SourceId,i.HolderId,i.Placement,i.Container,i.Consumed}),
                    state.ItemConditions, events=state.Events.Count, developments=state.Progress.Count,
                    situations=state.SituationHistory.Count, growth=state.DevelopmentHistory.Count, additions=state.Additions.Count,
                    menu=menu.Select(c=>c.Label).Order()
                });
                visits[key] = visits.GetValueOrDefault(key)+1;
                if (visits[key] >= 3)
                    Fail("repetition","Three visits produced the same decision with no progress.");
            }
        }

        private void CheckDisclosure(string text,IReadOnlyList<ChoiceCard> choices)
        {
            var state = Save.State;
            var scene = Scene;
            var current = state.Facts.Select(id=>plan.Facts[id]).ToArray();
            var shown = text.Length <= 8000 ? text : text[..4000]+"\n"+text[^4000..];
            var normalized = " "+StoryEngine.MatchText(shown+" "+string.Join(" ", choices.Select(c=>c.Label)))+" ";
            bool Contains(string phrase) => phrase.Length>=10 && normalized.Contains(" "+StoryEngine.MatchText(phrase)+" ",StringComparison.Ordinal);
            foreach (var fact in current)
            {
                if (fact.KnownTo.Count==0 || fact.KnownTo.Contains(scene.ViewpointId) ||
                    FactVisibility.ForViewpoint(fact,scene) ||
                    current.Any(f=>f.Label==fact.Label && FactVisibility.ForViewpoint(f,scene))) continue;
                if (Contains(fact.Label) && !state.CharacterMemories.Any(m => m.CharacterId==scene.ViewpointId &&
                    m.Item.Contains(fact.Label,StringComparison.OrdinalIgnoreCase)))
                {
                    Fail("private-knowledge","A private fact appears in another viewpoint's passage or suggestions.");
                    return;
                }
            }
            foreach (var fact in current.Where(f=>f.Fixture!=null))
            foreach (var other in plan.Fixtures[fact.Fixture!])
            {
                if (fact.Id == other.Id || !scene.Fixtures.Contains(fact.Fixture!)) continue;
                if ((other.Assertions ?? []).Prepend(other.Label).Any(Contains) &&
                    PassageSafety.Check(edition.Book,scene,state,shown,visiblePassage:"") == PassageIssue.Condition)
                {
                    var changed = state.Events.Any(e=>e.Outcome==EventOutcome.Applied && plan.EventRules[e.RuleId].Add.Contains(fact.Id));
                    Fail(changed ? "forgotten-event" : "contradiction","The passage asserts a superseded physical condition.");
                    return;
                }
            }
        }
        // Hash narrative and physical outcomes, excluding run-specific IDs. The
        // report is safe to replay after a fresh start with different item GUIDs.
        private string ResultHash()
        {
            var state = Save.State;
            var current = Save.Moments[^1];
            var original = Fingerprint(new
            {
                state.SceneId, state.Minute, state.Facts, state.Environment, state.ItemConditions,
                current.Text, options=current.Menu?.Select(c=>c.Label),
                items=state.PersonalItems.Select(i=>new {i.Name,i.SourceId,i.HolderId,i.Placement,i.Container,i.Consumed,i.LentBy}),
                memories=state.CharacterMemories.Where(m=>m.Revision==state.Revision)
                    .Select(m=>new { m.CharacterId,m.SubjectId,m.Kind,m.Item,m.Language }),
                events=state.Events.Where(e=>e.CauseRevision==state.Revision || e.ResolvedRevision==state.Revision),
                situations=state.SituationHistory.Where(s=>s.Revision==state.Revision),
                progress=state.Progress.Where(p=>p.Revision==state.Revision)
            });
            // Preserve receipts for unmodified older packages. A new experience,
            // branch or queued action can change the next turn without changing prose.
            if (edition.Book.FormatVersion >= 18)
                original = Fingerprint(new
                {
                    original, items=state.PersonalItems.Select(i => new {i.SourceId,i.CarrierId,i.AttachedAt}),
                    knowledge=state.CharacterMemories.Where(m => m.Revision == state.Revision)
                        .Select(m => new { m.Topic,m.EvidenceSource,m.ObservedAt,m.ReceivedAt,m.ValidUntil,m.LocationBound })
                });
            if (edition.Book.FormatVersion >= 20)
                original = Fingerprint(new
                {
                    original,
                    progress=state.Directives.Where(d=>d.Revision==state.Revision &&
                        (d.Job!=null || d.Watch!=null)).Select(d=>new {d.ActorId,d.Kind,d.Job,d.Watch}),
                    conclusions=state.ExperienceHistory.Where(e=>e.Revision==state.Revision && e.Kind=="deduction")
                        .Select(e=>new {e.SceneId,e.Key,e.ActorId,e.State,e.Detail,e.Expires})
                });
            if (Connected)
                original = Fingerprint(new
                {
                    original,
                    evidence=state.CharacterMemories.Where(m => m.Revision==state.Revision &&
                        (m.Change!=null || m.EvidenceVersion!=null)).Select(m=>new {m.Change,m.Topic,m.EvidenceVersion,m.Item}),
                    findings=state.ExperienceHistory.Where(e => e.Revision==state.Revision &&
                        e.Kind is "calculation" or "assertion" or "claim").Select(e=>new {e.ActorId,e.Key,e.State,e.Number,e.Unit,e.Detail}),
                    plans=ReaderIntentions.Visible(edition.Book,Scene,state,Options)
                });
            if (state.DevelopmentHistory.Count == 0 && state.Additions.Count == 0 && state.SocialHistory.Count==0 &&
                state.WorldHistory.Count==0 && state.Turns[^1].Attempt==null &&
                state.Branch == null && current.Sequence == null && state.Events.All(e=>e.Decisions==null)) return original;
            return Fingerprint(new
            {
                original, current.Sequence, state.Branch,
                state.Turns[^1].Attempt,
                social=state.SocialHistory.Where(s=>s.Revision==state.Revision),
                world=state.WorldHistory.Where(e=>e.Revision==state.Revision),
                growth=state.DevelopmentHistory.Where(d=>d.Revision==state.Revision),
                additions=state.Additions.Where(a=>a.Revision==state.Revision),
                decisions=state.Events.SelectMany(e=>e.Decisions ?? []).Where(d=>d.Revision==state.Revision)
            });
        }

        private static string Fingerprint(object value) =>
            Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value,Json)));
    }
}
