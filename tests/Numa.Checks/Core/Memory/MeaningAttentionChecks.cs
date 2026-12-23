using Numa.Core;
using Numa.BookStudio;
using Numa.Web.Services;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Numa.Checks;

internal static class MeaningAttentionChecks
{
    private const string Hours = "closing time";
    private const string Noon = "We close at noon.";
    private const string Pay = "I earn fifty dollars a day.";
    private const string Evidence = "The clerk is paid for seven days each week. A glass panel divides the office.";
    private const string Fragment = "at noon";

    private static BookEdition Edition(int version = 17)
    {
        ConversationRule Say(string id, string phrase, string form = "say", string topic = Hours, string listener = "guest") =>
            new(id,topic,[new("clerk",listener,form,phrase) { Intent = "inform" }]) { ActionId = id };
        var dialogue = new[]
        {
            Say("quiet",Noon,"whisper"), Say("repeat","We close at 12 p.m."), Say("change","We close at four."),
            Say("next","Tomorrow we close at four."), Say("unsure","We might close at four."),
            Say("near",Noon,"shout"), Say("aside",Noon,"whisper",listener:"mate"),
            Say("day",Pay,topic:"wages"), Say("week","They pay me three hundred and fifty dollars a week.",topic:"wages")
        };
        var book = new BookEdition
        {
            Id = "hours",Edition = "1.0",FormatVersion = version,Title = "Office hours",
            Description = "A timetable",Author = "Writer",Cover = "cover.png",StartScene = "office",
            NarrativeStyle = new() {Perspective = "First person",Tense = "Past",Tone = "Quiet"},IncidentalPolicy = new(),
            Scenes = [new()
            {
                Id = "office",Title = "Office",Location = "Station",ViewpointId = "guest",ViewpointName = "Sasha",
                Passage = Evidence, People = [
                    new() { Id = "clerk", Name = "Ren", CanConverse = true, HearsSpeech = true, SubjectName = "Sasha" },
                    new() { Id = "mate", Name = "Lee", HearsSpeech = true, CanConverse = true, SubjectName = "Sasha" },
                    new() { Id = "glass", Name = "Ada", HearsSpeech = true, ObservesActions = true },
                    new() { Id = "distant", Name = "Bill", HearsSpeech = true },
                    new() { Id = "busy", Name = "Ivan", HearsSpeech = true, ObservesActions = true },
                    new() { Id = "other", Name = "Kit", HearsSpeech = true }
                ],
                World = new() { Social = new()
                {
                    PayPeriod = new(7,Evidence),
                    Attention = [
                        new("guest",Evidence) { Fragments = [new(Noon,Fragment)] },
                        new("mate",Evidence) { Fragments = [new(Noon,Fragment)] },
                        new("glass",Evidence) { Barrier = "glass" },
                        new("distant",Evidence) { Distance = "far", Noise = ["storm"], Fragments = [new(Noon,Fragment)] },
                        new("busy",Evidence) { Distracted = true },
                        new("other",Evidence) { Barrier = "wall" }
                    ],
                    Conversations = dialogue
                } },
                Actions = dialogue.Select(d => new StoryAction { Id = d.Key, Label = "Try " + d.Key,
                    Passage = "The clock ticks." }).ToList()
            }]
        };
        book.Validate();
        return book;
    }

    internal static async Task RunAsync()
    {
        Check.Throws<BookValidationException>(() => Edition(16), "attention rules need format 17");
        var book = Edition();
        var start = StoryEngine.Start(book);
        var first = StoryEngine.Apply(book,start,"quiet");
        var repeated = StoryEngine.Apply(book,Reload(first),"repeat");
        Check.That(!Disputes(repeated) && !Disputes(StoryEngine.Apply(book,first,"next")) &&
            !Disputes(StoryEngine.Apply(book,first,"unsure")) && Disputes(StoryEngine.Apply(book,first,"change")) &&
            CharacterRecall.Assess(book,repeated,Hours).Kind == RecollectionKind.Reported &&
            SocialDynamics.Attitude(repeated,"guest","clerk").Suspicion == 0,
            "equivalent times and changes of scope preserve trust while a conflicting time is disputed");
        var paid = StoryEngine.Apply(book,StoryEngine.Apply(book,start,"day"),"week");
        Check.That(!Disputes(paid) && CharacterRecall.Assess(book,paid,"wages").Kind == RecollectionKind.Reported &&
            EvidenceHistory.Meets(paid,"guest",new("wages","heard") { Text=Pay }) &&
            StatementMeaning.Compare(Pay,"They pay me $350 a week.") == ClaimRelation.Unresolved &&
            StatementMeaning.Contradicts(Pay,"They pay me $350 a week.",5),
            "converting wages requires an evidenced number of paid days");
        Check.That(StatementMeaning.Compare("I am paid fifty dollars a day, with meals.",Pay) == ClaimRelation.Compatible &&
            StatementMeaning.Compare("I am paid sixty dollars a day, with meals.",Pay) == ClaimRelation.Contradictory &&
            StatementMeaning.Compare("I earned $75 a day.",Pay) == ClaimRelation.Unresolved &&
            StatementMeaning.Compare("The office opens at eight.",Noon) == ClaimRelation.Unresolved &&
            StatementMeaning.Compare("The desk is locked.","The key is brass.") == ClaimRelation.Unresolved,
            "extra terms may be compatible, a changed amount still matters and unrelated facts remain separate");
        Check.That(StatementMeaning.Equivalent("Two hours.","120 minutes.") &&
            StatementMeaning.Equivalent("At midnight.","At 12:00 a.m.") &&
            StatementMeaning.Equivalent("Le bureau ferme à midi.","Le bureau ferme à 12:00.") &&
            StatementMeaning.Contradicts("We close at noon.","We do not close at noon.") &&
            StatementMeaning.Contradicts("At least five dollars.","Four dollars.") &&
            !StatementMeaning.Contradicts("At least five dollars.","Six dollars.") &&
            !StatementMeaning.Contradicts("The price is fifty dollars.","The price is fifty dollars plus tax."),
            "time, units, negation, ranges and omitted details use a common comparison");
        Check.That(first.CharacterMemories.Any(m => m.CharacterId == "guest" && m.Item == Noon) &&
            first.CharacterMemories.Where(m => m.CharacterId == "mate").Single() is { Kind:"speech-fragment", Item:Fragment } &&
            first.CharacterMemories.Single(m => m.CharacterId == "glass").Kind == "visible-exchange" &&
            !first.CharacterMemories.Any(m => m.CharacterId is "busy" or "distant" or "other") &&
            !first.SocialHistory.Any(s => s.Kind == "heard" && s.ActorId != "guest"),
            "partial witnesses cannot inherit claims or private dialogue");
        var aside = StoryEngine.Apply(book,start,"aside");
        Check.That(SocialDynamics.Transcript(aside)?.Detail is { } visible && visible.Contains(Fragment) &&
            !visible.Contains(Noon) && !aside.SocialHistory.Any(s => s.Kind == "heard" && s.ActorId == "guest"),
            "the viewpoint's transcript reflects only the audible portion");
        var loud = StoryEngine.Apply(book,start,"near");
        Check.That(loud.CharacterMemories.Any(m => m.CharacterId == "distant" && m.Item == Noon) &&
            !loud.CharacterMemories.Any(m => m.CharacterId is "glass" or "other" && m.Item == Noon),
            "raised voices can carry over distance, while glass and walls preserve privacy");

        var published = new PublishedBook(book,new WorldGuide(),"clock",new Dictionary<string,string>());
        var opened = PreviewNavigation.Open(published, start);
        var whispered = await PreviewNavigation.AdvanceAsync(published,opened,null,"Whisper to Ren: We close at noon.",()=>null);
        var shouted = await PreviewNavigation.AdvanceAsync(published,opened,null,"Crier à Ren : «We close at noon.»",()=>null);
        Check.That(whispered.State.CharacterMemories.Single(m=>m.CharacterId=="mate").Item == Fragment &&
            shouted.State.CharacterMemories.Single(m=>m.CharacterId=="mate").Item == Noon &&
            shouted.State.Turns[^1].Speech?.Single().Delivery == "shout",
            "ordinary French and English requests preserve delivery through Studio");
        var storm = await PreviewNavigation.AdvanceAsync(published,opened,null,"Rain and thunder",()=>null,environment:true);
        var obscured = await PreviewNavigation.AdvanceAsync(published,storm,null,"Try near",()=>null);
        Check.That(obscured.State.CharacterMemories.Single(m => m.CharacterId == "distant").Item == Fragment,
            "a storm changes which words carry at a distance");
        if (Program.IncludeGateChecks())
            await PlayAsync(Path.Combine("gold-rush", Program.GoldRushEdition), "service-path", "graham-pike", ["open-gate","take-room"]);
        await PlayAsync("the-last-beacon/1.2.1", "ticket-window", "bea-vale", []);
        Studio();
        Console.WriteLine("Passed comparable claims, time and pay qualifications, attention, partial speech and cross-book playback.");
    }

    private static bool Disputes(Reading state) =>
        state.SocialHistory.Any(s => s.Kind == "disputed" && s.ActorId == "guest");

    private static Reading Reload(Reading state) =>
        JsonSerializer.Deserialize<Reading>(JsonSerializer.SerializeToUtf8Bytes(state))!;

    // Apply a local hearing constraint to the existing observer, and play a
    // pair of evidenced accounts through normal input. Both editions stay on disk.
    private static async Task PlayAsync(string relative, string id, string observer, string[] commands)
    {
        var path = Program.TestEditionPath(Program.FindBooks(), relative);
        var source = JsonNode.Parse(await File.ReadAllBytesAsync(Path.Combine(path,"book.json")))!.AsObject();
        source["formatVersion"] = Math.Max(17, source["formatVersion"]?.GetValue<int>() ?? 0);
        var scene = source["scenes"]!.AsArray().Single(s => s!["id"]!.ToString() == id)!;
        var citation = scene["passage"]!.ToString().Split('.')[0].Trim();
        var person = scene["people"]!.AsArray().Single(p => p!["id"]!.ToString() == observer)!;
        person["hearsSpeech"] = true;
        scene["world"] = JsonSerializer.SerializeToNode(new SceneWorld { Social = new()
        {
            Attention = [new(observer,citation) { SpeakerId = "protagonist", Distance = "far",
                Fragments = [new(Noon,Fragment)] }]
        } }, JsonSerializerOptions.Web);
        foreach (var (key, words) in new[] { ("first", Noon), ("second","We close at 12 p.m.") })
        {
            scene["actions"]!.AsArray().Add(JsonSerializer.SerializeToNode(new StoryAction
            {
                Id = "share-" + key, Label = "Report " + key, Passage = "“" + words + "”",
                Account = new("protagonist",Hours,words,"observed") { HeardBy = [observer] }
            },JsonSerializerOptions.Web));
        }
        var modules = Directory.GetFiles(Path.Combine(path,"world"),"*.json")
            .Select(f => (Path.GetFileName(f),File.ReadAllBytes(f))).ToArray();
        var package = StoryPackage.Load(JsonSerializer.SerializeToUtf8Bytes(source),
            await File.ReadAllBytesAsync(Path.Combine(path,"world.json")),modules);
        var book = new PublishedBook(package.Book,package.Guide,"overlay",new Dictionary<string,string>());
        var run = PreviewNavigation.Open(book,package.StartReading());
        foreach (var action in commands.Append("Report first").Append("Report second"))
            run = await PreviewNavigation.AdvanceAsync(book,run,null,action,()=>null);
        var restored = Reload(run.State);
        Check.That(restored.CharacterMemories.Any(m => m.CharacterId == observer && m.Item == Fragment) &&
            !restored.CharacterMemories.Any(m => m.CharacterId == observer && m.Item == Noon) &&
            !restored.SocialHistory.Any(s => s.ActorId == observer && s.Kind == "heard") &&
            CharacterRecall.Assess(book.Book,restored,Hours).Kind != RecollectionKind.Disputed,
            $"{relative} preserves the observer's fragment and the speaker's equivalent account");
    }

    private static void Studio()
    {
        var source = new ImportedBook("Office.pdf","office",1,[new(1,"The office",[new("desk",1,1,Evidence)])],[]);
        var citation = new StudioEvidence("desk",Evidence);
        var counter = new AdaptedScene(1,1,"ari","At the counter","Office",Evidence,["ren"],[],[citation],[],
            [new("Wait here","I wait.","",null,null,"","") { Local=true },
             new("Leave","I leave.","",null,null,"","")])
        {
            World = new() { Social = new()
            {
                PayPeriod = new(new PayPeriod(7,Evidence),"source",citation),
                Attention = [new(new AttentionRule("ren",Evidence) { Barrier="glass" },"source",citation)]
            } }
        };
        var draft = new StudioDraft(new("A summer","Station",["Follow the timetable."],[],[citation]),
            [new("ari","Ari",[],"A traveller.","","",[citation]),new("ren","Ren",[],"A clerk.","","",[citation])],[counter]);
        var temp = Directory.CreateTempSubdirectory("numa-attention-");
        try
        {
            var directory = Path.Combine(temp.FullName,"edition");
            EditionCompiler.Write(directory,"hours","1.0","Hours","Writer",draft,source,["ari"]);
            var package = StoryPackage.Load(directory);
            Check.That(package.Book.FormatVersion == 17 && package.Book.Scenes.Any(s =>
                s.World?.Social?.PayPeriod?.PaidDaysPerWeek == 7 && s.World.Social.Attention?.Single().Barrier == "glass"),
                "Studio compiles cited attention and pay period rules");
        }
        finally { temp.Delete(true); }
    }
}
