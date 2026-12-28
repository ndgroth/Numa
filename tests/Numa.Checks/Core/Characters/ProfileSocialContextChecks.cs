using System.Text.Json;
using Numa.Core;

namespace Numa.Checks;

internal static class ProfileSocialContextChecks
{
    internal static void Run()
    {
        PeerReports();
        Loans();
        Witnesses();
        Console.WriteLine("Passed observer-specific estimates, retractions, direct witnesses, resource use and returned loans.");
    }

    private static Reading Reload(Reading state) =>
        JsonSerializer.Deserialize<Reading>(JsonSerializer.SerializeToUtf8Bytes(state))!;

    private static void PeerReports()
    {
        const string privateInterpretation = "Rex has hidden the register.";
        const string said = "Rex was present.";
        var praise = new ConversationBeat("vela", "ori", "whisper", said) { Intent = "vouch", AboutId = "rex" };
        var book = SocialDynamicsChecks.Edition(23, new SocialRules
        {
            Profiles = [new("ori", "language", "Ori can interpret the high register.")
                { Communication = new() { Speaks = ["High"], Understands = ["High"] } }],
            Conversations = [
                new("vote", "attendance", [praise]) { ActionId = "help", Repeat = true },
                new("charge", "attendance", [praise with { Intent = "accuse", Text = "Rex was not present." }])
                    { ActionId = "listen" },
                new("correct", "attendance", [praise with { Intent = "correct", AboutId = null }]) { ActionId = "push" },
                new("estimate", "purpose", [new("vela", "ori", "whisper", "Who took the register?")
                    { Inference = new("vela", "purpose", privateInterpretation) { AboutId = "rex", Aspect = "belief" } }])
                    { ActionId = "offer" }]
        }).WithProfileBaseline([]);
        Reading Apply(Reading state, string action) => StoryEngine.Apply(book, state, action);
        var start = Apply(StoryEngine.Start(book), "study");
        var first = Apply(start, "help");
        var twice = Apply(Reload(first), "help");
        var charge = Apply(start, "listen");
        var withdrawn = Apply(Reload(charge), "push");
        int? Opinion(Reading state, string actor = "ori") =>
            ProfileTimeline.SocialInfluence(book, state, actor, "rex").Reputation;
        Check.That(Opinion(start) == null && Opinion(first) > 50 && Opinion(first) == Opinion(twice) &&
            Opinion(first, "tam") == null && Opinion(charge) < 50 && Opinion(withdrawn) == null,
            "An accusation, endorsement and correction affect only their listeners. The same source cannot vote twice.");
        var noReceipt = first with { CharacterMemories = first.CharacterMemories
            .Where(m => m.Kind != "heard-from" || m.CharacterId != "ori").ToList() };
        Check.That(Opinion(noReceipt) == null && Opinion(first with { ProfileInfluences = [new("ori", "rex", true)] }) == null,
            "A social ledger entry cannot replace the original hearing or enable a disabled relationship.");

        var privateView = Apply(start, "offer");
        var minds = ProfileTimeline.SocialContext(book, privateView, "ori", "vela").Minds;
        var stranger = ProfileTimeline.SocialContext(book, privateView, "tam", "vela").Minds;
        Check.That(minds is [{ AboutId: "rex", Aspect: "belief", Confidence: > 0 }] && stranger.Count == 0 &&
            minds.SequenceEqual(ProfileTimeline.SocialContext(book, Reload(privateView), "ori", "vela").Minds) &&
            !JsonSerializer.Serialize(minds).Contains(privateInterpretation, StringComparison.Ordinal) &&
            KnowledgeHistory.Preferred(privateView, "ori", "purpose") == null,
            "A second-order interpretation stays with its listener and never discloses another person's thoughts as fact.");
    }

    private static void Loans()
    {
        var book = ProfileMemoryChecks.Room();
        var scene = book.Scenes[0];
        scene.Possessions.AddRange([new("token", "brass token", "sol"), new("glass", "spyglass", "liv")]);
        scene.Actions.AddRange([
            new() { Id = "borrow", Label = "Exchange the token for a loan", Passage = "Liv lends Sol the spyglass.",
                Exchange = new("liv", "token", "glass", BorrowReceived: true) },
            new() { Id = "seek", Label = "Ask Liv for help", Passage = "Sol asks for help." },
            new() { Id = "watch", Label = "Use the spyglass", Passage = "Sol studies the horizon.",
                Object = new("glass", "carried") },
            new() { Id = "return", Label = "Return the spyglass", Passage = "Sol gives it back.",
                Handoff = new("glass", "sol", "liv") }
        ]);
        book = book.WithProfileBaseline([]);
        var start = StoryEngine.Start(book);
        var loan = StoryEngine.Apply(book, start, "borrow");
        var used = StoryEngine.Apply(book, Reload(loan), "watch");
        var returned = StoryEngine.Apply(book, used, "return");
        bool RanksSupport(Reading s) => ProfileTimeline.ExplainChoice(book, s, "seek")?.Contributions
            .Any(c => c is { Trait: "observedReliance", TargetId: "liv", Adjustment: > 0 }) == true;
        Check.That(!RanksSupport(loan) && RanksSupport(used) && !RanksSupport(returned),
            "Only demonstrated reliance adds weight to seeking help. Returning the item removes that reason.");
        int? Need(Reading s) => ProfileTimeline.SocialInfluence(book, s, "sol", "liv").Reliance;
        var missing = used with { CharacterMemories = used.CharacterMemories.Where(m => m.Kind != "loaned-item").ToList() };
        Check.That(Need(start) == null && Need(loan) > 0 && Need(used) > Need(loan) && Need(returned) == null &&
            ProfileTimeline.SocialInfluence(book, used, "sol", "liv").RevisionFor("reliance") == used.Revision &&
            ProfileTimeline.SocialInfluence(book, used, "liv", "sol").RevisionFor("leverage") == loan.Revision &&
            Need(missing) == null && ProfileTimeline.SocialInfluence(book, used, "liv", "sol").Leverage == Need(loan) &&
            ProfileTimeline.SocialContext(book, used, "liv", "sol").Dependencies is [{ Kind: "Outstanding loan" }] &&
            ProfileTimeline.SocialInfluence(book, used, "liv", "sol").Reliance == null &&
            ProfileTimeline.Active(book, used, "sol", "liv").Directed("submissiveness") == null,
            "A current, used loan changes practical reliance. Neither private possessions nor a returned loan confer control.");
    }

    private static void Witnesses()
    {
        var book = ProfileMemoryChecks.Room(true).WithProfileBaseline([]);
        var start = StoryEngine.Start(book);
        Reading Say(Reading s, string words) => CharacterDialogue.Speak(book, s, "liv", words, null).State;
        var slight = Say(start, "You idiot.");
        var missed = slight with { CharacterMemories = slight.CharacterMemories.Where(m => m.CharacterId != "kim").ToList() };
        int? Witness(Reading state) => ProfileTimeline.SocialInfluence(book, state, "kim", "sol").Reputation;
        Check.That(Witness(slight) < 50 && Witness(Reload(slight)) == Witness(slight) &&
            Witness(missed) == null && Witness(Say(start, "I refuse.")) == null &&
            ProfileTimeline.Active(book, slight, "kim", "sol").Directed("resentment") == null,
            "A direct witness can judge an insult without acquiring the recipient's grievance. Refusal supplies no such signal.");
        var question = Say(start, "What happened to the chart?");
        var again = Say(question, "What happened to the chart?");
        Check.That(ProfileTimeline.SocialContext(book, again, "liv", "sol").Minds.Count > 0 &&
            ProfileTimeline.SocialContext(book, again, "kim", "sol").Minds.Count == 0,
            "Repeating a question can inform the actual recipient's interpretation.");
    }
}
