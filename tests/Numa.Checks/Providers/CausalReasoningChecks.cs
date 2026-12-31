using System.Text.Json;
using Numa.Core;
using Numa.Intelligence;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class CausalReasoningChecks
{
    private const string Fact="v92";
    private const string Decision="Join the terminals";
    private const string Outcome="Jules fitted a copper fuse.";
    private const string Line="The north beacon shines across the bay.";
    private const string Page="Clouds covered the hills. "+Line;

    private static PublishedBook Edition(bool link=false)
    {
        var book=new BookEdition
        {
            Id="tangent",Edition="1.0",Title="Along the coast",Author="Fixture",Description="A night watch.",
            FormatVersion=link ? BookEdition.AuthorPolicyFormat : BookEdition.DeliberationFormat,
            AuthorPolicy=link ? new() {PassageDependencies=[new("p34","r11","j72","Clouds covered the hills.")]} : null,
            Cover="cover.png",StartScene="p34",IncidentalPolicy=new(),
            NarrativeStyle=new() { Tense="Past",Perspective="Third",Tone="Quiet" },
            Facts=[new() {Id=Fact,Kind="event",Label="North beacon shines",ReaderVisible=true}],
            Scenes=[
                new() { Id="p34",Chapter=1,Title="Workshop",Location="Shed",ViewpointName="Jules",
                    Passage="A porcelain box stood open.",
                    Actions=[
                        new() {Id="y26",Label=Decision,Passage=Outcome,Add=[Fact],To="q13"},
                        new() {Id="r11",Label="Leave quietly",Passage="Jules ignored the apparatus.",To="q13"}] },
                new() { Id="q13",Chapter=3,Title="Stairs",Location="Path",ViewpointName="Jules",
                    Passage="The stairs descended to a path.",
                    Actions=[
                        new() {Id="t84",Label="Climb uphill",Passage="Jules reached the ridge.",To="j72"},
                        new() {Id="u19",Label="Disconnect the battery",Passage="Jules unplugged the battery.",
                            Requires=[Fact],Remove=[Fact],To="j72"}] },
                new() { Id="j72",Chapter=9,Title="Bluff",Location="Outlook",ViewpointName="Jules",Passage=Page,
                    Actions=[
                        new() {Id="x62",Label="Read the signal",Passage="A boat answered.",Requires=[Fact],To="h29"},
                        new() {Id="m46",Label="Find shelter",Passage="Jules came inside.",To="h29"}] },
                new() {Id="h29",Chapter=10,Title="Rest",Location="House",ViewpointName="Jules",
                    Passage="The stove held a little warmth.",Ending=true}
            ]
        };
        book.Validate();
        return new(book,new(),new string('F',64),new Dictionary<string,string>());
    }

    internal static async Task RunAsync()
    {
        var edition=Edition();
        var book=edition.Book;
        var east=edition.Scene("j72");
        var engine=new ReaderTurn(()=>null,(b,s,_)=>Task.FromResult(MenuComposer.Local(b,s)),(_,_,_)=>null);
        Task<SavedRun> Move(SavedRun from,string id)=>
            engine.AdvanceAsync(edition,from,new(Guid.NewGuid(),from.State.Revision,id,false,null,null),null);
        var state=edition.StartReading(null);
        var start=ReaderTurn.Open(edition,state,MenuComposer.Local(edition,state));
        var prior=await Move(start,"y26");
        var impact=ConsequenceSimulator.Compare(book,state,prior.State);
        Check.That(impact.DirectChanges>0 && impact.AffectedChapters.Contains(9) && state.Revision==0 &&
            !JsonSerializer.Serialize(impact).Contains(Outcome),"The private consequence map missed an affected future chapter or changed its input.");
        Check.Throws<InvalidOperationException>(()=>ConsequenceSimulator.Compare(book,state,prior.State with {Id=Guid.NewGuid()}),
            "The simulator crossed a reading boundary.");
        var focus=ChapterEvidence.Build(book,prior,[east],[],default).Single();
        var offset=Page.IndexOf(Line,StringComparison.Ordinal);
        Check.That(!ContinuityHistory.Words(Decision+" "+Outcome).Intersect(ContinuityHistory.Words(Page)).Any() &&
            focus.Sentences is [{Revisions:[1]}] && focus.Sentences[0].Start==offset &&
            ContinuityHistory.Match(edition,prior,Page).Count==0,
            "A future hint must use the exact structured dependency without exposing a later page.");
        var reached=await Move(prior,"t84");
        using var bus=AgentBus.Offline();
        StoryWriter.RegisterEvidence(bus,edition,reached);
        var history=await bus.AskAsync(AgentRole.Continuity,new StoryWriter.EarlierDecisions());
        var projected=JsonSerializer.Serialize(history,JsonSerializerOptions.Web);
        Check.That(history is [{Revision:1,Causal:true,Outcome:Outcome,NotChosen.Length:0}] &&
            history[0].CausalStarts.SequenceEqual([offset]) && !projected.Contains(Fact) &&
            !projected.Contains("causal",StringComparison.OrdinalIgnoreCase) && !projected.Contains("answered"),
            "The consultation dropped the actual cause or exposed private references or future outcomes.");
        var editable=PassageRepairs.EditableRange(edition,reached) ?? throw new InvalidOperationException("No arrival.");
        var lines=PassageReconciliation.Focus(east,history,editable,focus);
        Check.That(lines is [{Text:Line}] && lines.SequenceEqual(PassageReconciliation.Focus(east,history,editable)) &&
            ChapterEvidence.Reuse(east,focus,history,[]) is [{Score:2}],
            "A confirmed causal anchor must survive independent foreground revalidation.");
        var reversed=await Move(prior,"u19");
        var skipped=await Move(await Move(start,"r11"),"t84");
        foreach (var other in new[]{reversed,skipped,reached with {EditionDigest="other"}})
        {
            var fresh=ContinuityHistory.Match(edition,other,Page,true,new HashSet<int>{1});
            Check.That(ContinuityHistory.CausalTurns(edition,other).Count==0 && !fresh.Any(e=>e.Causal) &&
                ChapterEvidence.Reuse(east,focus,fresh,[])==null,
                "A supplied turn number, missing choice, reversal or stale publication revived a causal hint.");
        }
        var first=reached.State.Turns[0];
        var hidden=first with {Audit=first.Audit! with
            {Changes=first.Audit!.Changes.Select(c=>c with {KnownTo=[]}).ToArray()}};
        var privateRun=reached with {State=reached.State with {Turns=[hidden,..reached.State.Turns.Skip(1)]}};
        var clipped=reached with {Moments=[reached.Moments[0],reached.Moments[1] with {ReadThrough=1},reached.Moments[2]]};
        Check.That(ContinuityHistory.CausalTurns(edition,privateRun).Count==0 &&
            ContinuityHistory.CausalTurns(edition,clipped).Count==0 &&
            ContinuityHistory.CausalTurns(edition,JsonSerializer.Deserialize<SavedRun>(JsonSerializer.Serialize(reached))!)
                .SetEquals([1]),"A private or cut outcome leaked, or reload lost the verified cause.");
        var linked=Edition(true);
        var joined=linked.StartReading(null);
        var route=ReaderTurn.Open(linked,joined,MenuComposer.Local(linked,joined));
        foreach (var choice in new[]{"r11","t84"})
            route=await engine.AdvanceAsync(linked,route,new(Guid.NewGuid(),route.State.Revision,choice,false,null,null),null);
        Check.That(ContinuityHistory.Match(linked,route,Page,true).Any(e=>e is {Revision:1,Causal:true,CausalStarts:[0]}),
            "The explicit passage dependency lost a confirmed earlier decision with no overlapping terms.");
        Check.Throws<BookValidationException>(()=>AuthorialIntegrity.ValidateReferences(linked.Book,
            new() { PassageDependencies=[new("p34","r11","j72","A fabricated link.")] }),
            "An absent sentence became a causal anchor.");
        Console.WriteLine("Passed causal retrieval without shared wording, scoped sentence hints, reversal and replay.");
    }
}
