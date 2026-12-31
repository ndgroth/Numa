using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class PurposeReconnectionChecks
{
    private const string Purpose="Recover an unseen document";
    private const string Private="The documents contain a secret codicil.";
    private const string Known="Take the tram";
    private const string Available="Walk to the ferry";

    private static BookEdition Edition(bool connected=true,bool enabled=true,bool ambiguous=false,string? purpose=null)
    {
        return new()
        {
            Id="timetable",Edition="1.0",FormatVersion=BookEdition.AuthorPolicyFormat,Title="Last departure",
            Author="Fixture",Cover="cover.png",StartScene="station",Description="A delayed journey.",
            IncidentalPolicy=new(),NarrativeStyle=new() { Tense="Present",Perspective="First",Tone="Quiet" },
            AuthorPolicy=new()
            {
                Reconvergence=enabled,RoutePurposes=new Dictionary<string,string>
                {
                    ["tram"]=purpose ?? Purpose,["ferry"]=connected ? Purpose : "Look for shelter"
                }
            },
            Facts=[new() { Id="lost",Kind="event",Label="The ticket is gone.",ReaderVisible=true }],
            Scenes=[
                new() { Id="station",Chapter=1,Title="Ticket office",Location="Station",ViewpointName="Sid",
                    Passage="The timetable hangs over the counter.",Actions=[
                        new() { Id="tram",Label=Known,Passage="I board the tram.",To="hall",Forbids=["lost"] },
                        new() { Id="tear",Label="Tear up the ticket",Passage="I tear up the ticket.",
                            Add=["lost"],Forbids=["lost"],Minutes=1 },
                        new() { Id="sit",Label="Visit the café",Passage="I enter the café.",To="cafe",Requires=["lost"] },
                        new() { Id="ferry",Label=Available,Passage="I reach the pier.",To="pier",Requires=["lost"],Minutes=7 }
                    ] },
                new() { Id="pier",Chapter=2,Title="Landing",Location="Quay",ViewpointName="Sid",
                    Passage="The ferry waits.",Actions=[
                        new() { Id="sail",Label="Board the ferry",Passage="I cross the water.",Minutes=3,To="hall" }] },
                new() { Id="hall",Chapter=3,Title="Registry",Location="Room",ViewpointName="Sid",
                    Passage=Private,Actions=[
                        new() { Id="read",Label="Open the file",Passage="I unfold the page.",To="home" }] },
                new() { Id="cafe",Chapter=2,Title="Table",Location="Café",ViewpointName="Sid",
                    Passage="A table is free.",Actions=[
                        new() { Id=ambiguous ? "ferry" : "rest",Label="Sit down",Passage="I sit.",To="home" }] },
                new() { Id="home",Chapter=4,Title="Home",Location="Home",Passage="The journey ends.",Ending=true }
            ]
        };
    }

    internal static async Task RunAsync()
    {
        Check.Throws<BookValidationException>(Edition(ambiguous:true).Validate,"A route purpose needs a unique action.");
        Check.Throws<BookValidationException>(Edition(purpose:"one\ntwo").Validate,"Reject multiline purpose metadata.");
        var invalid=Edition();
        invalid.Scenes[0].Actions.RemoveAt(0);
        Check.Throws<BookValidationException>(invalid.Validate,"A deleted action left a stale purpose reference.");

        async Task<(PublishedBook Edition,SavedRun Save)> Lose(BookEdition book)
        {
            book.Validate();
            var edition=new PublishedBook(book,new(),"rail",new Dictionary<string,string>());
            var start=PreviewNavigation.Open(edition,edition.StartReading(null));
            Check.That(ReaderDetours.InterruptedPurpose(edition,start)==null &&
                start.Moments[0].Menu!.Any(c=>c.Id=="tram"),"The original route must first be genuinely available.");
            var lost=await PreviewNavigation.AdvanceAsync(edition,start,"tear",null,()=>null);
            return (edition,JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(lost))!);
        }

        var (edition,lost)=await Lose(Edition());
        var (disabled,ordinary)=await Lose(Edition(enabled:false));
        var (different,wrong)=await Lose(Edition(connected:false));
        string[] Pool(PublishedBook e,SavedRun s) => StoryEngine.Available(e.Book,s.State).Select(a=>a.Id).Order().ToArray();
        var before=JsonSerializer.Serialize(lost);
        var projected=JsonSerializer.SerializeToElement(ReaderDetours.InterruptedPurpose(edition,lost),JsonSerializerOptions.Web);
        Check.That(projected.ValueKind==JsonValueKind.Object && projected.GetProperty("purpose").GetString()==Known &&
            projected.GetProperty("available").GetString()==Available && !projected.GetRawText().Contains(Purpose) &&
            !projected.GetRawText().Contains(Private) && ReaderDetours.InterruptedPurpose(disabled,ordinary)==null &&
            ReaderDetours.InterruptedPurpose(different,wrong)==null && Pool(edition,lost).SequenceEqual(Pool(disabled,ordinary)) &&
            lost.Moments[^1].Menu![0].Id=="ferry" && ordinary.Moments[^1].Menu![0].Id=="sit" &&
            JsonSerializer.Serialize(lost)==before,
            "The author can favour a real alternative without a new action, a hidden goal or a projected outcome.");
        var unoffered=lost with { State=lost.State with { Turns=[lost.State.Turns[0] with { Offered=["tear"] }] } };
        Check.That(ReaderDetours.InterruptedPurpose(edition,unoffered)==null,"A private tag disclosed an unoffered route.");
        var pier=await PreviewNavigation.AdvanceAsync(edition,lost,"ferry",null,()=>null);
        var hall=await PreviewNavigation.AdvanceAsync(edition,pier,"sail",null,()=>null);
        Check.That(pier.State.SceneId=="pier" && pier.State.Minute==8 && hall.State.SceneId=="hall" &&
            hall.State.Minute==11 && hall.State.Facts.Contains("lost") &&
            hall.State.Turns.Select(t=>t.ActionId).SequenceEqual(["tear","ferry","sail"]) &&
            !Pool(edition,lost).Contains("tram"),"Reconvergence restored the ticket, skipped a step or lost story time.");
        Console.WriteLine("Passed sealed route purposes, private proofs, blocked choices and consequential reconvergence.");
    }
}
