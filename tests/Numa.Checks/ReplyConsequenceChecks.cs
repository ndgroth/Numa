using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static partial class ReplyConsequenceChecks
{
    private const string Offer = "I will check the gate within 20 minutes,";
    private const string Answer = "I will stay with you,";
    private const string First = "Morgan waited at the gate. Kit took the lantern. The two languages were English and Beacon.";
    private const string Reunion = "Kit and Morgan stood together at the gate.";
    private static readonly ImportedBook Source = new("lock.md", "lock-hash", 1,
        [new(1, "The lock", [new("p1", 1, 1, First), new("p2", 1, 1, "“Can you help?” Morgan asked."),
            new("p3", 1, 1, "“Do it yourself,” Kit replied. The water rose.")]),
         new(2, "The crossing", [new("p4", 1, 1, Reunion)]),
         new(3, "The bridge", [new("p5", 1, 1, Reunion)])], []);

    private static StudioDraft Draft()
    {
        var draft = FullBookCompiler.CreateDraft(Source, new("The lock", "Writer", "", ["Kit", "Morgan"]));
        var roles = draft.Cast.Where(c => c.Id != FullBookCompiler.BaselineId).ToArray();
        var scenes = draft.Scenes.Where(s => s.Viewpoint == FullBookCompiler.BaselineId).ToList();
        foreach (var actor in roles)
        foreach (var chapter in new[] {2, 3})
        {
            var other = roles.Single(p => p.Id != actor.Id);
            var cue = new StudioEvidence("p" + (chapter + 2), Reunion);
            scenes.Add(new(100 * chapter, chapter, actor.Id, "The crossing", "The gate", Reunion,
                [other.Id], [], [cue], [], [new("Check the gate", "The latch held.", "", null, null, "", ""),
                    new("Leave the lock", "They walked away.", "", null, null, "", "")])
                { Participants = [new(other.Id, true, null, [cue]) { HearsSpeech = true, CanConverse = true }] });
        }
        return draft with { Scenes = scenes };
    }

    private static PublishedBook Compile(string root, string name, StudioDraft draft)
    {
        string path = Path.Combine(root, name);
        EditionCompiler.Write(path, "lock", "1.0", "The lock", "Writer", draft, Source,
            draft.Scenes.Select(s => s.Viewpoint).Distinct().ToArray());
        return BookCatalog.LoadEditionFolder(path).Edition;
    }

    private static Reading Reply(PublishedBook edition, int choice)
    {
        var scene = edition.Book.Scenes.Single(s => s.ReplyReturn != null);
        var start = edition.StartReading("as-source-narrator");
        var open = StoryEngine.Apply(edition.Book, start, scene.ReplyReturn!.EntryAction, scene.SourceEntryOffset);
        return Reload(StoryEngine.Apply(edition.Book, open, scene.Actions[choice].Id));
    }

    private static Reading Reload(Reading state) => JsonSerializer.Deserialize<Reading>(JsonSerializer.Serialize(state))!;

    internal static async Task RunAsync(string root)
    {
        Terms();
        var draft = Draft();
        var place = new ManuscriptDialogue(draft, Source).Scan().Single().Reply.Opportunity!;
        var (listener, speaker) = (place.Speaker, place.Respondent);
        var reviewed = ReplyScenes.Approve(draft, place, "Stand by Morgan", Answer, new("rebuff", "support"));
        var edition = Compile(root, "reactions", reviewed);
        var rejected = Reply(edition, 0);
        var helped = Reply(edition, 1);
        Check.That(SocialDynamics.Attitude(rejected, listener, speaker) is { Trust: -1, Suspicion: 1, Resentment: 1 } &&
            SocialDynamics.Attitude(helped, listener, speaker) is { Trust: 1, Loyalty: 1 } &&
            SocialDynamics.Attitude(helped, speaker, listener) == new SocialAttitude() &&
            !helped.CharacterMemories.Any(m => m.Item.Contains("yourself")) &&
            helped.CharacterMemories.All(m => m.CharacterId == speaker || m.CharacterId == listener) &&
            Negotiations.Known(helped, listener).Count == 0, "directional reactions and no implicit commitments");
        var original = reviewed.ApprovedReplies!.Single();
        var legacy = Compile(root, "private", reviewed with { ApprovedReplies = [original with { Consequences = null }] });
        var old = Reply(legacy, 0);
        Check.That(legacy.Book.FormatVersion == 26 && old.SocialHistory.Count == 0 && old.CharacterMemories.Count == 0,
            "preserve old speaker-only approvals");
        var profiles = reviewed.Cast.Select(c => c.Id == FullBookCompiler.BaselineId ? c :
            c with { Communication = [new(new() { Speaks = [c.Id == listener ? "English" : "Beacon"] },
                new("p1", First))] }).ToList();
        var barrier = Reply(Compile(root, "unfamiliar", reviewed with { Cast = profiles }), 1);
        Check.That(barrier.CharacterMemories.Count(m => m.Kind == "unfamiliar-speech") == 2 &&
            barrier.CharacterMemories.All(m => m.CharacterId != listener || m.Item != Answer) && barrier.SocialHistory.Count == 0,
            "hearing an unfamiliar language never supplies a quote, relationship or agreement");
        var offers = ReplyScenes.Approve(draft, place, "Offer to check the gate", Offer, new("unheard", "offer"));
        var negotiation = Compile(root, "offers", offers);
        var missed = Reply(negotiation, 0);
        var offered = Reply(negotiation, 1);
        Check.That(missed.CharacterMemories.Where(m => m.Item.Contains("yourself")).ToArray() is
            [{ CharacterId: var owner, Confidential: true, Kind: "unshared-speech" }] && owner == speaker &&
            missed.SocialHistory.Count == 0 &&
            Negotiations.Known(offered, listener) is [{ Status: "offered", Terms: "check the gate", Deadline: 20 }] &&
            Negotiations.Known(offered, FullBookCompiler.BaselineId).Count == 0 &&
            SocialDynamics.Attitude(offered, listener, speaker) == new SocialAttitude(), "a private offer awaits a decision");
        foreach (string invalid in new[] { "I might go.", "I will go if possible.", "I will try to help.",
            "I will agree or leave.", "I will arrive within 0 minutes.", "I will arrive by dawn.", "Will I help?" })
            Check.Throws<InvalidDataException>(() => ReplyScenes.Approve(draft, place, "Offer", invalid,
                new("remember", "offer")), "reject ambiguous undertaking " + invalid);
        Console.WriteLine("Passed listener-only trust, rebuffs, unheard replies, explicit offers and format 26 compatibility.");
        var supportive = Meet(edition, helped, listener);
        var wounded = Meet(edition, rejected, speaker);
        var alone = Meet(negotiation, missed, speaker);
        Check.That(CharacterRecall.For(negotiation.Scene(alone.SceneId), alone).Any(s => s.Contains("yourself")) &&
            !CharacterRecall.For(negotiation.Scene(alone.SceneId), alone, conversationWith: listener)
                .Any(s => s.Contains("yourself")), "an unheard answer remains private in future conversation");
        var longHistory = supportive with { SocialHistory = [.. supportive.SocialHistory, .. Enumerable.Range(0, 600)
            .Select(i => new SocialChange(supportive.Revision, supportive.SceneId, "question-" + i, listener, speaker, "question"))] };
        Check.That(StoryEngine.Available(edition.Book, longHistory).Any(a => a.IsReplyFollowUp),
            "unrelated receipts in a long book do not erase the opportunity to help");
        Check.That(SocialDynamics.Visible(edition.Book, edition.Scene(supportive.SceneId), supportive).Any(s => s.Contains(Answer)) &&
            !SocialDynamics.Visible(edition.Book, edition.Scene(supportive.SceneId), supportive).Any(s => s.Contains("yourself")),
            "reunion reminders use only the words actually heard");
        var returned = await ChooseAsync(edition, supportive, "reciprocate");
        var apology = await ChooseAsync(edition, wounded, "apologize");
        Check.That(SocialDynamics.Attitude(returned, speaker, listener).Trust == 1 &&
            SocialDynamics.Attitude(apology, listener, speaker) is { Trust: -1, Resentment: 0, Suspicion: 0 },
            "help can be returned and an apology eases resentment without resetting trust");
        var deciding = Meet(negotiation, offered, listener);
        var accepted = await ChooseAsync(negotiation, deciding, "accept");
        var declined = await ChooseAsync(negotiation, deciding, "decline");
        Check.That(Negotiations.Known(accepted, speaker).Single().Status == "accepted" &&
            Negotiations.Known(declined, speaker).Single().Status == "declined" &&
            Negotiations.Known(deciding, speaker).Single().Status == "offered", "one offer can have independent futures");
        var rejoin = StoryEngine.Available(negotiation.Book, accepted).Single(ReadingControls.Rejoin);
        var next = StoryEngine.Apply(negotiation.Book, accepted, rejoin.Id);
        var ready = Enter(negotiation, next, speaker);
        var inspect = StoryEngine.Available(negotiation.Book, ready).Single(a => a.Label == "Check the gate");
        var completed = Reload(StoryEngine.Apply(negotiation.Book, ready, inspect.Id));
        Check.That(Negotiations.Known(completed, listener).Single().Status == "fulfilled" &&
            SocialDynamics.Attitude(completed, listener, speaker).Trust == 1, "the creditor witnesses the promised action");
        var deadline = await PreviewNavigation.AdvanceAsync(negotiation, PreviewNavigation.Open(negotiation, deciding),
            null, "wait 21 minutes", () => null);
        Check.That(deadline.State.Minute == 20 && StoryEngine.Available(negotiation.Book, deadline.State)
            .Count(a => a.IsReplyFollowUp) == 2, "stop at the exact deadline with one last chance to decide");
        var expired = (await PreviewNavigation.AdvanceAsync(negotiation, deadline, null, "wait 1 minute", () => null)).State;
        Check.That(Negotiations.Known(expired, listener).Single().Status == "expired" &&
            !StoryEngine.Available(negotiation.Book, expired).Any(a => a.IsReplyFollowUp),
            $"an unanswered offer expires without a broken promise, at minute {expired.Minute} " +
            $"the status is {Negotiations.Known(expired, listener).Single().Status}");
        var masked = supportive with { ExperienceHistory = [new(supportive.Revision, supportive.Minute, supportive.SceneId,
            listener, "stranger", "identity", "unknown", "A stranger") { SubjectId = speaker }] };
        var missing = supportive with { CharacterMemories = supportive.CharacterMemories
            .Where(m => m.CharacterId != speaker).ToList() };
        var reverseMask = supportive with { ExperienceHistory = [masked.ExperienceHistory.Single() with
            { ActorId = speaker, SubjectId = listener }] };
        var changed = supportive with { CharacterMemories = supportive.CharacterMemories
            .Select(m => m.Item == Answer ? m with { Item = "Different words" } : m).ToList() };
        var confidential = supportive with { CharacterMemories = supportive.CharacterMemories
            .Select(m => m.CharacterId == speaker && m.Item == Answer ? m with { Confidential = true } : m).ToList() };
        var mismatched = supportive with { Turns = supportive.Turns.Select(t =>
            t.ActionId == helped.SocialHistory.Last().Key ? t with { ActionId = "other" } : t).ToList() };
        foreach (var blocked in new[] { masked, reverseMask, missing, changed, confidential, mismatched })
            Check.That(StoryEngine.Available(edition.Book, blocked).All(a => !a.IsReplyFollowUp) &&
                !SocialDynamics.Visible(edition.Book, edition.Scene(blocked.SceneId), blocked).Any(s => s.Contains(Answer)),
                "a masked or forgotten participant cannot prompt shared recall");
        MultipleReplies(root);
        await ReunionsAsync(edition, negotiation, helped, rejected, offered, accepted, listener, speaker);
        await CounteroffersAsync(new BookCatalog(Path.Combine(root,"offers")), negotiation, deciding, listener, speaker);
        await DirectRecallAsync(edition, supportive, negotiation, alone, deciding, masked, listener, speaker);
        Console.WriteLine("Passed reunion recall, reciprocal help, repair, agreement forks, witnessed fulfillment and expiry.");
    }

    private static Reading Meet(PublishedBook book, Reading state, string actor)
    {
        var forward = StoryEngine.Available(book.Book, state).Single(ReadingControls.Continue);
        return Enter(book, StoryEngine.Apply(book.Book, state, forward.Id), actor);
    }

    private static Reading Enter(PublishedBook book, Reading state, string actor)
    {
        var entry = StoryEngine.Available(book.Book, state).Single(a => a.To != null &&
            book.Scene(a.To).ViewpointId == actor && a.Id.StartsWith("enter-"));
        return Reload(StoryEngine.Apply(book.Book, state, entry.Id));
    }

    private static async Task<Reading> ChooseAsync(PublishedBook book, Reading state, string kind)
    {
        var menu = StoryEngine.Suggest(book.Book, state);
        var choice = menu.SingleOrDefault(a => a.IsReplyFollowUp && a.Id.EndsWith("." + kind));
        Check.That(choice != null && menu.Count <= 4 && menu.Any(a => a.To != state.SceneId),
            $"offer {kind} alongside a way forward. Menu was " + string.Join(", ", menu.Select(a => a.Label)));
        var preview = PreviewNavigation.Open(book, state);
        var result = await PreviewNavigation.AdvanceAsync(book, preview, choice!.Id, null, () => null);
        var restored = Reload(result.State);
        Check.That(result.Moments[^1].Text.Contains(choice.Passage) &&
            !StoryEngine.Available(book.Book, restored).Any(a => a.IsReplyFollowUp), "close the follow-up after one response");
        Check.Throws<InvalidOperationException>(() => StoryEngine.Apply(book.Book, restored, choice.Id), "reject replay");
        return restored;
    }
}
