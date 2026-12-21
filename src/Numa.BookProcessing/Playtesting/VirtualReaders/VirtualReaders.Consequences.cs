using Numa.Core;
using Numa.Web.Services;

namespace Numa.BookStudio;

public static partial class VirtualReaders
{
    private sealed partial class Run
    {
        private IEnumerable<string> HiddenConditions()
        {
            foreach (var action in Scene.Actions)
            foreach (var id in action.Requires.Concat(action.Forbids).Append(action.Inspection?.Fact).OfType<string>())
                if (plan.Facts.TryGetValue(id,out var f) && f.KnownTo.Count != 0 &&
                    !f.KnownTo.Contains(Scene.ViewpointId) && f.Fixture == null && f.Relationship == null &&
                    !FactVisibility.ForViewpoint(f,Scene)) yield return id;
        }

        private StoryAction? Job() => Options.FirstOrDefault(a => a.Timing?.Activity != null &&
            a.Minutes >= 2 && ActivityProgress.Latest(Save.State,Scene.ViewpointId,Scene.Id,a.Id) == null &&
            Options.Count(other => other.Timing?.Activity == a.Timing.Activity) == 1);

        private MessageRecord? Instruction()
        {
            var state = Save.State;
            var incoming = state.SocialHistory.LastOrDefault(s => s.Revision == state.Revision &&
                s.Message?.RecipientStatus == "understood" && s.Message.Recipient == Scene.ViewpointId)?.Message;
            if (incoming == null || incoming.Text.Length > 300) return null;
            var words = StoryEngine.MatchText(incoming.Text);
            return new[] { "look under ", "look inside ", "look beneath ", "inspect ", "check under " }
                .Any(prefix => words.StartsWith(prefix,StringComparison.Ordinal)) ? incoming : null;
        }

        private (MessageOperation Reply,string Before,string After)? DifferentQuestions()
        {
            foreach (var edit in Options.Select(o => o.Message).OfType<MessageOperation>().Where(m => m.Kind == "revise"))
            {
                var old = Save.State.SocialHistory.LastOrDefault(c => c.Message?.Id == edit.Id)?.Message;
                if (old?.SenderStatus != "drafted" || edit.Text == null) continue;
                var first = old.Intent ?? Correspondence.IntentOf(old.Text);
                var second = edit.Intent ?? Correspondence.IntentOf(edit.Text);
                if (first == second || first is "information" or "promise" || second is "information" or "promise") continue;
                foreach (var e in plan.EventRules.Values.Where(e => e.Initiative?.MessageId == edit.Id))
                    if (plan.Scenes[e.SiteSceneId].Actions.Find(a => a.Id == e.Initiative!.ResponseId)?.Message is
                        { Kind:"answer" } reply) return (reply,first,second);
            }
            return null;
        }

        private TeamState? OpenRole()
        {
            foreach (var action in Options)
            {
                if (action.Team is not { Kind:"contribute" } op) continue;
                var role = Save.State.SocialHistory.LastOrDefault(s => s.ActorId == Scene.ViewpointId &&
                    s.Team?.Project == op.Project && s.Team.Role == op.Role)?.Team;
                if (role?.Status == "accepted" && (role.Deadline != null || role.UntilFact != null ||
                    StoryEngine.MatchText(role.Task).StartsWith("hold ",StringComparison.Ordinal))) return role;
            }
            return null;
        }

        public void GatherConsequences(Action<string> record)
        {
            if (HiddenConditions().Any()) record("hidden-outcomes");
            if (Job() != null) { record("elapsed-work"); record("repeat-work"); }
            if (DifferentQuestions() != null) record("reply-meaning");
            if (OpenRole() != null) record("role-expiry");
            if (Instruction() != null) record("instructions");
            if (CharacterReality.Requires20(Scene.World?.Reality) &&
                Scene.World!.Reality!.Impressions.Any(c => c.ActionId != null && Options.Any(a => a.Id == c.ActionId)))
                record("inferences");
        }

        private async Task<(string Code,string? Failure,object? Result)> CheckConsequenceAsync(
            string kind,SavedRun copy,CancellationToken token)
        {
            var book = edition.Book;
            var original = copy.State;
            var actor = Scene.ViewpointId;
            static InvalidOperationException Missing() => new("This test no longer has its original opportunity.");
            switch (kind)
            {
                case "hidden-outcomes":
                {
                    var guards = HiddenConditions().Distinct().Take(8).ToList();
                    if (guards.Count == 0) throw Missing();
                    string Menu(Reading s) => Fingerprint(new
                    {
                        suggested=StoryEngine.Suggest(book,s).Select(a => a.Label),
                        choices=StoryEngine.Available(book,s).Select(a => new { a.Id,a.Label,a.Minutes }),
                        passage=SceneContinuity.Passage(Scene,s)
                    });
                    var visible = Menu(original);
                    foreach (var id in guards)
                    {
                        var facts = new HashSet<string>(original.Facts);
                        if (!facts.Remove(id)) facts.Add(id);
                        var unseen = original with { Facts=[..facts.Order(StringComparer.Ordinal)] };
                        if (visible != Menu(unseen))
                            return ("private-knowledge","Changing a fact private to another character alters the current menu. Offer a check and reveal its result afterwards.",null);
                    }
                    return (kind,null,visible);
                }
                case "elapsed-work":
                case "repeat-work":
                {
                    var action = Job() ?? throw Missing();
                    if (kind == "repeat-work")
                    {
                        var done = StoryEngine.Apply(book,original,action.Id);
                        if (done.Turns[^1].ActionId == action.Id && done.SceneId == Scene.Id &&
                            ActivityProgress.Latest(done,actor,Scene.Id,action.Id)?.Abandoned != true &&
                            StoryEngine.Available(book,done).Any(a => a.Id == action.Id))
                            return (kind,"A completed job can be repeated immediately. Check its completion record or supply a witnessed reset.",null);
                        return (kind,null,done.Minute);
                    }
                    int at = action.Minutes / 2;
                    var half = await PreviewNavigation.AdvanceAsync(edition,copy,null,
                        $"Keep {action.Timing!.Activity} until someone arrives, up to {at} minutes.",()=>null);
                    int elapsed = half.State.Minute-original.Minute;
                    var remaining = StoryEngine.Available(book,half.State).FirstOrDefault(a=>a.Id == action.Id);
                    var progress = ActivityProgress.Latest(half.State,actor,Scene.Id,action.Id);
                    if (elapsed < 1 || elapsed > at || progress?.Abandoned != true &&
                        (progress == null || progress.MinutesWorked != elapsed || progress.Remaining != action.Minutes-elapsed ||
                         remaining != null && remaining.Minutes != progress.Remaining))
                        return (kind,"An interrupted job lost work or changed its remaining duration. Check the saved phase and elapsed minutes.",null);
                    if (remaining != null && progress?.Abandoned != true)
                    {
                        var resumed = StoryEngine.Apply(book,half.State,action.Id);
                        if (resumed.Turns[^1].ActionId == action.Id && resumed.Minute-original.Minute != action.Minutes)
                            return (kind,"A resumed job charged a different duration from uninterrupted work.",null);
                    }
                    return (kind,null,progress);
                }
                case "reply-meaning":
                {
                    var pair = DifferentQuestions() ?? throw Missing();
                    var a = Correspondence.ResponseText(pair.Reply,pair.Before);
                    var b = Correspondence.ResponseText(pair.Reply,pair.After);
                    return (kind,StoryEngine.MatchText(a) == StoryEngine.MatchText(b)
                        ? "Revising the purpose of a question left the automatic answer unchanged. Review the reply for each intent." : null,
                        new { pair.Before,pair.After,a,b });
                }
                case "role-expiry":
                {
                    var role = OpenRole() ?? throw Missing();
                    bool Offered(Reading s) => StoryEngine.Available(book,s).Any(a => a.Team?.Project == role.Project &&
                        a.Team.Role == role.Role && a.Team.Kind is "contribute" or "withdraw");
                    if (role.UntilFact is { } id && Offered(original with { Facts=[..original.Facts.Append(id).Distinct()] }))
                        return (kind,"An assignment still permits work after its purpose has ended.",null);
                    var deadline = role.Deadline ?? Math.Min(int.MaxValue,original.Minute+(long)(book.Calendar?.MinutesPerDay ?? 1440));
                    var later = original;
                    for (int i=0; i<8 && later.Minute < deadline; i++)
                    {
                        token.ThrowIfCancellationRequested();
                        later = PhysicalItems.Wait(book,later,$"wait {Math.Min(1440,deadline-later.Minute)} minutes")
                            ?.State ?? throw Missing();
                    }
                    if (later.Minute >= deadline && Offered(later) && (role.Deadline != null || role.UntilFact == null))
                        return (kind,role.Deadline == null
                            ? "A temporary holding task still works a day later. Review whether the assignment needs a deadline."
                            : "The original assignment still permits work after its deadline. Require fresh agreement.",null);
                    return (kind,null,later.Minute);
                }
                case "instructions":
                {
                    var message = Instruction() ?? throw Missing();
                    var request = message.Text.Split([" before "," after "],StringSplitOptions.None)[0].TrimEnd('.','!');
                    bool available = StoryEngine.MatchAction(Options,request) != null ||
                        GoalPlanning.Next(book,original,request,Options) != null;
                    if (!available)
                    {
                        try
                        {
                            await PreviewNavigation.AdvanceAsync(edition,copy,null,request,()=>null);
                            available = true;
                        }
                        catch (ClarificationNeeded e) { available = e.Options.Count != 0; }
                        catch (InvalidOperationException) { }
                    }
                    return (kind,available ? null :
                        "An understood inspection instruction has no usable action or known route. Check the location and wording.",available);
                }
                case "inferences":
                {
                    var rules = Scene.World?.Reality ?? throw Missing();
                    var clues = rules.Impressions.Where(i => i.ActionId != null && i.ObserverId == actor)
                        .OrderBy(i => rules.Deductions.Any(d => d.ContraryClue == i.Key)).Take(12).ToArray();
                    var branch = original;
                    int checkedCount=0;
                    foreach (var clue in clues)
                    {
                        token.ThrowIfCancellationRequested();
                        if (!StoryEngine.Available(book,branch).Any(a => a.Id == clue.ActionId && a.To == null)) continue;
                        branch = StoryEngine.Apply(book,branch,clue.ActionId!);
                        if (branch.SceneId != Scene.Id) break;
                        foreach (var deduction in rules.Deductions.Where(d => d.ActorId == actor))
                        {
                            var receipt = branch.ExperienceHistory.FindLast(e => e.ActorId == actor && e.Key == deduction.Key &&
                                e.SceneId == Scene.Id && e.Kind == "deduction");
                            bool confirmed = receipt?.State == "confirmed" && !(receipt.Expires <= branch.Minute);
                            if (confirmed != CharacterReality.Supported(Scene,branch,actor,deduction.Key))
                                return (kind,"A recorded conclusion disagrees with its surviving evidence. Recheck dependent conclusions after corrections.",null);
                            checkedCount++;
                        }
                    }
                    if (checkedCount == 0) throw Missing();
                    return (kind,null,checkedCount);
                }
                default: throw new InvalidDataException("Unknown consequence test.");
            }
        }
    }
}
