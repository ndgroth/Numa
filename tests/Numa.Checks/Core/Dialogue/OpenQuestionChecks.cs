using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class OpenQuestionChecks
{
    internal static async Task RunAsync()
    {
        const string words = "Which crossing did you use?";
        const string privateGoal = "Check the delegate's alibi.";
        var book = SocialDynamicsChecks.Edition(23, new SocialRules
        {
            Profiles = [new("ori","language","Ori can interpret the high register.")
                { Communication = new() { Speaks = ["High"], Understands = ["High"] } }],
            Conversations = [
                new("crossing", "route", [new("vela","ori","say",words)])
                {
                    Goal = privateGoal, Repeat = true, Delay = 1, Priority = 99, Requires = new("ori","trust",0),
                    Answers = [
                        new("partial", ["Somewhere by the river."]) { Explanation = "The river" },
                        new("answered", ["The ferry."]) { Explanation = "The river", Reply = "thanks" }
                    ]
                },
                new("thanks", "route", [new("vela","ori","say","That explains the wet shoes.")])
                    { ActionId = "help" },
                new("notice", "notice", [new("tam","ori","say","The council is ready.")])
                    { Goal = "Call the council.", Delay = 1, Priority = 80 }
            ]
        });
        var scene = book.Scenes[0];
        scene.Actions.Add(new()
        {
            Id = "shoes", Label = "Show the wet shoes", Passage = "Ori shows the wet shoes.",
            WitnessSummary = "Ori shows the wet shoes.",
            Motives = [new("vela","route","wet shoes",[new("The river", 1),new("The marsh", 1)])]
        });
        scene.Actions.Add(new() { Id = "out", Label = "Step outside", Passage = "Ori steps outside.", To = "hall" });
        book.Scenes.Add(new()
        {
            Id = "hall", ViewpointId = "ori", ViewpointName = "Ori", Title = "The hall",
            Location = "Hall", Passage = "A door stands open.",
            Actions = [new() { Id = "back", Label = "Return", Passage = "Ori returns.", To = scene.Id }]
        });
        Reading Act(Reading state,string action) => StoryEngine.Apply(book,state,action);
        Reading Revisit(Reading state) => Act(Act(state,"out"),"back");
        Reading Reply(Reading state,string text) => CharacterDialogue.Speak(book,state,"vela",text,null,"speech:High").State;
        static SocialChange Latest(Reading state) => state.SocialHistory.Last(h => h.Inquiry != null);
        static Reading Reload(Reading state) => JsonSerializer.Deserialize<Reading>(JsonSerializer.Serialize(state))!;

        var asked = Act(Act(StoryEngine.Start(book),"study"),"time");
        Check.That(Latest(asked).Response == "pending" && SocialDynamics.Transcript(asked)?.Key == "crossing",
            "a due independent question starts the exchange");
        var silent = asked;
        for (int i = 0; i < 20; i++) silent = Act(silent,"time");
        Check.That(silent.SocialHistory.Count(h => h.Inquiry != null) == 1 &&
            silent.SocialHistory.Count(h => h.Key == "notice" && h.Kind == "exchange") == 1,
            "silence cannot keep a repeated question at the head of the queue");

        var partial = Reply(asked,"Somewhere by the river.");
        var evaded = Reply(partial,"Let’s talk about something else.");
        Check.That(Latest(partial).Response == "partial" && Latest(evaded).Response == "evaded" &&
            SocialDynamics.Transcript(partial) == null && SocialDynamics.Transcript(evaded) == null &&
            SocialDynamics.Transcript(Act(evaded,"time"))?.Key == "notice",
            "other initiatives wait until after an answer and remain available");
        var returned = Revisit(Reload(evaded));
        Reading Trust(Reading state, int level) => state with
        {
            SocialHistory = [..state.SocialHistory, new(state.Revision,scene.Id,"trust","vela","ori","reaction")
                { Minute = state.Minute, Attitude = new(Trust:level) }]
        };
        var wary = Revisit(Trust(evaded, -1));
        var ready = Act(Trust(wary, 1), "time");
        var delayed = Act(ready, "time");
        Check.That(Latest(ready) == Latest(evaded) && Latest(delayed).Revision == delayed.Revision &&
            Latest(delayed).Inquiry == Latest(evaded).Inquiry, "eligibility can return after entry without skipping the delay");
        Check.That(SocialDynamics.Transcript(Act(returned,"listen"))?.Key == "notice",
            "an older due goal can speak while the repeated question waits for its delay");
        var reminded = Act(returned,"time");
        Check.That(SocialDynamics.Transcript(reminded)?.Key == "crossing" &&
            Latest(reminded).Inquiry == Latest(evaded).Inquiry && Latest(reminded).Response == "evaded" &&
            Latest(reminded).Revision == reminded.Revision, "a reminder preserves earlier partial evidence");
        var complete = Reply(reminded,"The ferry.");
        Check.That(Latest(complete).Response == "answered" && SocialDynamics.Transcript(complete)?.Key == "thanks" &&
            MotiveInference.Latest(complete,"vela","ori","route").Single().Score == 2,
            "an authored acknowledgment wins and completion replaces the partial evidence");
        foreach (var closed in new[] { complete, Reply(asked,"No comment.") })
        {
            var later = Act(Revisit(Reload(closed)), "time");
            Check.That(Latest(later) == Latest(closed) && Latest(later).Response is "answered" or "refused",
                "returning cannot reopen a settled answer or refusal");
        }

        var edition = new PublishedBook(book, new WorldGuide(), "open", new Dictionary<string, string>());
        foreach (var phrase in new[] { "Ask me later.", "I’ll answer later.", "On en reparle plus tard.", "Redemandez-moi plus tard." })
        {
            var start = PreviewNavigation.Open(edition,asked);
            var result = await PreviewNavigation.AdvanceAsync(edition,start,null,phrase,() => null);
            var deferred = Reload(result.State);
            var review = SocialDynamics.ReviewQuestions(book,scene,deferred).Single(q => q.Incoming);
            var later = Act(Revisit(deferred),"time");
            Check.That(Latest(deferred).Response == "deferred" && review.Status == "deferred" && review.Open &&
                review.Text.Contains(words) && review.Text.Contains("I put off my answer") && !review.Text.Contains(privateGoal) &&
                Latest(later).Response == "deferred" && SocialDynamics.Transcript(later)?.Key == "crossing" &&
                Latest(Reply(later,"The ferry.")).Response == "answered", "deferral leaves a heard question open for " + phrase);
        }
        Check.That(SocialDynamics.AnswerTarget(scene,asked,"Ask me later about the ferry.") == null &&
            SocialDynamics.AnswerTarget(scene,asked,"Ask me later?") == null,
            "a different instruction or a question cannot defer the answer");
        Console.WriteLine("Passed independent questions, silence, deferral, return visits and protected acknowledgments.");
    }
}
