using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class DecisionGateChecks
{
    private const string Topic = "private-workshop-topic";
    private const string Evidence = "Private production note";

    internal static async Task RunAsync()
    {
        var temp = Directory.CreateTempSubdirectory("numa-journal-gates-");
        try
        {
            var book = Workshop();
            var catalog = await SocialDynamicsChecks.CouncilCatalogAsync(temp.FullName, book);
            using var provider = new ProviderStub();
            using var http = new HttpClient(provider);
            var (writer, menus) = ProviderStub.Services(http, false);
            var reader = new ReaderLibrary(catalog, new MemoryStore(), new TestIdentity("workshop"), writer, menus);
            var view = await reader.StartAsync(book.Id);
            foreach (var id in new[]
            {
                "drill", "drill", "drill", "perform", "slow", "study",
                "load", "reset", "load", "load", "lift", "read", "lift",
                "accept", "cancel", "accept", "deliver", "visit", "ring", "join"
            })
            {
                var action = book.Scenes.SelectMany(s => s.Actions).Single(a => a.Id == id);
                view = view.Choices.Any(c => c.Id == id)
                    ? await reader.ChooseAsync(view.Id, view.Revision, id, view.SubmissionId)
                    : await reader.CustomAsync(view.Id, view.Revision, action.Label, view.SubmissionId);
            }
            var restored = await reader.GetAsync(view.Id);
            var journal = reader.ReviewDecisions(restored);
            static int[] Earlier(DecisionJournal journal, int turn) =>
                journal.Trace(turn).Steps.Where(s => s.Turn < turn).Select(s => s.Turn).ToArray();
            Check.That(Earlier(journal, 4).SequenceEqual([2]) && Earlier(journal, 6).SequenceEqual([5]),
                "Practice links the crossing in either direction, without crediting a redundant rehearsal.");
            Check.That(Earlier(journal, 11).SequenceEqual([9]) && Earlier(journal, 13).Length == 0,
                "A reset replaces the old threshold and a later observation cannot establish it.");
            Check.That(Earlier(journal, 17).SequenceEqual([16]) && Earlier(journal, 18).SequenceEqual([16]),
                "Only the return to the required stage supports delivery. Changing its status does not establish it again.");
            var pursuit = journal.Trace(20);
            Check.That(Earlier(journal, 20).SequenceEqual([1, 7, 19]) &&
                pursuit.Steps.Last().OtherCauses.Count == 2 &&
                pursuit.Steps.All(s => !s.Reason.Contains(Topic) && !s.Title.Contains(Topic)) &&
                journal.Trace(17).Steps.All(s => !s.Reason.Contains(Evidence) && !s.Title.Contains(Evidence)),
                "A pursuit cites distinct decisions across two scenes without exposing the private topic or evidence.");

            var row = restored.Snapshot!;
            var causes=ReadingKnowledge.Causes(restored.ReadingEdition!,row.Save);
            Check.That(causes.CausesOf(11).SequenceEqual([9]) && causes.ConsequencesOf(16).Contains(17) &&
                !causes.ConsequencesOf(14).Contains(17) && causes.Weight(16)>0 &&
                causes.Recent.All(e=>!e.Reason.Contains(Topic) && !e.Reason.Contains(Evidence)),
                "The memory index crossed a reset, lost a cause or exposed private evidence.");
            var state = row.Save.State;
            DecisionJournal Inspect(Reading altered) => reader.ReviewDecisions(restored with
                { Snapshot = row with { Save = row.Save with { State = altered } } });
            Check.That(Earlier(Inspect(state with { SituationHistory = state.SituationHistory.Select(s =>
                s.Revision == 9 ? s with { Cause = SituationCause.Event } : s).ToList() }), 11).Length == 0,
                "An automatic event cannot be credited to a decision on the same turn.");
            Check.That(Earlier(Inspect(state with { Progress = state.Progress.Select(s => s.Revision == 16 ?
                s with { Change = s.Change with { KnownTo = [] } } : s).ToList() }), 17).Length == 0,
                "An unseen stage does not restore an older decision as its cause.");
            var moments = row.Save.Moments.ToList();
            moments[18] = moments[18] with { ViewpointId = "other" };
            var switched = reader.ReviewDecisions(restored with
                { Snapshot = row with { Save = row.Save with { Moments = moments } } });
            Check.That(switched.Trace(20).Steps is [{ Turn: 20 }],
                "A different viewpoint cannot supply one of the distinct voluntary choices.");
        }
        finally { temp.Delete(true); }
        Console.WriteLine("Passed journal tracing of practice, conditions, stages and distinct voluntary decisions.");
    }

    private static BookEdition Workshop() => new()
    {
        Id = "workshop", Title = "The new apprentice", Edition = "1.0", FormatVersion = 12,
        Author = "Writer", Cover = "cover.png", Description = "A morning in the workshop.", StartScene = "mill",
        NarrativeStyle = new() { Tense = "Present", Perspective = "First person", Tone = "Quiet" }, IncidentalPolicy = new(),
        Situations = [new("weight", "protagonist", "Weight") { InitialValue = 0, Minimum = 0 }],
        Arcs = [new() { Id = "order", Title = "The commission", ReaderVisible = true,
            Beats = [new() { Id = "offered", Title = "A request", Scenes = ["mill"] }] }],
        Scenes =
        [
            new() { Id = "mill", Title = "The mill", ViewpointName = "Jo", Chapter = 1, Location = "Workroom",
                Passage = "The hammer rests beside the new bell.",
                World = new() { Development = [new("beat", "ability", "I miss the beat.", "I keep time.")
                    { Threshold = 2, Experiences = [new("drill", 1), new("slow", -2)], Before = ["study"], After = ["perform"] }] },
                Actions =
                [
                    new() { Id = "drill", Label = "Rehearse the beat", Passage = "I tap the bench.", Topic = Topic },
                    new() { Id = "perform", Label = "Perform the rhythm", Passage = "The notes run together." },
                    new() { Id = "slow", Label = "Slow the rhythm", Passage = "My hands lose their place." },
                    new() { Id = "study", Label = "Study the score", Passage = "I count the bars." },
                    new() { Id = "load", Label = "Add a weight", Passage = "The hook drops.", Topic = Topic,
                        SituationChanges = [new("weight") { Delta = 1 }] },
                    new() { Id = "reset", Label = "Empty the hook", Passage = "The hook rises.",
                        SituationChanges = [new("weight") { Set = 0 }] },
                    new() { Id = "lift", Label = "Lift the bell", Passage = "The bell rises.",
                        SituationRequires = [new("weight") { AtLeast = 1 }] },
                    new() { Id = "read", Label = "Check the scale", Passage = "I read the mark.",
                        SituationChanges = [new("weight") { Observe = true }] },
                    new() { Id = "accept", Label = "Accept the order", Passage = "I sign the slip.",
                        ArcChanges = [new("order", "accepted", "progress", Evidence)
                            { KnownTo = ["protagonist"], ReaderLabel = "I accepted the order." }] },
                    new() { Id = "cancel", Label = "Cancel the order", Passage = "I tear up the slip.",
                        ArcChanges = [new("order", "cancelled", "setback")
                            { KnownTo = ["protagonist"], ReaderLabel = "I cancelled the order." }] },
                    new() { Id = "deliver", Label = "Deliver the order", Passage = "I hand over the bell.",
                        ArcRequires = [new("order", "accepted")],
                        ArcChanges = [new("order", "accepted", "resolved")
                            { KnownTo = ["protagonist"], ReaderLabel = "I delivered the order." }] },
                    new() { Id = "visit", Label = "Visit the hall", To = "hall", Passage = "I climb the stairs.",
                        ArcRequires = [new("order", "accepted")] }
                ] },
            new() { Id = "hall", Title = "The hall", ViewpointName = "Jo", Chapter = 2, Location = "Gallery",
                Passage = "A bell hangs in the gallery.", Actions =
                [
                    new() { Id = "ring", Label = "Ring the bell", Passage = "The bell sounds.", Topic = Topic },
                    new() { Id = "join", Label = "Join the guild", Passage = "I take my seat.", To = "end", Pursuit = new(Topic, 3, 2) },
                    new() { Id = "leave", Label = "Leave the hall", Passage = "I walk outside.", To = "end" }
                ] },
            new() { Id = "end", Title = "Noon", ViewpointName = "Jo", Chapter = 3, Location = "Town",
                Passage = "The clock strikes noon.", Ending = true }
        ]
    };
}
