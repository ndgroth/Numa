using Numa.Core;
using Numa.BookStudio;
using Numa.Web.Services;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Numa.Checks;

internal static class Dialogue19Checks
{
    internal static async Task RunAsync()
    {
        if (Program.IncludeGateChecks()) await GateAsync();
        await CounterAsync();
        Console.WriteLine("Passed answer paraphrases, hedges, corrections, ambiguity, joined questions and saved follow-ups.");
    }

    private static SavedRun Reload(SavedRun saved) =>
        JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(saved))!;

    private static async Task<SavedRun> Play(PublishedBook book, SavedRun? start, params string[] commands)
    {
        var scene = start ?? PreviewNavigation.Open(book,book.StartReading(null));
        foreach (var command in commands)
            scene = await PreviewNavigation.AdvanceAsync(book,scene,null,command,()=>null);
        return scene;
    }

    private static PublishedBook Edition(string name,string edition,string sceneId,Action<JsonObject> revise)
    {
        var path = Path.Combine(Program.FindBooks(),name,edition);
        static JsonObject Read(string file) => JsonNode.Parse(File.ReadAllBytes(file))!.AsObject();
        var data = Read(Path.Combine(path,"book.json"));
        data["formatVersion"] = 19;
        var modules = Directory.GetFiles(Path.Combine(path,"world"),"*.json")
            .Select(f => (Name:Path.GetFileName(f),Doc:Read(f))).ToArray();
        revise(modules.Select(p=>p.Doc).Append(data).SelectMany(p=>p["scenes"]?.AsArray() ?? [])
            .Single(s=>s!["id"]!.ToString()==sceneId)!.AsObject());
        var package = StoryPackage.Load(JsonSerializer.SerializeToUtf8Bytes(data),File.ReadAllBytes(Path.Combine(path,"world.json")),
            modules.Select(m=>(m.Name,JsonSerializer.SerializeToUtf8Bytes(m.Doc))).ToArray());
        return new(package.Book,package.Guide,"check",new Dictionary<string,string>());
    }

    private static async Task GateAsync()
    {
        var gold = new BookCatalog(Program.HistoricalGoldRushPath(Program.FindBooks())).Current("gold-rush");
        var asked = Reload(await Play(gold,null,"open-gate","take-room","learn-the-gate","try-latch-yourself","test-gate-weight"));
        static SocialChange Last(SavedRun run) => run.State.SocialHistory.Last(e=>e.Inquiry != null);
        const string latch = "the catch is sticking", rail = "the rail is heavy";
        static int Support(SavedRun run,string explanation) => run.State.SocialHistory.Last(e=>e.Interpretations != null)
            .Interpretations!.Single(m=>m.Explanation == explanation).Score;
        foreach (string words in new[] { "The catch is sticking.", "The latch sticks.", "Something's wrong with the latch.",
            "The second one.", "It's not the weight. It's the catch.", "The catch, not the weight.",
            "The rail is fine. The catch sticks.", "It certainly isn't the weight.", "Tell Graham that the latch sticks.",
            "It sticks when I lift it.", "The rail is heavy. No, the catch.", "I mean the catch." })
        {
            var now = await Play(gold,asked,words);
            Check.That(Last(now).Inquiry!.Explanation == latch && Last(now).Response == "answered" &&
                Support(now,latch)==4 && Support(now,rail)==2 && now.State.Turns[^1].ActionId == "speak-to-character" &&
                now.Moments[^1].Text.Contains("binds"),"A complete answer selects one meaning without performing a movement. " + words);
        }
        var certain = await Play(gold,asked,"The first one.");
        var revised = await Play(gold,Reload(certain),"I mean the catch.");
        Check.That(Support(certain,rail)==4 && Support(revised,rail)==2 && Support(revised,latch)==4,
            "An explicit correction replaces the previous answer on this branch.");
        var unsure = await Play(gold,asked,"It's the catch, I think.");
        var confirmed = await Play(gold,Reload(unsure),"The latch sticks.");
        Check.That(Last(unsure).Response == "partial" && !unsure.Moments[^1].Text.Contains("binds") &&
            Support(unsure,latch)==3 && Support(confirmed,latch)==4,"A qualification records weaker support until definite confirmation.");
        foreach (var text in new[] {"That one.","Yes.","No."})
        {
            try
            {
                await Play(gold,asked,text);
                throw new InvalidOperationException("An ambiguous choice needs clarification.");
            }
            catch (ClarificationNeeded pending)
            {
                Check.That(pending.Options.SequenceEqual(["The first one.","The second one."]) &&
                    Last(asked).Response=="pending","An ambiguous reference leaves the question open.");
            }
        }
        foreach (var words in new[] { "If the latch sticks.", "The catch sticks and walk away.",
            "Tell someone else the catch sticks.", "The catch is sticking?" })
            Check.That(SocialDynamics.AnswerTarget(gold.Scene("gate-lesson"),asked.State,words) == null,
                "A condition, extra action, wrong address or question cannot assert a conclusion.");
        var both = await Play(gold,asked,"It's the catch. When will you fix it?");
        Check.That(Last(both).Inquiry?.Explanation == latch && both.State.SocialHistory.Any(q=>q.Kind=="question" &&
            q.Detail=="when" && q.Response=="answered") && both.Moments[^1].Text.Contains("binds") &&
            both.Moments[^1].Text.Contains("charge for a second visit") && both.Moments[^1].GeneratedSpeech is { Count:3 },
            "The same turn both recognises the answer and addresses the request for timing.");
        var unresolved = await Play(gold,asked,"It's the catch. Could you fix it?");
        Check.That(unresolved.State.SocialHistory.Any(q=>q.Kind=="question" && q.Detail=="whether" &&
            q.Response=="pending"),"The remaining question stays open when the speaker cannot answer it.");
    }

    private static async Task CounterAsync()
    {
        const string bea="bea-vale", topic="the ticket", kit="protagonist";
        var book = Edition("the-last-beacon","1.2.1","counter",scene =>
        {
            scene["people"]![0]!["canConverse"]=true;
            scene["people"]![0]!["hearsSpeech"]=true;
            var social = new SocialRules {
                Conversations = [
                    new("which",topic,[new(bea,kit,"say","The blue ticket or the green ticket?")])
                    {
                        ActionId="ask-about-tin",
                        Answers=[new("answered",["The green ticket."]) { Reply="green" },new("answered",["The blue ticket."])]
                    },
                    new("green",topic,[new(bea,kit,"say","That was the return.")]) { ActionId="ask-about-tin",Priority=0 },
                    new("owner",topic,[new(bea,kit,"say","The keeper left it.")]) { WhenAddressed=true,Reply=new(){ Form="who" } },
                    new("time",topic,[new(bea,kit,"say","At noon.")]) { WhenAddressed=true,Reply=new(){ Form="when" } }
                ]
            };
            scene["world"] ??= new JsonObject();
            scene["world"]!["social"] = JsonSerializer.SerializeToNode(social,JsonSerializerOptions.Web);
        });
        var atCounter = await Play(book,null,"give-time");
        var first = await Play(book,atCounter,"Ask Bea: Who left the ticket, and when?");
        var after = await Play(book,Reload(first),"And when?");
        Check.That(first.State.SocialHistory.Any(q=>q.Kind=="question" && q.Key==topic && q.Detail=="when" && q.Response=="pending") &&
            first.Moments[^1].Text.Contains("keeper left") && after.Moments[^1].Text.Contains("At noon.") &&
            StoryEngine.Available(book.Book,after.State).All(a=>a.FollowUp!=FollowUpKind.Dialogue),
            "Two forms for one subject keep separate receipts and a short follow-up resolves the outstanding one after reload.");
        var asked = await Play(book,atCounter,"ask-about-tin");
        var both = await Play(book,Reload(asked),"The second one. Who left it?");
        var moment=both.Moments[^1];
        Check.That(moment.Text.Contains("That was the return.") && moment.Text.Contains("The keeper left it.") &&
            moment.GeneratedSpeech is { Count:3 } && both.State.Revision == asked.State.Revision+1 &&
            both.State.SocialHistory.Any(q=>q.Kind=="question" && q.Detail=="who" && q.Response=="answered"),
            "A reversed option list still selects by spoken order and joins two attributed replies in one turn.");
    }
}
