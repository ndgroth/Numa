using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Numa.Checks;

internal static class AnswerEvidenceChecks
{
    internal static async Task RunAsync()
    {
        if (Program.IncludeGateChecks()) await GateAsync();
        await CounterAsync();
        Reports();
        Console.WriteLine("Passed answers to witnessed questions, contrary demonstrations, repeated clues and independent reports.");
    }

    private static Reading Reload(Reading state) =>
        JsonSerializer.Deserialize<Reading>(JsonSerializer.SerializeToUtf8Bytes(state))!;

    private static SocialChange Question(Reading state) => state.SocialHistory.Last(h => h.Inquiry != null);

    private static (PublishedBook Edition, SavedRun Opening) Open(StoryPackage package)
    {
        var edition = new PublishedBook(package.Book, package.Guide, "checks", new Dictionary<string,string>());
        return (edition, PreviewNavigation.Open(edition, package.StartReading()));
    }

    private static StoryPackage Overlay(string id, string edition, int version, string sceneId, Action<JsonNode> edit)
    {
        var path = Path.Combine(Program.FindBooks(), id, edition);
        static JsonObject Load(string file) => JsonNode.Parse(File.ReadAllBytes(file))!.AsObject();
        var data = Load(Path.Combine(path, "book.json"));
        data["formatVersion"] = version;
        var modules = Directory.GetFiles(Path.Combine(path,"world"), "*.json")
            .Select(file => (Name:Path.GetFileName(file), Data:Load(file))).ToList();
        edit(modules.Select(m => m.Data).Append(data).SelectMany(m => m["scenes"]?.AsArray() ?? [])
            .Single(s => s!["id"]!.ToString() == sceneId)!);
        return StoryPackage.Load(JsonSerializer.SerializeToUtf8Bytes(data), File.ReadAllBytes(Path.Combine(path, "world.json")),
            modules.Select(m => (m.Name,JsonSerializer.SerializeToUtf8Bytes(m.Data))).ToArray());
    }

    private static async Task GateAsync()
    {
        var package = StoryPackage.Load(Program.HistoricalGoldRushPath(Program.FindBooks()));
        var (edition, pending) = Open(package);
        Task<SavedRun> Choose(SavedRun parent,string input) => PreviewNavigation.AdvanceAsync(edition,parent,null,input,()=>null);
        const string graham = "graham-pike";
        foreach (var step in new[] {"open-gate","take-room","learn-the-gate","try-latch-yourself","test-gate-weight"})
            pending = await Choose(pending,step);
        Check.That(Question(pending.State).Response == "pending" && pending.Moments[^1].Text.Contains("catch stick?"),
            "The player can answer Graham's actual question.");
        var retry = pending;
        for (int i = 0; i < 4; i++) retry = await Choose(retry,"test-gate-weight");
        Check.That(retry.State.SocialHistory.Count(h=>h.Interpretations != null) == 1 &&
            retry.State.SocialHistory.Count(h=>h.Inquiry != null) == 1,
            "Repeating the same motion gives neither a stronger motive nor another question.");

        var typed = await Choose(pending,"It's the catch.");
        Check.That(Question(typed.State).Response == "answered" && typed.Moments[^1].Text.Contains("binds") &&
            typed.State.Turns[^1].ActionId == "speak-to-character" && !typed.State.Turns.Any(t=>t.ActionId=="indicate-gate-mark"),
            "A short answer changes the response without silently executing a prepared physical choice.");
        var direct = await Choose(pending,"Tell Graham: The rail is heavy.");
        Check.That(Question(direct.State).Response == "answered" && direct.Moments[^1].Text.Contains("leverage"),
            "An addressed answer leads to the other response.");
        var indirect = await Choose(pending,"Tell Graham that it's the weight.");
        Check.That(indirect.Moments[^1].Text.Contains("leverage") &&
            indirect.State.CharacterMemories.Any(m=>m.CharacterId==graham && m.Revision==indirect.State.Revision &&
                m.Kind=="heard-from" && m.Item=="it's the weight."),
            "An indirect answer preserves the words after the address and recognizes the contrast in the question.");
        var contrary = await Choose(direct,"indicate-gate-mark");
        Check.That(Question(contrary.State).Response == "contradicted" && contrary.Moments[^1].Text.Contains("binds") &&
            SocialDynamics.Attitude(contrary.State,graham,"protagonist").Suspicion >
            SocialDynamics.Attitude(direct.State,graham,"protagonist").Suspicion,
            "A contrary demonstration changes the explanation and the observer's assessment.");
        var physical = await Choose(pending,"change-grip");
        Check.That(Question(physical.State).Response=="demonstrated" && physical.Moments[^1].Text.Contains("leverage"),
            "A visible action alone resolves the question.");
        var gesture = CharacterDialogue.Speak(package.Book,Reload(pending.State),graham,"point to the mark",null,"signal");
        Check.That(Question(gesture.State).Response=="answered" && SocialDynamics.Transcript(gesture.State)?.Detail?.Contains("binds")==true &&
            Question(pending.State).Response=="pending", "A recognized gesture resolves only the reloaded branch.");
        var unrelated = CharacterDialogue.Speak(package.Book,pending.State,graham,"It is not the catch.",null);
        Check.That(Question(unrelated.State).Inquiry?.Explanation == "the rail is heavy" &&
            SocialDynamics.Transcript(unrelated.State)?.Detail?.Contains("leverage") == true,
            "The authored either-or question uses the negation to select the other explanation.");
        var neither = CharacterDialogue.Speak(package.Book, pending.State, graham, "Neither the catch nor the rail.", null);
        Check.That(Question(neither.State).Response == "pending", "Rejecting both parts leaves the question open.");
    }

    private static async Task CounterAsync()
    {
        const string bea = "bea-vale", topic = "the lunch tin", tin = "looking for the tin", board = "reading the board";
        const string gesture = "points to the brass tin";
        var (edition, start) = Open(Overlay("the-last-beacon","1.2.1",18,"counter",scene =>
        {
            var clerk = scene["people"]![0]!;
            clerk["canConverse"] = true;
            clerk["hearsSpeech"] = true;
            const string look = "Look over the counter";
            var probe = new StoryAction
            {
                Id="look-over", Label=look, Passage=look + ".", WitnessSummary=look,
                Motives=[new(bea,topic,look,[new(tin,2),new(board,2)])]
            };
            scene["actions"]!.AsArray().Add(JsonSerializer.SerializeToNode(probe,JsonSerializerOptions.Web));
            var social = new SocialRules
            {
                Conversations = [
                    new("which",topic,[new(bea,"protagonist","say","What are you looking for?")])
                    {
                        ActionId="look-over", Motive=new("protagonist",topic,tin,Probe:true),
                        Answers=[
                            new("partial",["Something of his."]),
                            new("evaded",["Does that matter?"]),
                            new("refused",["I refuse."]),
                            new("misleading",["Only the fare."]) { Explanation=board },
                            new("answered",["His lunch."]) { Explanation=tin, Reply="tip" },
                            new("answered",[gesture]) { Explanation=tin, Reply="tip", Signal=true }
                        ]
                    },
                    new("tip",topic,[new(bea,"protagonist","say","He took his breakfast with him.")])
                    {
                        ActionId="ask-about-tin", Motive=new("protagonist",topic,tin)
                    }
                ]
            };
            scene["world"] ??= new JsonObject();
            scene["world"]!["social"]=JsonSerializer.SerializeToNode(social,JsonSerializerOptions.Web);
        }));
        Task<SavedRun> Choose(SavedRun run, string input) => PreviewNavigation.AdvanceAsync(edition,run,null,input,()=>null);
        var pending = await Choose(await Choose(start,"give-time"),"look-over");
        var partial = await Choose(pending,"Something of his.");
        var evaded = await Choose(partial,"Does that matter?");
        var answered = await Choose(evaded,"His lunch.");
        Check.That(Question(partial.State).Response=="partial" && Question(evaded.State).Response=="evaded" &&
            Question(answered.State).Response=="answered" && answered.Moments[^1].Text.Contains("breakfast") &&
            !answered.State.Facts.Contains("examined-tin-bottom"), "An evasive answer can be completed without taking an action.");
        var refused = await Choose(pending,"I refuse.");
        var misled = await Choose(pending,"Only the fare.");
        var signal = await Choose(pending,gesture);
        Check.That(Question(refused.State).Response=="refused" && Question(misled.State).Response=="misleading" &&
            Question(signal.State).Response=="answered" && signal.Moments[^1].Text.Contains("breakfast") &&
            !misled.Moments[^1].Text.Contains(board), "An answer stays separate from a private interpretation.");
    }

    private static void Reports()
    {
        const string topic="the fare", price="The fare is five dollars.", viewer="protagonist";
        StoryAction Read(string speaker, string? source=null, int? duration=null, string text=price) => new()
        {
            Id="read-"+speaker, Label="Hear "+speaker, Passage=text,
            Account=new(speaker,topic,text,"observed") { Source=source, ValidForMinutes=duration, HeardBy=[viewer] }
        };
        var book = new BookEdition
        {
            Id="fares", Edition="1.0", Title="The fare", FormatVersion=18, Author="Writer", Cover="cover.png",
            Description=price, StartScene="desk", IncidentalPolicy=new(),
            NarrativeStyle = new() { Perspective="First person", Tense="Present", Tone="Quiet" },
            Scenes=[new()
            {
                Id="desk", Title="Tickets", Location="Hall", Passage=price, ViewpointName="Jo",
                People=new[] {"ana","ben","cal","dee"}.Select(name => new ScenePerson
                    { Id=name, Name=name, CanConverse=true, SubjectName="Jo" }).ToList(),
                Actions=[
                    Read("ana","board",10), Read("ben","board",10), Read("cal"),
                    new() { Id="pay", Label="Pay now", Passage="I pay again.",
                        BeliefRequires=new(viewer,topic,price) { MinimumSources=2 } },
                    new() { Id="wait-here", Label="Wait here", Passage="Ten minutes pass.", Minutes=10 }
                ]
            }]
        };
        var start = StoryEngine.Start(book);
        Reading Choose(Reading state,string command) => StoryEngine.Apply(book,state,command);
        int Count(Reading state,string observer=viewer) => EvidenceLineage.IndependentSources(state,observer,topic,price);
        bool Pay(Reading state) => StoryEngine.Available(book,state).Any(a=>a.Id=="pay");
        var first = Choose(start,"read-ana");
        var copy = Choose(Choose(first,"read-ana"),"read-ben");
        Check.That(Count(copy)==1 && !Pay(copy) && Count(copy,"dee")==0,
            "Two readings of one board do not corroborate each other or inform an absent observer.");
        var relay = StoryEngine.Available(book,copy).Single(a=>a.Label=="Tell dee about the fare");
        var shared = Choose(copy,relay.Id);
        var receipt = shared.CharacterMemories.Last(m=>m.CharacterId=="dee" && m.Topic==topic);
        var origin = copy.CharacterMemories.Last(m=>m.CharacterId==viewer && m.Topic==topic);
        Check.That(Count(shared,"dee")==1 && receipt.ObservedAt==origin.ObservedAt && receipt.ValidUntil==origin.ValidUntil &&
            receipt.EvidenceSource==origin.EvidenceSource, "A relayed claim retains its source and original expiry.");
        var corroborated = Reload(Choose(shared,"read-cal"));
        var later = Choose(corroborated,"wait-here");
        Check.That(Count(corroborated)==2 && Pay(corroborated) && Count(later)==1 && !Pay(later) &&
            Count(later,"dee")==0, "A fresh second origin opens a belief gate until independent support expires.");
    }
}
