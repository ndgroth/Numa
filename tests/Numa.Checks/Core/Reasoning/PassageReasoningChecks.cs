using Numa.Core;

namespace Numa.Checks;

internal static class PassageReasoningChecks
{
    private const string Observation = "The pump stopped because the intake was blocked.";
    private const string BeyondCut = "The turbine failed because a fuse blew.";
    private const string Enter = "enter-role.pilot.1";

    internal static void Run()
    {
        var first = CheckEntry("");
        var later = CheckEntry("Wind rose over the reservoir.\n\n");
        Check.That(first == later, "chapter offsets do not change a character's own reasoning or citation");

        var reply = new Scene { Passage = Observation, SourceEntryOffset = 12,
            ReplyReturn = new("account", Enter, 0, 14, 24) };
        ReasoningQuestions.Index(reply);
        Check.That(reply.Leads.Count == 0, "a reply cut cannot supply independent scene evidence");
        Console.WriteLine("Passed character passage reasoning, source cuts and changed arrivals.");
    }

    private static ReadingPrompt CheckEntry(string prefix)
    {
        var cut = prefix.Length + Observation.Length;
        var book = new BookEdition
        {
            FormatVersion = 22, Id = "reservoir", Title = "The crossing", Edition = "1.0", Author = "Writer",
            Description = "An inspection", Cover = "cover.png", StartScene = "account", IncidentalPolicy = new(),
            NarrativeStyle = new() { Perspective = "Third person", Tense = "Past", Tone = "Quiet" },
            Characters = [new() { Id = "pilot", Name = "Ren" }],
            Facts = [new() { Id = "updated", Kind = "event", Label = "The report arrived.",
                ReaderVisible = true, KnownTo = ["pilot"] }],
            Scenes = [
                new()
                {
                    Id = "account", Chapter = 1, Title = "The account", Location = "Lake",
                    ViewpointId = "source-narrator", ViewpointName = "Narrator",
                    Passage = prefix + Observation + "\n\n" + BeyondCut,
                    Interventions = [new("report", cut, Enter)],
                    Actions = [new() { Id = Enter, Label = "Follow Ren", Passage = "Ren took the radio.", To = "role.pilot.1" },
                        new() { Id = "finish", Label = "Continue reading", Passage = "The launch returned.", To = "dock" }]
                },
                new()
                {
                    Id = "role.pilot.1", Chapter = 1, Title = "The pilot", Location = "Lake",
                    ViewpointId = "pilot", ViewpointName = "Ren", SourceEntryOffset = prefix.Length, Passage = Observation,
                    Arrivals = [new() { Requires = ["updated"], Passage = $"The report disputes the old statement. “{Observation}”" }],
                    Actions = [
                        new() { Id = "inspect", Label = "Inspect the intake", Passage = "A leaf floated past.", Forbids = ["updated"] },
                        new() { Id = "report", Label = "Request the report", Passage = "Ren received the report.", Add = ["updated"] },
                        new() { Id = "return", Label = "Return to the dock", Passage = "Ren rowed back.", To = "dock" }
                    ]
                },
                new() { Id = "dock", Chapter = 2, Title = "Dock", Location = "Dock", Passage = "The boat was tied up.", Ending = true }
            ]
        };
        var account = StoryEngine.Start(book);
        Check.That(ReasoningQuestions.Suggestions(book, account).Count == 0 &&
            ReasoningQuestions.Ask(book, account, "What condition matters here?") == null,
            "no inference crosses a source intervention");
        var role = StoryEngine.Apply(book, account, Enter, cut);
        var prompt = ReasoningQuestions.Suggestions(book, role).Single(p => p.Kind == "deduction");
        Check.That(prompt.Offset == 0 && prompt.Excerpt == Observation && prompt.ActionId == "inspect" &&
            !prompt.Answer.Contains(BeyondCut) && ReasoningQuestions.Ask(book, role, prompt.Question) is { } result &&
            result.Action.Passage == prompt.Answer && result.State.Minute == role.Minute && result.State.SceneId == role.SceneId,
            "the offline answer cites the visible role passage and its eligible action");
        var changed = StoryEngine.Apply(book, role, "report");
        Check.That(!ReasoningQuestions.Suggestions(book, changed).Any(p => p.Excerpt == Observation) &&
            ReasoningQuestions.Ask(book, changed, prompt.Question) is { } revised &&
            !revised.Action.Passage.Contains(Observation) && !revised.Action.Passage.Contains("Inspect the intake"),
            "a superseded claim quoted by a changed arrival cannot justify an answer or a withdrawn action");
        return prompt;
    }
}
