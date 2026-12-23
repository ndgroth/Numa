using Numa.Core;
using Numa.BookStudio;
using Numa.Web.Services;
using System.Text.Json;

namespace Numa.Checks;

internal static class ExperienceChecks
{
    private const string First = "Meet me at noon.";
    private const string Final = "Meet me at four.";
    private const string Answer = "I can be there.";
    private const string Meeting = "Meeting time";

    internal static async Task RunAsync()
    {
        await TimeAndMemory();
        await Communication();
        await Compare();
        Console.WriteLine("Passed story-time retention, rehearsal, message lifecycle and paired virtual readers.");
    }

    private static StoryPackage Load(BookEdition book) =>
        StoryPackage.Load(JsonSerializer.SerializeToUtf8Bytes(book, JsonSerializerOptions.Web), """{"entries":[]}"""u8.ToArray());

    private static async Task TimeAndMemory()
    {
        foreach (var (id, version, prefix, subject) in new[]
        {
            ("gold-rush",Program.GoldRushEdition, new[] { "open-gate","take-room","reach-thursday","read-letter","photograph-letter" },
                "photograph of the letter"),
            ("the-last-beacon","1.2.1", new[] { "give-time","ask-about-tin" }, "inside the tin")
        })
        {
            if (id == "gold-rush" && !Program.IncludeGateChecks()) continue;
            var package = StoryPackage.Load(Program.TestEditionPath(Program.FindBooks(), id, version));
            var book = package.Book;
            var at = package.StartReading();
            foreach (var action in prefix) at = StoryEngine.Apply(book,at,action);
            var expected = CharacterRecall.Assess(book,at,subject);
            Check.That(expected.Kind != RecollectionKind.Unknown, $"{id} has a specific recollection");
            var longWait = PhysicalItems.Wait(book,at,"wait 512 minutes")!.Value.State;
            var many = at;
            for (int i = 0; i < 512; i++) many = PhysicalItems.Wait(book,many,"wait 1 minute")!.Value.State;
            many = JsonSerializer.Deserialize<Reading>(JsonSerializer.SerializeToUtf8Bytes(many))!;
            var after = CharacterRecall.Assess(book, many, subject);
            Check.That(longWait.Minute == many.Minute && after.Kind == expected.Kind &&
                after.Evidence.SequenceEqual(CharacterRecall.Assess(book, longWait, subject).Evidence) &&
                EpisodeMemory.Find(book,many,subject).Count > 0, "command count does not age an episode");
            var test = new EquivalentReading("clock",prefix,["wait 30 minutes"],["wait 10 minutes","wait 20 minutes"],
                ["facts","place","time","choices","recall"],[]) { Recall = subject };
            var results = await VirtualReaders.CompareAsync(package, [test,
                test with { Name="seeded mismatch", Right=["wait 29 minutes"] }]);
            Check.That(results[0].Passed && !results[1].Passed && results[1].Failed.Contains("time"),
                "the paired runner detects a real clock mismatch");
        }

        var fixture = Mail();
        var actions = fixture.Scenes[0].Actions;
        actions.Add(new() { Id="bread", Label="Buy rye bread", Passage="The rye loaf was still warm.",
            Episode=new("Breakfast","rye loaf") { Importance=0 } });
        actions.Add(new() { Id="concert", Label="Take the stage", Passage="They called my name twice.",
            Episode=new("Collect the award","called my name") { Importance=3 } });
        var first = StoryEngine.Apply(fixture, StoryEngine.Start(fixture), "bread");
        var second = StoryEngine.Apply(fixture, first, "concert");
        Reading Days(Reading start, int count)
        {
            for (var n = 0; n < count; n++)
                start = PhysicalItems.Wait(fixture,start,"wait 24 hours")!.Value.State;
            return start;
        }
        var cue = Days(second,1);
        var rehearsed = CharacterRecall.Recall(fixture,cue,"rye bread").State;
        var emotional = second with { CharacterMemories =
            [new("protagonist","protagonist","emotional-encounter","A sharp sense of loss.","home",1)] };
        Check.That(EpisodeMemory.Find(fixture,Days(second,8),"rye bread").Count == 0 &&
            EpisodeMemory.Find(fixture,Days(rehearsed,7),"rye bread").Count > 0 &&
            EpisodeMemory.Find(fixture,Days(emotional,8),"rye bread").Count > 0 &&
            EpisodeMemory.Find(fixture,Days(second,8),"stage").Single().Outcome.Contains("twice"),
            "elapsed time, rehearsal, emotional significance and personal importance affect recall separately");
    }

    private static BookEdition Mail(int version = 17)
    {
        static StoryAction Step(string key, string kind, string message, string outcome,
            string? text = null, string? target = null, string? source = null, int delay = 0) => new()
        {
            Id = key, Label = "Choose " + key, Passage = outcome,
            Message = new(message,kind,outcome)
            {
                RecipientId=target, Channel=target == null ? null : "email",
                Topic=target != null && kind != "forward" ? Meeting : null,
                Text=text, SourceId=source, Delay=delay, ReplyWithin=kind=="send" ? 5 : null,
                ReadReceipt=kind=="send"
            }
        };
        static StoryAction Move(string place) => new() { Id="visit-"+place, Label="Visit "+place,
            Passage="Time to leave.", To=place };
        return new()
        {
            Id="correspondence",Edition="1.0",FormatVersion=version,Title="Three desks",Description="A meeting.",
            StartScene="home",Author="Writer",Cover="cover.png",IncidentalPolicy=new(),
            NarrativeStyle=new() { Tense="Past",Perspective="First person",Tone="Quiet" },
            Scenes=[
                new() { Id="home",Location="Home",Title="Home",Passage="I opened my tablet.",ViewpointName="Jo",
                    Actions=[
                        Step("compose","draft","invite",First,First,"ren"),
                        Step("edit","revise","invite",Final,Final),
                        Step("abandon","abandon","invite","I cleared my draft."),
                        Step("post","send","invite","I pressed Send.",delay:3),
                        Step("open-response","read","response","I opened the answer."),
                        Step("process-response","understand","response","I read the answer."),
                        new() {Id="late", Label="Check for an overdue answer", Passage="No reply yet.",
                            MessageRequires=new("invite","unanswered")}, Move("office")] },
                new() { Id="office",Location="Office",Title="Office",Passage="The screen lit up.",
                    ViewpointName="Ren",ViewpointId="ren", Actions=[
                        Step("open","read","invite","I opened the invitation."),
                        Step("interpret","understand","invite","I checked the time."),
                        Step("dismiss","ignore","invite","I put the screen aside."),
                        Step("relay","forward","forwarded","I forwarded the invitation.",target:"sky",source:"invite"),
                        Step("reply","answer","response",Answer,Answer,"protagonist","invite"),
                        Move("home"),Move("station")] },
                new() { Id="station",Location="Station",Title="Platform",Passage="There was a train due.",
                    ViewpointName="Sky",ViewpointId="sky", Actions=[
                        Step("open-copy","read","forwarded","I opened the forwarded note."),
                        Step("interpret-copy","understand","forwarded","I read it."), Move("home")] }
            ]
        };
    }

    private static async Task Communication()
    {
        Check.Throws<BookValidationException>(()=>Mail(16).Validate(),"messages require format 17");
        var package=Load(Mail());
        var book=new PublishedBook(package.Book,package.Guide,"check",new Dictionary<string,string>());
        async Task<SavedRun> Run(SavedRun start, params string[] steps)
        {
            foreach(var input in steps)
            {
                var label = StoryEngine.Available(package.Book,start.State).FirstOrDefault(a => a.Id == input)?.Label;
                start = await PreviewNavigation.AdvanceAsync(book,start,null,label ?? input,()=>null);
            }
            return JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(start))!;
        }
        var start=PreviewNavigation.Open(book,package.StartReading());
        var draft=await Run(start,"compose");
        var abandoned=await Run(draft,"abandon");
        Check.That(Correspondence.Status(abandoned.State,"invite","ren")==null &&
            StoryEngine.Available(package.Book,abandoned.State).All(a=>a.Id!="post"),"abandoned drafts stay private");
        var sent=await Run(draft,"edit","post","visit-office");
        Check.That(Correspondence.Status(sent.State,"invite","ren")==null &&
            StoryEngine.Available(package.Book,sent.State).All(a=>a.Id!="open"),"a message in transit is private");
        var delivered=await Run(sent,"wait 3 minutes");
        var ignored=await Run(delivered,"dismiss","visit-home");
        Check.That(Correspondence.Status(ignored.State,"invite","protagonist")=="delivered" &&
            Correspondence.Status(ignored.State,"invite","ren")=="ignored" &&
            (await Run(ignored,"wait 5 minutes","late")).State.Turns[^1].ActionId=="late",
            "the sender can notice a missing answer without learning the reason");
        var opened=await Run(delivered,"open");
        Check.That(Correspondence.Status(opened.State,"invite","protagonist")=="read" &&
            !opened.State.CharacterMemories.Any(m=>m.CharacterId=="ren" && m.Item==Final) &&
            StoryEngine.Available(package.Book,opened.State).All(a=>a.Id!="relay"),
            "a read receipt cannot establish comprehension or authorize forwarding");
        var understood=await Run(opened,"interpret");
        var replied=await Run(understood,"relay","reply","visit-station","open-copy","interpret-copy");
        Check.That(understood.Moments[^1].Text.Contains(Final) && replied.Moments[^1].Text.Contains(Final) &&
            !replied.State.CharacterMemories.Any(m=>m.Item==First) &&
            Correspondence.Status(replied.State,"invite","protagonist")=="read",
            "a forwarded copy preserves the sent revision and a private reply remains unread");
        var received=await Run(replied,"visit-home","open-response","process-response");
        Check.That(Correspondence.Status(received.State,"invite","protagonist")=="answered" &&
            received.Moments[^1].Text.Contains(Answer) && Correspondence.Status(draft.State,"invite","ren")==null,
            "only a received answer closes the original request in the sender's history");
    }

    private static async Task Compare()
    {
        var fixture=Mail();
        var actions=fixture.Scenes[0].Actions;
        foreach(var (id,text) in new[]{("noon","We close at noon."),("twelve","We close at 12 p.m."),("four","We close at four.")})
            actions.Add(new() {Id=id,Label="State "+id,Passage=text,
                Account=new("protagonist","closing time",text,"observed"){ HeardBy=["ren"] }});
        fixture.Scenes[0].People.Add(new() {Id="ren",Name="Ren",SubjectName="Jo",HearsSpeech=true});
        var cases = new EquivalentReading[]
        {
            new("same claim",["noon"],["noon"],["twelve"],["claims","attitudes"],[]),
            new("dispute",["noon"],["noon"],["four"],[],["claims","attitudes"]),
            new("silence",["compose","post","visit-office","wait 3 minutes"],["dismiss"],[],
                ["messages","choices","menu","facts","knowledge"],[]) {Continue=["visit-home"]}
        };
        var results=await VirtualReaders.CompareAsync(Load(fixture),cases);
        Check.That(results.All(c=>c.Passed),"equivalent wording, contradictions and private events are distinguished");
    }
}
