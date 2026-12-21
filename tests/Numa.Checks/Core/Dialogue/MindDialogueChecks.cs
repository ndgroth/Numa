using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class MindDialogueChecks
{
    private static readonly MentalEstimate Assumption = new("mate","the inspection","The clerk missed the inspection.")
        { AboutId="clerk" };

    private static BookEdition Edition(int format = 15)
    {
        var book = new BookEdition
        {
            Id="timetable", Edition="1.0", FormatVersion=format, Title="The Ticket", Author="Writer", Cover="cover.png",
            Description="At the counter", StartScene="dock", IncidentalPolicy=new(),
            NarrativeStyle=new() { Perspective="Third person", Tense="Past", Tone="Quiet" },
            Scenes=[new()
            {
                Id="dock", ViewpointId="ori", ViewpointName="Ori", Title="Dock", Location="Wharf",
                Passage="Ori stopped at the counter.",
                People=[
                    new() { Id="clerk", Name="Yan", CanConverse=true, SubjectName="Ori", HearsSpeech=true },
                    new() { Id="mate", Name="Jo", CanConverse=true, SubjectName="Ori" }
                ],
                World=new() { Social=new() { Conversations=[
                    new("departure","departure time",[new("clerk","ori","say","The ferry leaves at noon.")])
                        { WhenAddressed=true, Priority=9 },
                    new("fare","the fare",[new("clerk","ori","say","Five dollars for the outward trip.")])
                        { WhenAddressed=true, Reply=new("partial") { Aliases=["price","tarif"] } },
                    new("return","the fare",[new("clerk","ori","say","Two more for the return.")])
                        { WhenAddressed=true, Reply=new() { After="partial" } },
                    new("remark","the inspection",[new("mate","clerk","say","You would have seen the queue.")
                        { Inference=Assumption }]) { ActionId="listen" },
                    new("cover","the inspection",[new("clerk","ori","say","Ask at the next window.")])
                        { WhenAddressed=true, Estimates=[Assumption], Reply=new("evaded"), Priority=5 },
                    new("direct","the inspection",[new("clerk","ori","say","I was there.")])
                        { WhenAddressed=true },
                    new("map","the map",[new("clerk","ori","say","After the next sailing.")])
                        { WhenAddressed=true, Reply=new("deferred") },
                    new("direction","the map",[new("clerk","ori","say","By the ticket window.")])
                        { WhenAddressed=true, Reply=new() { Form="where", After="deferred" } }
                ] } },
                Actions=[
                    new() { Id="wait", Label="Wait", Passage="The line advanced." },
                    new() { Id="listen", Label="Listen to Jo", Passage="Jo turned to Yan." },
                    new() { Id="read", Label="Read the board", Passage="The board showed berth four.",
                        Account=new("ori","the berth","Berth four.","observed") }
                ]
            }]
        };
        return StoryPackage.Load(JsonSerializer.SerializeToUtf8Bytes(book,JsonSerializerOptions.Web),
            """{"entries":[]}"""u8.ToArray()).Book;
    }

    private static Reading Reload(Reading state) =>
        JsonSerializer.Deserialize<Reading>(JsonSerializer.Serialize(state))!;

    internal static async Task RunAsync()
    {
        Check.Throws<BookValidationException>(()=>Edition(14),"new dialogue rules need format 15");
        var book = Edition();
        var start = StoryEngine.Start(book);
        Reading Speak(Reading state,string words) => CharacterDialogue.Speak(book,state,"clerk",words,null).State;
        static string? Answer(Reading state) => SocialDynamics.Transcript(state)?.Detail;
        StoryAction Follow(Reading state) => StoryEngine.Available(book,state).Single(a=>a.FollowUp==FollowUpKind.Dialogue);
        Reading Continue(Reading state) => StoryEngine.Apply(book,state,Follow(state).Id);

        var greeted = Speak(start,"Hello.");
        var partial = Speak(greeted,"What is the fare?");
        var interrupted = Reload(StoryEngine.Apply(book,partial,"wait"));
        var resumed = Continue(interrupted);
        var published = new PublishedBook(book,new WorldGuide(),"dialogue",new Dictionary<string,string>());
        var preview = PreviewNavigation.Open(published,interrupted);
        preview = preview with { Moments=[preview.Moments[^1] with { Menu=[] }] };
        Check.That(interrupted.Facts.Count==0 && ReaderPlans.For(published,preview)?.MoreFollowUps==true,
            "a pending question outside the short menu remains available in Plans and time");
        Check.That(Answer(greeted) == null && Answer(partial) == "“Five dollars for the outward trip.”" &&
            Answer(Speak(start,"Quel est le tarif ?")) == Answer(partial) &&
            Answer(Speak(start,"What is the departure time?")) == "“The ferry leaves at noon.”" &&
            Answer(resumed) == "“Two more for the return.”" && Follow(interrupted).Label.Contains("fare") &&
            !StoryEngine.Available(book,resumed).Any(a=>a.FollowUp==FollowUpKind.Dialogue),
            "answer by subject before priority, resume a partial answer after an interruption, preserve the parent");
        var deferred = Speak(start,"Where is the map?");
        Check.That(Answer(deferred) == "“After the next sailing.”" &&
            Answer(Continue(Reload(deferred))) == "“By the ticket window.”",
            "a deferred question retains its form on resumption");
        var compound = Speak(start,"What is the departure time and the fare?");
        Check.That(Answer(compound) == "“The ferry leaves at noon.”" && Follow(compound).Label.Contains("fare"),
            "answer one point in a compound question and keep the other point open");

        var heard = Reload(StoryEngine.Apply(book,start,"listen"));
        var deflected = Speak(heard,"What about the inspection?");
        Check.That(SocialDynamics.Expects(heard,"clerk",Assumption) && !SocialDynamics.Expects(start,"clerk",Assumption) &&
            !SocialDynamics.Expects(heard,"ori",Assumption) && !SocialDynamics.Visible(book,book.Scenes[0],heard).Contains(Assumption.Text) &&
            !PassageSafety.Allows(book,book.Scenes[0],heard,Assumption.Text) &&
            Answer(Speak(start,"What about the inspection?")) == "“I was there.”" &&
            Answer(deflected) == "“Ask at the next window.”" && Follow(deflected).Label.Contains("inspection"),
            "a private estimate of what another person believes changes the answer only after the exchange");

        var known = StoryEngine.Apply(book,start,"read");
        Reading Alternative(string claim) => known with
        {
            CharacterMemories=[..known.CharacterMemories,
                new("clerk","clerk","account-observed",claim,"dock",known.Revision) { Topic="the berth" }]
        };
        var same = Alternative("Berth four.");
        var different = Alternative("Berth five.");
        static IEnumerable<(string Id,string Label,string Passage)> Choices(IEnumerable<StoryAction> actions) =>
            actions.Select(a=>(a.Id,a.Label,a.Passage));
        foreach (var branch in new[] {same,different})
            Check.That(Choices(StoryEngine.Available(book,branch)).SequenceEqual(Choices(StoryEngine.Available(book,known))) &&
                Choices(StoryEngine.Suggest(book,branch)).SequenceEqual(Choices(StoryEngine.Suggest(book,known))),
                "changing only another person's private knowledge cannot leak via options, prompts or order");
        const string question = "Ask Yan about the berth";
        var ask = StoryEngine.ResolveCustom(book,known,question)!;
        const string oldId = "report-clerk-ask-0-the berth";
        var old = preview.Moments[^1] with { Menu=[new(oldId,question)] };
        Check.That(ReaderActions.SavedChoice(StoryEngine.Available(book,different),old,oldId).Id==ask,
            "a previously displayed question survives migration from the earlier respondent-based identifier");
        Check.Throws<InvalidOperationException>(()=>ReaderActions.SavedChoice(StoryEngine.Available(book,start),old,oldId),
            "a stale question cannot become eligible without current evidence");
        var informed = StoryEngine.Apply(book,different,ask);
        Check.That(Answer(StoryEngine.Apply(book,known,ask)) == "Yan gave no answer." &&
            Answer(StoryEngine.Apply(book,same,ask)) == "“Berth four.”" && Answer(informed) == "“Berth five.”" &&
            SocialDynamics.Expects(informed,"ori",new("clerk","the berth","Berth five.") { Aspect="claim" }) &&
            !informed.CharacterMemories.Any(m=>m.CharacterId=="mate" && m.Item=="Berth five."),
            "resolving the same visible question uses only the respondent's permitted account and actual audience");
        const string statement = "Tell Yan about the berth";
        var shared = Reload(StoryEngine.Apply(book,different,StoryEngine.ResolveCustom(book,different,statement)!));
        Check.That(StoryEngine.ResolveCustom(book,shared,statement) == null &&
            SocialDynamics.Expects(shared,"ori",new("clerk","the berth","Berth four.") { Aspect="heard" }) &&
            !SocialDynamics.Expects(shared,"ori",new("clerk","the berth","Berth four.")),
            "telling someone records an expected hearing without assuming agreement");

        var saved = PreviewNavigation.Open(published,different);
        saved = saved with { Moments=[saved.Moments[^1] with { Menu=old.Menu }] };
        var selected = await PreviewNavigation.AdvanceAsync(published,saved,oldId,null,()=>null);
        var rebound = await PreviewNavigation.AdvanceAsync(published,saved,ask,null,()=>null);
        var typed = await PreviewNavigation.AdvanceAsync(published,saved,null,question,()=>null);
        Check.That(selected.Moments[^1].Text == rebound.Moments[^1].Text &&
            selected.Moments[^1].Text == typed.Moments[^1].Text && typed.Moments[^1].Text.Contains("Berth five.") &&
            typed.Moments[^1].GeneratedSpeech is { Count:2 },
            "saved and typed questions resolve the same two voices at the normal Studio entry point");
        await Check.ThrowsAsync<InvalidOperationException>(() => PreviewNavigation.AdvanceAsync(published,saved,
            "report-clerk-ask-123-the berth",null,()=>null),"an unsaved legacy ID cannot bypass the displayed menu");
        var open = PreviewNavigation.Open(published,start);
        var asked = await PreviewNavigation.AdvanceAsync(published,open,null,"Ask Yan: What is the fare?",()=>null);
        var waiting = await PreviewNavigation.AdvanceAsync(published,asked,null,"Wait",()=>null);
        var restored = JsonSerializer.Deserialize<SavedRun>(JsonSerializer.Serialize(waiting))!;
        var continued = await PreviewNavigation.AdvanceAsync(published,restored,null,Follow(restored.State).Label,()=>null);
        Check.That(continued.Moments[^1].Text.Contains("Two more for the return.") &&
            !StoryEngine.Available(book,continued.State).Any(a=>a.FollowUp==FollowUpKind.Dialogue),
            "a typed question leads to an authored resumption after a saved wait without generation");

        using var provider = new ProviderStub();
        using var http = new HttpClient(provider);
        var (writer,_) = ProviderStub.Services(http,true);
        provider.Reply = (instruction,input) =>
        {
            Check.That(!input.GetRawText().Contains(Assumption.Text),"the respondent's private inference stays off the wire");
            return input.TryGetProperty("proposedReply",out _) ? """{"approved":true}""" : """{"reply":"I did."}""";
        };
        var unrelated = await PreviewNavigation.AdvanceAsync(published,PreviewNavigation.Open(published,heard),null,
            "Ask Yan: Did you hear that?",()=>writer);
        Check.That(provider.Calls==2 && unrelated.Moments[^1].Text.Contains("I did."),
            "an unrelated question can still receive a reviewed live response");
        Console.WriteLine("Passed private estimates, topic selection, unanswered questions, shared reports and dialogue replay.");
    }
}
