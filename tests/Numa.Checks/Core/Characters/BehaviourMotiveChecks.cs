using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Numa.Checks;

internal static class BehaviourMotiveChecks
{
    private const string Evidence = "Ren watches Jo pack the order at the counter.";
    private const string Topic = "reason for leaving";
    private const string Hurry = "trying to catch the last ferry";
    private const string Lost = "uncertain of the way";
    private const string Question = "Which crossing did you have in mind?";
    private static readonly PredictionTest Prediction = new("protagonist", "pack", "counter",
        new("counter", "seal"), new("counter", "unseal"), 10)
    {
        Reminder = new("office", "prompt"),
        DeliberateFailure = new("counter", "refuse"),
        ThirdPartyCorrection = new("store", "repair")
    };

    internal static async Task RunAsync()
    {
        Sequence();
        InterventionEvidence();
        await InquiryAsync();
        if (Program.IncludeGateChecks())
            await RealBookAsync("gold-rush", Program.GoldRushEdition, "gate-lesson", "gate-lesson", "graham-pike",
                "try-latch-yourself", "leave-latch-to-graham", "open-gate", "take-room", "learn-the-gate");
        await RealBookAsync("the-last-beacon", "1.2.1", "ticket-window", "counter", "bea-vale",
            "give-time", "press-for-name");
        Studio();
        Console.WriteLine("Passed witnessed reversals, prompted and independent corrections, competing motives and diagnostic questions.");
    }

    private static Reading Reload(Reading state) =>
        JsonSerializer.Deserialize<Reading>(JsonSerializer.SerializeToUtf8Bytes(state))!;

    private static BookEdition Fixture(int format = 17, bool hidden = false, PredictionTest? test = null)
    {
        StoryAction Act(string id, string label, string? to = null) =>
            new() { Id = id, Label = label, Passage = label + ".", WitnessSummary = label, To = to };
        StoryAction Clue(string id, string label, int hurry, int lost) => new()
        {
            Id = id, Label = label, Passage = label + ".", WitnessSummary = label,
            Motives = [new("ren", Topic, label, [new(Hurry,hurry), new(Lost,lost)])]
        };
        StoryEventRule Plan(string name, int score, PredictionTest? prediction) =>
            new(name, null, "ren", "counter", "Watch the order.")
            {
                PlanId = "work", OnEntry = ["counter"], Evidence = Evidence,
                Forecast = new([new("work", 1, score, 80) { Learning = prediction }])
            };
        return new()
        {
            Id = "packing", Edition = "1.0", Title = "The parcel", FormatVersion = format,
            Author = "Writer", Description = Evidence, StartScene = "counter", Cover = "cover.png",
            NarrativeStyle = new() { Perspective="First person", Tense="Present", Tone="Quiet" }, IncidentalPolicy = new(),
            EventRules = [Plan("watch",10,test ?? Prediction), Plan("rest",1,null)],
            Scenes = [
                new()
                {
                    Id="counter", Title="Counter", Location="Hall", Passage=Evidence, ViewpointName="Jo",
                    People=[new() { Id="ren", Name="Ren", SubjectName="Jo", CanConverse=true, ObservesActions=true }],
                    World=new()
                    {
                        WitnessSenses=hidden ? new Dictionary<string,IReadOnlyList<string>> { ["ren"]=["hearing"] } :
                            new Dictionary<string,IReadOnlyList<string>>(),
                        Social=new()
                        {
                            Conversations=[
                                new("check",Topic,[new("ren","protagonist","say",Question)])
                                {
                                    ActionId="look", Motive=new("protagonist",Topic,Hurry,Probe:true)
                                },
                                new("directions",Topic,[new("ren","protagonist","say","The stairs lead to the quay.")])
                                {
                                    ActionId="listen", Motive=new("protagonist",Topic,Lost)
                                },
                                new("time",Topic,[new("ren","protagonist","say","The ferry leaves in five minutes.")])
                                {
                                    ActionId="listen", Motive=new("protagonist",Topic,Hurry)
                                }
                            ]
                        }
                    },
                    Actions=[
                        Act("seal","Seal the box"), Act("unseal","Leave the box open"), Act("refuse","Refuse to seal the box"),
                        Act("person","Follow Ren","office"), Act("other","Follow Kit","store"),
                        Clue("look","Look towards the landing",2,2), Clue("clock","Point to the clock",4,-2),
                        Clue("map","Show the map",-5,4), Act("listen","Listen here")
                    ]
                },
                new()
                {
                    Id="office", Title="Office", Location="Hall", Passage="The order is still here.",
                    ViewpointId="ren", ViewpointName="Ren",
                    People=[new() { Id="protagonist", Name="Jo", SubjectName="Ren", ObservesActions=true }],
                    Actions=[Act("prompt","Point out the open lid"), Act("back","Return to Jo","counter")]
                },
                new()
                {
                    Id="store", Title="Store", Location="Hall", Passage="The order is on the shelf.",
                    ViewpointId="kit", ViewpointName="Kit",
                    People=[new() { Id="ren", Name="Ren", SubjectName="Kit", ObservesActions=true }],
                    Actions=[Act("repair","Finish the packing"),Act("back","Return to Jo","counter")]
                }
            ]
        };
    }

    private static void Sequence()
    {
        var book = Fixture();
        // Open a single observation window. Switching back to the subject
        // must not initiate an unrelated new prediction at the same counter.
        for (int i = 0; i < book.EventRules.Count; i++)
            book.EventRules[i] = book.EventRules[i] with { Permanent=true };
        var start = StoryEngine.Start(book);
        Reading Follow(Reading state, params string[] actions)
        {
            foreach (var id in actions) state = StoryEngine.Apply(book, state, id);
            return Reload(state);
        }
        static PredictionRecord Result(Reading state) => state.SocialHistory.Last(h => h.Kind == "feedback").Prediction!;
        var failed = Follow(start,"unseal");
        var independent = Follow(failed,"seal");
        var reminded = Follow(failed,"person","prompt","back","seal");
        var assisted = Follow(failed,"other","repair");
        var deliberate = Follow(start,"refuse");
        Check.That(Result(independent) is { Assessment:"self-corrected", Adjustment:3 } &&
            Result(reminded) is { Assessment:"prompted", Adjustment:-6 } &&
            Result(assisted) is { Assessment:"third-party", Adjustment:-15 } &&
            Result(deliberate) is { Assessment:"deliberate", Adjustment:-40 } &&
            Result(failed) is { Assessment:"failure", Adjustment:-20 },
            "each actor's contribution and the sequence of reminders change the same prediction differently");
        var repeat = Follow(independent,"unseal","seal","seal");
        Check.That(Result(repeat) == Result(independent) &&
            repeat.SocialHistory.Count(h => h.Kind == "feedback") == 4,
            "repeated signals cannot accumulate multiple rewards for the same undertaking");
        var followThrough = Follow(assisted,"back","seal");
        Check.That(Result(followThrough) is { Succeeded:true, Assessment:"assisted", Prompted:false, Adjustment:-6 } &&
            Result(Follow(followThrough,"seal")) == Result(followThrough),
            "following through after another person completes the work earns partial credit once");
        var sealedBox = Follow(start,"seal");
        var redundant = Follow(sealedBox,"other","repair");
        Check.That(Result(redundant) == Result(sealedBox) && redundant.SocialHistory.Count(h => h.Kind == "feedback") == 1 &&
            Result(Follow(redundant,"back","unseal","other","repair")) == Result(assisted),
            "another person's action can repair a fresh setback but cannot erase a completed personal success");

        var original = start.SocialHistory.Single(h => h.Kind == "prediction");
        var future = original with { Minute = start.Minute + 5 };
        var premature = Follow(start with { SocialHistory = [future] }, "seal");
        Check.That(!premature.SocialHistory.Any(h => h.Kind == "feedback"),
            "a result cannot resolve a forecast that has not started yet");
        foreach (var signal in new[] { reminded.SocialHistory.Single(h => h.Kind == "reminder"),
            assisted.SocialHistory.Last(h => h.Kind == "feedback") })
        {
            var later = signal with { Revision = start.Revision, Minute = future.Minute };
            var now = Follow(start with { SocialHistory = [original, later] }, "seal");
            Check.That(Result(now) == Result(sealedBox), "future help cannot reduce credit for present independent work");
        }
        var delayed = PhysicalItems.Wait(book,failed,"wait 11 minutes")!.Value.State;
        Check.That(Result(Follow(delayed,"seal")) == Result(failed), "a correction cannot extend its original deadline");
        Check.Throws<BookValidationException>(()=>Fixture(16).Validate(), "sequence roles and interpretations require format 17");
    }

    private static void InterventionEvidence()
    {
        static BookEdition WithReminder(string summary)
        {
            var book = Fixture(test: Prediction with { Reminder = new("store","notify") });
            var store = book.Scenes.Single(s => s.Id == "store");
            store.People.Add(new() { Id="protagonist", Name="Jo", SubjectName="Kit", ObservesActions=true });
            store.Actions.Add(new() { Id="notify", Label="Remind Jo", Passage="I point to the lid.", WitnessSummary=summary });
            return book;
        }
        WithReminder("Point to the unsealed box").Validate();
        Check.Throws<BookValidationException>(WithReminder("Finish the packing").Validate,
            "a witness needs separate evidence for a reminder and another person's intervention");
    }

    private static async Task InquiryAsync()
    {
        async Task<SavedRun> Trial(bool hidden,string answer)
        {
            var book = Fixture(hidden:hidden);
            var published = new PublishedBook(book, new(), "motives", new Dictionary<string,string>());
            Task<SavedRun> Ask(SavedRun state,string words) =>
                PreviewNavigation.AdvanceAsync(published,state,null,words,()=>null);
            var initial = PreviewNavigation.Open(published, StoryEngine.Start(book));
            var question = await Ask(initial,"Look towards the landing");
            Check.That(question.Moments[^1].Text.Contains(Question) != hidden &&
                question.State.SocialHistory.Any(s => s.Interpretations != null) != hidden,
                "a close contest produces a question only for a witness");
            var branch = JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(question))!;
            var answerState = await Ask(branch,answer);
            Check.That(!question.Moments[^1].Text.Contains(Hurry) &&
                !answerState.Moments[^1].Text.Contains(Lost) &&
                !SocialDynamics.Visible(book,book.Scenes[0],answerState.State).Contains(Hurry),
                "private explanations stay out of speech, visible reactions and the subject's memory");
            return await Ask(answerState,"Listen here");
        }
        var hurry = await Trial(false,"Point to the clock");
        var lost = await Trial(false,"Show the map");
        var unseen = await Trial(true,"Show the map");
        Check.That(hurry.Moments[^1].Text.Contains("five minutes") &&
            lost.Moments[^1].Text.Contains("stairs") && SocialDynamics.Transcript(unseen.State) == null,
            "evidence supports different explanations and weakens their alternatives");
    }

    private static async Task RealBookAsync(string id,string edition,string first,string next,string observer,
        string positive,string negative,params string[] steps)
    {
        var path = Program.TestEditionPath(Program.FindBooks(), id, edition);
        var original = StoryPackage.Load(path).Book;
        JsonObject Load(string file) => JsonNode.Parse(File.ReadAllBytes(file))!.AsObject();
        var data = Load(Path.Combine(path,"book.json"));
        data["formatVersion"] = Math.Max(17, data["formatVersion"]?.GetValue<int>() ?? 0);
        var world = Path.Combine(path,"world");
        var modules = Directory.GetFiles(world, "*.json").Select(file => (Name:Path.GetFileName(file), Data:Load(file))).ToList();
        var scene = modules.Select(m => m.Data).Append(data).SelectMany(m => m["scenes"]?.AsArray() ?? [])
            .Single(s => s!["id"]!.ToString() == first)!;
        foreach (var choice in scene["actions"]!.AsArray().Where(a => a!["id"]!.ToString() == positive || a!["id"]!.ToString() == negative))
        {
            var signal = choice!["witnessSummary"]?.ToString() ?? choice["label"]!.ToString();
            choice["witnessSummary"] = signal;
            bool helps = choice["id"]!.ToString() == positive;
            MotiveCue cue = new(observer,"intent",signal,[new("cooperation",helps ? 3 : -1),new("distance",helps ? -1 : 3)]);
            choice["motives"] = JsonSerializer.SerializeToNode(new[] { cue }, JsonSerializerOptions.Web);
        }

        string evidence = original.FindScene(next)!.Passage.Split('.')[0];
        string behavior = id == "gold-rush" ? original.Rules.Single(r => r.Action.Id == "thank-graham-for-waiting")
            .Action.EmotionalEffect!.LaterBehavior : original.Characters.Single(c => c.Id == observer).PublicDescription!;
        var events = data["eventRules"]?.AsArray() ?? [];
        if (data["eventRules"] == null) data["eventRules"] = events;
        void Add(StoryEventRule rule) => events.Add(JsonSerializer.SerializeToNode(rule,JsonSerializerOptions.Web));
        foreach (var key in new[] { "cooperation","distance" })
            Add(new("act-"+key,null,observer,next,"Choose a response")
            {
                PlanId="response", OnEntry=[next], Delay=1, Evidence=evidence,
                Forecast=new([new("work",1,5) { Motive = new("protagonist","intent",key) }]),
                Discoveries=key == "cooperation" ? [new(next,behavior)] : []
            });

        if (id == "the-last-beacon")
        {
            var tin = data["scenes"]!.AsArray().Single(s => s!["id"]!.ToString() == next)!["actions"]!
                .AsArray().Single(a => a!["id"]!.ToString()=="ask-about-tin")!;
            tin["witnessSummary"] = tin["label"]!.ToString();
            var prediction = new PredictionTest("protagonist","inquiry",first,new(next,"ask-about-tin"),new(first,negative),30);
            foreach (var key in new[] { "predict", "defer" })
                Add(new(key,null,observer,first,"Wait for a question")
                {
                    OnEntry=[first], PlanId="thought", Evidence=original.FindScene(first)!.Passage.Split('.')[0],
                    Forecast=new([new("inquiry",1,key=="predict" ? 5 : 1,80) { Learning = key=="predict" ? prediction : null }])
                });
        }

        var package = StoryPackage.Load(JsonSerializer.SerializeToUtf8Bytes(data), await File.ReadAllBytesAsync(Path.Combine(path,"world.json")),
            modules.Select(m => (m.Name,JsonSerializer.SerializeToUtf8Bytes(m.Data))).ToArray());
        var published = new PublishedBook(package.Book, package.Guide, "checks", new Dictionary<string,string>());
        Task<SavedRun> Choose(SavedRun parent,string input) => PreviewNavigation.AdvanceAsync(published,parent,null,input,()=>null);
        var start = PreviewNavigation.Open(published, package.StartReading());
        foreach (var step in steps) start = await Choose(start,step);
        var warm = await Choose(await Choose(start,positive),"wait 1 minute");
        var cool = await Choose(await Choose(start,negative),"wait 1 minute");
        Check.That(warm.Moments[^1].Text.Contains(behavior) && !cool.Moments[^1].Text.Contains(behavior) &&
            warm.State.Events.Last(e=>e.Outcome==EventOutcome.Applied).RuleId=="act-cooperation" &&
            cool.State.Events.Last(e=>e.Outcome==EventOutcome.Applied).RuleId=="act-distance",
            $"{id} uses a private explanation to select a different later response in offline Studio");
        if (first == next)
        {
            var neither = await Choose(start,"wait 1 minute");
            Check.That(neither.State.Events.All(e => (e.RuleId is not ("act-cooperation" or "act-distance")) || e.Outcome != EventOutcome.Applied) &&
                !neither.Moments[^1].Text.Contains(behavior), "without a visible clue neither interpretation is earned");
        }
        if (id == "the-last-beacon")
        {
            var answer = await Choose(cool,"ask-about-tin");
            Check.That(answer.State.SocialHistory.Last(c=>c.Prediction!=null).Prediction?.Assessment == "self-corrected" &&
                cool.State.SocialHistory.Last(c=>c.Prediction!=null).Prediction?.Assessment == "failure",
                "a later observable action updates the original prediction across scenes");
        }
    }

    private static void Studio()
    {
        const string text = "Ren watches Ari at the desk. Ari waves.";
        var source = new ImportedBook("Crossing.pdf","crossing",1,[new(1,"The desk",[new("pier",1,1,text)])],[]);
        var citation = new StudioEvidence("pier",text);
        var wave = new SceneChoice("Wave to Ren","Ari waves.","",null,null,"","")
        {
            Local=true, Motives=[new("ren","crossing","Ari waves.",[new(Hurry,2),new(Lost,2)])]
        };
        var scene = new AdaptedScene(1,1,"ari","The desk","Desk",text,["ren"],[],[citation],[],
            [wave,new("Leave","I leave.","",null,null,"","")])
            { Participants=[new("ren",true,null,[citation])] };
        var draft = new StudioDraft(new("A summer","Desk",["Follow the timetable."],[],[citation]),
            [new("ari","Ari",[],"A traveller.","","",[citation]),new("ren","Ren",[],"A clerk.","","",[citation])],[scene]);
        var temp = Directory.CreateTempSubdirectory("numa-motives-");
        try
        {
            var directory = Path.Combine(temp.FullName,"edition");
            EditionCompiler.Write(directory,"fare","1.0","The crossing","Writer",draft,source,["ari"]);
            var package = StoryPackage.Load(directory);
            var state = package.StartReading("as-ari");
            var action = StoryEngine.Available(package.Book,state).Single(a => a.Label == wave.Label);
            var after = StoryEngine.Apply(package.Book,state,action.Id);
            Check.That(package.Book.FormatVersion == 17 && after.SocialHistory.Any(s => s.Interpretations?.Count == 2),
                "Studio compiles a witnessed interpretation into the played draft");
        }
        finally { temp.Delete(true); }
    }
}
