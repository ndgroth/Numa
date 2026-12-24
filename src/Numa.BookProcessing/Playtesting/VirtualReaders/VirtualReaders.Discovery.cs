using Numa.Core;
using Numa.Web.Services;

namespace Numa.BookStudio;

public static partial class VirtualReaders
{
    private const string InteractionSearch = "interactions";

    public static async Task<VirtualReaderReport> DiscoverAsync(StoryPackage package, CancellationToken token = default)
    {
        var edition = Edition(package);
        var plan = new Planner(edition);
        var probes = new Dictionary<(string Kind,string Scene),Run>();
        var path = await SearchInteractionsAsync(package, edition, plan, 768, token, probes);
        var paths = new List<VirtualPath> { await ReduceAsync(package,edition,plan,path,token) };
        foreach (var ((kind,_),origin) in probes)
        {
            token.ThrowIfCancellationRequested();
            var probe = origin.Fork($"check-{kind}-{paths.Count}");
            await probe.ExecuteAsync(new(origin.Scene.Id,"verify",kind),token);
            var checkedPath = probe.Report(ProbeLimit+1) with { Strategy="Verify " + kind };
            paths.Add(await ReduceAsync(package,edition,plan,checkedPath,token));
        }
        return new(edition.Book.Id, edition.Book.Edition, edition.Digest, paths, []);
    }

    // Queue commands, not copies of whole save files. Fork across a serialization
    // boundary only when expanding a branch. Stable priorities break ties by insertion.
    private static async Task<VirtualPath> SearchInteractionsAsync(StoryPackage package, PublishedBook edition,
        Planner plan, int budget, CancellationToken token, Dictionary<(string Kind,string Scene),Run>? probes = null)
    {
        var book = edition.Book;
        bool smoke = book.FormatVersion >= 19 && probes == null;
        if (smoke) probes = [];
        var pending = new PriorityQueue<(Run Parent, VirtualStep Step), (int Cost,int Order)>();
        var seen = new HashSet<string>();
        var scenes = new HashSet<string>();
        var commands = new HashSet<(string Scene,string Input)>();
        int order = 0, tried = 0;
        var root = new Run(edition, plan, null, InteractionSearch) { Probed = true };
        root.Open(package);
        Run best = root;

        void Explore(Run run)
        {
            token.ThrowIfCancellationRequested();
            scenes.Add(run.Scene.Id);
            if (run.Failure != null || run.Steps.Count > best.Steps.Count) best = run;
            if (run.Finished || run.Steps.Count >= ProbeLimit || !seen.Add(run.SearchKey())) return;
            if (probes != null && book.FormatVersion >= 19 && probes.Count < 18)
                GatherProbes(run,plan,probes,!smoke || book.FormatVersion >= 20);
            var state = run.Save.State;
            var last = run.Steps.LastOrDefault();
            var missing = run.Scene.Actions.SelectMany(a => a.Requires).Except(state.Facts).ToHashSet();
            var mail = state.SocialHistory.AsEnumerable().Reverse().Where(s => s.Message != null)
                .Select(s => s.Message!).DistinctBy(m => m.Id).ToArray();
            void Enqueue(VirtualStep step, int cost)
            {
                bool first = commands.Add((step.SceneId,step.Input));
                pending.Enqueue((run,step),(cost + run.Steps.Count - (first ? 9 : 0), order++));
            }
            int Cost(StoryAction action)
            {
                if (!smoke || book.FormatVersion >= 20)
                {
                    if (action.Message is { Kind:"answer" or "understand" or "read" }) return -9;
                    if (action.To is { } nextPlace && !plan.Scenes[nextPlace].Ending &&
                        mail.Any(m => m.IsReply && m.Recipient == plan.Scenes[nextPlace].ViewpointId &&
                            m.RecipientStatus == null && m.CarrierId != null)) return -8;
                    if (action.Carrier is { Kind:"inspect",MessageId:{ } id } &&
                        mail.Any(m => m.Id == id && m.Recipient == run.Scene.ViewpointId && m.RecipientStatus == null)) return -9;
                    if (action.Inspection != null) return 2;
                }
                if (action.Message != null || action.Carrier != null || action.Team != null ||
                    action.KnowledgeRequires != null || action.PerspectiveRequires != null ||
                    action.Account?.ValidForMinutes != null) return 0;
                if (action.Motives != null || action.Document != null || action.Add.Any(missing.Contains)) return 3;
                if (action.To is { } next && next != run.Scene.Id)
                {
                    var dest = plan.Scenes[next];
                    if (mail.Any(m => m.Recipient == dest.ViewpointId && m.SenderStatus != "abandoned" &&
                        m.RecipientStatus is null or "delivered" or "read")) return 1;
                    if (dest.Actions.Any(a => a.Message != null || a.Carrier != null || a.Motives != null)) return 4;
                    return dest.Ending ? 20 : scenes.Contains(next) ? 10 : 6;
                }
                return action.Account != null || action.Object != null || action.Add.Count > 0 ? 8 : 15;
            }
            foreach (var action in run.Options.OrderBy(Cost).Take(12))
            {
                if (plan.Command(run, action) is not { } step) continue;
                var count = run.Steps.Count(s => s.SceneId == step.SceneId && s.Input == step.Input);
                if (count >= 2 || count == 1 && action.Motives == null && action.Message == null &&
                    action.Account == null && action.To == null) continue;
                Enqueue(step, Cost(action) + 2 * count);
            }
            if (state.SocialHistory.LastOrDefault(s => s.Inquiry != null) is
                { SceneId: var at, Response: "pending" } && at == run.Scene.Id)
                foreach (var answer in new[] { "Maybe.", "No comment." })
                    if (SocialDynamics.AnswerTarget(run.Scene,state,answer) != null)
                        Enqueue(new(run.Scene.Id,"custom",answer),2);
            if (run.Scene.Interventions.Count != 0 || run.Scene.ViewpointId == "source-narrator" ||
                last?.Input.StartsWith("wait ", StringComparison.Ordinal) == true) return;
            var deadlines = state.Events.Where(e => e.Outcome == EventOutcome.Pending).Select(e => (int?)e.DueMinute)
                .Concat(mail.Select(m => m.DeliveryMinute))
                .Concat(state.CharacterMemories.Select(m => m.ValidUntil))
                .Where(m => m > state.Minute).Select(m => Math.Min(1440,m!.Value - state.Minute));
            var due = deadlines.Distinct().Order().Take(3).ToArray();
            foreach (int duration in due.Append(1).Distinct())
                Enqueue(new(run.Scene.Id,"custom",duration == 1 ? "wait 1 minute" : $"wait {duration} minutes"),
                    due.Contains(duration) ? 0 : 7);
        }

        Explore(root);
        foreach (var scenario in book.Scenarios.Where(s => s.Scene != book.StartScene &&
            plan.Scenes[s.Scene].Actions.Any(a => a.Message != null || a.Team != null || a.Motives != null))
            .DistinctBy(s => s.Scene).Take(6))
        {
            if (best.Failure != null) break;
            var other = new Run(edition,plan,scenario.Id,InteractionSearch) { Probed = true };
            other.Open(package);
            Explore(other);
        }
        while (best.Failure == null && tried < budget && pending.TryDequeue(out var edge, out _))
        {
            var next = edge.Parent.Fork(InteractionSearch);
            await next.ExecuteAsync(edge.Step, token);
            tried++;
            Explore(next);
        }
        if (smoke && best.Failure == null)
        {
            foreach (var ((kind,_),origin) in probes!.DistinctBy(p => p.Key.Kind))
            {
                var test = origin.Fork(InteractionSearch);
                await test.ExecuteAsync(new(origin.Scene.Id,"verify",kind),token);
                if (test.Failure != null)
                    return await ReduceAsync(package,edition,plan,test.Report(ProbeLimit+1),token);
            }
        }
        return best.Report(ProbeLimit) with
        {
            Strategy = "Search interacting choices",
            Note = best.Failure == null ? $"Tried {tried} commands across {scenes.Count} scenes. Showing a longest path." : null
        };
    }

    private sealed partial class Run
    {
        public string SearchKey()
        {
            var state = Save.State;
            return Fingerprint(new
            {
                state.SceneId, state.Facts, state.Minute, state.ItemConditions,
                items = state.PersonalItems.Select(i => new { i.Name,i.SourceId,i.HolderId,i.Container,i.Placement,i.CarrierId,i.Consumed }),
                changes = state.SocialHistory.AsEnumerable().Reverse().DistinctBy(c => (c.ActorId,c.Key,c.Kind)),
                state.Events, state.Progress, directives=state.Directives.Select(d => new { d.Kind,d.ActorId,d.Text,d.Job,d.Watch }),
                options = Options.Select(a => a.Id),
                perspectives = edition.Book.FormatVersion >= BookEdition.PerspectiveFormat ?
                    BranchTimeline.ObservedPerspectives(state) : null,
                memories = state.CharacterMemories.Select(m => new {m.CharacterId,m.Kind,m.Topic,m.EvidenceSource,m.ValidUntil,m.Item})
            });
        }

        private void AuditInteractions(BookEdition book, SavedRun? prior, IReadOnlyList<StoryAction> offered)
        {
            var state = Save.State;
            foreach (var action in offered)
            {
                if (!Carriers.Eligible(book,Scene,state,action) ||
                    Scene.World?.Requirements.FirstOrDefault(r => r.ActionId == action.Id)?.ItemId is { } id &&
                    !WorldRules.CanReach(Scene,state,id))
                    Fail("impossible-action","A required object is out of reach.");
                if (!KnowledgeHistory.Matches(state,Scene.ViewpointId,action.KnowledgeRequires))
                    Fail("contradiction","An available action assumes knowledge the viewpoint no longer has.");
            }

            // Legacy editions may only express an object's whereabouts in their
            // labels. Compare complete noun phrases, never a shared keyword.
            var labels = offered.Select(a => StoryEngine.MatchText(a.Label)).ToHashSet(StringComparer.Ordinal);
            foreach (var prefix in new[] { "go back for ", "return for ", "go back to get " })
            foreach (var travel in labels.Where(l => l.StartsWith(prefix,StringComparison.Ordinal)))
            {
                string noun = travel[prefix.Length..];
                if (labels.Contains("look inside " + noun) || labels.Contains("open " + noun) || labels.Contains("take " + noun))
                    Fail("contradiction","The same object requires a return journey and is immediately accessible.");
            }
            if (prior == null) return;
            var changes = state.SocialHistory.Skip(prior.State.SocialHistory.Count);
            var abandoned = prior.State.SocialHistory.Where(c => c.Message?.SenderStatus == "abandoned")
                .Select(c => c.Key).ToHashSet();
            foreach (var change in changes)
            {
                if (change.Message is not { } message) continue;
                if (message.SenderStatus == "abandoned") abandoned.Add(message.Id);
                else if (abandoned.Contains(message.Id))
                    Fail("contradiction","An abandoned draft was transmitted.");
                if (message is { Channel: "phone", RecipientStatus: "delivered" } &&
                    !CharacterSchedules.CanRespond(book,state,message.Recipient,change.Minute))
                    Fail("contradiction","An unavailable recipient took a call.");
                if (message is { RecipientStatus:"understood" } &&
                    prior.State.SocialHistory.Any(s => s.Message?.Id == message.Id && s.Message.RecipientStatus == "understood") &&
                    state.CharacterMemories.Any(m => m.Revision == state.Revision && m.Kind == "account-heard" &&
                        m.CharacterId == message.Recipient && m.ReportedBy == message.Sender &&
                        m.Topic == message.Topic && m.Item == message.Text && m.EvidenceSource == "message/" + message.Id))
                    Fail("contradiction","Rereading a message created a second report.");
            }
            foreach (var occurrence in state.Events.Where(e => e.ResolvedRevision == state.Revision &&
                e.Outcome == EventOutcome.Applied))
            {
                var rule = plan.EventRules[occurrence.RuleId];
                if (rule.Initiative != null && !CharacterSchedules.CanRespond(book,state,rule.ActorId,occurrence.DueMinute))
                    Fail("contradiction","An unavailable character acted independently during a conflicting commitment.");
            }
            if (state.SocialHistory.Where(s => s.Interpretations != null && s.EvidenceSource != null)
                .GroupBy(s => (s.ActorId,s.SubjectId,s.Key,s.EvidenceSource)).Any(g => g.Count() > 1))
                Fail("contradiction","The same observation was counted twice toward a motive.");
            var fresh = state.CharacterMemories.Where(m => m.Revision == state.Revision).ToArray();
            foreach (var partial in fresh.Where(m => m.Kind is "speech-fragment" or "visible-exchange"))
                if (fresh.Any(m => m.Kind == "overheard-speech" && m.CharacterId == partial.CharacterId &&
                    m.SubjectId == partial.SubjectId && m.SceneId == partial.SceneId &&
                    m.Item.Contains(partial.Item,StringComparison.Ordinal) &&
                    fresh.Count(s => s.Kind == "said-to" && s.CharacterId == m.SubjectId && s.SceneId == m.SceneId) == 1))
                    Fail("private-knowledge","A witness recovered a full line from a partial exchange.");
        }
    }
}
