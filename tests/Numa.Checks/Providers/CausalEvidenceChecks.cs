using System.Text.Json;
using Numa.Core;
using Numa.Intelligence;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class CausalEvidenceChecks
{
    private const string Item="q771",Pass="f331",Signal="f559",Trust="r552",Private="r004";
    private const string Hidden="The pilot distrusts the clerk.";

    internal static async Task RunAsync()
    {
        await Route(false);
        await Route(true);
        Console.WriteLine("Passed bilingual custody, removal, aliases, relationship visibility and reversal checks.");
    }

    private static async Task Route(bool french)
    {
        string Text(string en,string fr)=>french ? fr : en;
        var objectName=Text("tin badge","insigne en étain");
        var alias=Text("the ferryman","le passeur");
        var possession=Text("I held my tin badge.","Je tenais mon insigne en étain.");
        var status=Text("The visitor permit was on the counter.","Le permis de visite était sur le comptoir.");
        var light=Text("The amber lamp shone.","La lampe ambrée brillait.");
        var encounter=Text("The ferryman waited in the rain.","Le passeur attendait sous la pluie.");
        var privateLine=Text("The galley door rattled.","La porte de la cuisine vibrait.");
        var passage=string.Join(' ',possession,status,light,encounter,privateLine);
        var give=Text("I handed it to Jules.","Je le confiai à Jules.");
        ScenePerson Partner()=>new() { Id="pilot",Name="Jules",Aliases=[alias] };
        var edition=new BookEdition
        {
            Id="estuary",Edition="1.0",Title="Along the wharf",Author="Fixture",Cover="cover.png",
            FormatVersion=BookEdition.DeliberationFormat,Description="A night crossing.",StartScene="a13",
            NarrativeStyle=new() { Tense="Past",Perspective="First person",Tone="Quiet" },IncidentalPolicy=new(),
            Characters=[new() {Id="clerk",Name="Noa"},new() {Id="pilot",Name="Jules"}],
            Facts=[
                new() {Id=Signal,Kind="event",Label="Signal active",ReaderVisible=true,KnownTo=["clerk"],
                    Assertions=[light,"Unpublished comparison wording."]},
                new() {Id=Pass,Kind="event",Label="Permission granted",ReaderVisible=true,KnownTo=["clerk"],
                    Assertions=[Text("visitor permit","permis de visite")]},
                new() {Id=Trust,Kind="relationship",Label="I trust my guide.",ReaderVisible=true,
                    Relationship=new("clerk","pilot","trust")},
                new() {Id=Private,Kind="relationship",Label=Hidden,ReaderVisible=true,
                    Relationship=new("pilot","clerk","trust"),Assertions=[privateLine]}
            ],
            Scenes=[
                new() {Id="a13",Chapter=1,Title="Office",Location="Desk",ViewpointId="clerk",ViewpointName="Noa",
                    Passage=Text("I wore a tin badge.","Je portais un insigne en étain."),
                    Possessions=[new(Item,objectName,"clerk")],
                    Actions=[
                        new() {Id="issue",Label=Text("Sign up","Signer"),Passage=Text("I signed.","Je signai."),
                            Add=[Signal,Pass],To="b25"},
                        new() {Id="wait",Label=Text("Wait","Attendre"),Passage=Text("I waited.","Je patientai."),To="b25"}]},
                new() {Id="b25",Chapter=2,Title="Stairs",Location="Steps",ViewpointId="clerk",ViewpointName="Noa",
                    Passage=Text("Jules raised a hand.","Jules leva la main."),People=[Partner()],
                    Actions=[
                        new() {Id="loan",Label=Text("Accept","Accepter"),Passage=give,Handoff=new(Item,"clerk","pilot"),
                            Requires=[Pass],Remove=[Pass],Add=[Trust,Private],To="c32"},
                        new() {Id="pass",Label=Text("Ignore the request","Ignorer la demande"),
                            Passage=Text("I shook my head.","Je secouai la tête."),To="c32"}]},
                new() {Id="c32",Chapter=5,Title="Locks",Location="Canal",ViewpointId="clerk",ViewpointName="Noa",
                    Passage=Text("Jules followed me.","Jules me suivit."),People=[Partner()],
                    Actions=[
                        new() {Id="retrieve",Label=Text("Ask for it back","Le réclamer"),
                            Passage=Text("Jules gave it back.","Jules me le rendit."),Handoff=new(Item,"pilot","clerk"),
                            Requires=[Trust],Add=[Pass],To="d45"},
                        new() {Id="cross",Label=Text("Cross now","Traverser"),Passage=Text("I crossed.","Je traversai."),To="d45"}]},
                new() {Id="d45",Chapter=29,Title="Wharf",Location="Dock",ViewpointId="clerk",ViewpointName="Noa",
                    Passage=passage,People=[Partner()],
                    Actions=[
                        new() {Id="use",Label="Display the token",Passage="Hidden alternate outcome.",Held=new(Item,"clerk"),To="e66"},
                        new() {Id="launch",Label="Request passage",Passage="The boat approached.",
                            Requires=[Signal,Trust,Private],Forbids=[Pass],To="e66"},
                        new() {Id="leave",Label="Turn away",Passage="I walked away.",To="e66"}]},
                new() {Id="e66",Chapter=30,Title="Shore",Location="Home",ViewpointId="clerk",ViewpointName="Noa",
                    Passage="The coast was deserted.",Ending=true}
            ]
        };
        edition.Validate();
        var book=new PublishedBook(edition,new(),new string(french ? 'A' : 'B',64),new Dictionary<string,string>());
        var state=book.StartReading(null);
        var origin=ReaderTurn.Open(book,state,MenuComposer.Local(book,state));
        var engine=new ReaderTurn(()=>null,(b,s,_)=>Task.FromResult(MenuComposer.Local(b,s)),(_,_,_)=>null);
        Task<SavedRun> Move(SavedRun from,string id)=>engine.AdvanceAsync(book,from,
            new(Guid.NewGuid(),from.State.Revision,id,false,null,null),null);
        var issued=await Move(origin,"issue");
        var loan=await Move(issued,"loan");
        var target=book.Scene("d45");
        int At(string line)=>passage.IndexOf(line,StringComparison.Ordinal);
        var hint=ChapterEvidence.Build(edition,loan,[target],[],default).Single();
        Check.That(hint.Sentences.Any(s=>s.Start==At(possession) && s.Revisions.Contains(2)) &&
            hint.Sentences.Any(s=>s.Start==At(light) && s.Revisions.Contains(1)) &&
            ContinuityHistory.Match(book,loan,passage).Count==0,
            "The guarded future sentence lost a confirmed cause or disclosed an unreached page.");

        var arrived=await Move(loan,"cross");
        using var bus=AgentBus.Offline();
        StoryWriter.RegisterEvidence(bus,book,arrived);
        var events=await bus.AskAsync(AgentRole.Director,new StoryWriter.EarlierDecisions());
        var transfer=events.Single(e=>e.Revision==2);
        var editable=PassageRepairs.EditableRange(book,arrived) ?? throw new InvalidOperationException("No arrival.");
        var lines=PassageReconciliation.Focus(target,events,editable,hint);
        var links=PassageReconciliation.Conditions(lines,events);
        int Number(string text)=>lines.Single(l=>l.Text==text).Number;
        Check.That(StoryEngine.Available(edition,arrived.State).All(a=>a.Id!="use") &&
            transfer.Outcome==give && transfer.CausalStarts.Contains(At(encounter)) &&
            events.Any(e=>e.Revision==1 && e.CausalStarts.Contains(At(light))) &&
            !events.Any(e=>e.CausalStarts.Contains(At(privateLine))) &&
            links.Contains(new(Number(possession),transfer.Number,"handedAway")) &&
            links.Contains(new(Number(status),transfer.Number,"cleared")) &&
            lines.SequenceEqual(PassageReconciliation.Focus(target,events,editable)),
            "A reached passage lost its exact custody, absence, alias or visible relationship evidence.");
        var json=JsonSerializer.Serialize(new {events,links},JsonSerializerOptions.Web);
        Check.That(!new[]{Item,Pass,Signal,Trust,Private,Hidden,"Unpublished","alternate","Display the token"}
            .Any(s=>json.Contains(s,StringComparison.Ordinal)),"Unplayed material entered a causal consultation.");

        IReadOnlyList<ContinuityEvent> History(SavedRun save)=>ContinuityHistory.Match(book,save,passage,true);
        bool Lost(SavedRun save)=>History(save).Any(e=>e.Conditions.Any(c=>c.Effect==CausalEffect.HandedAway));
        var returned=await Move(loan,"retrieve");
        var skipped=await Move(await Move(issued,"pass"),"cross");
        var never=await Move(await Move(await Move(origin,"wait"),"pass"),"cross");
        Check.That(History(returned).Concat(History(skipped)).Concat(History(never)).All(e=>e.Conditions.Length==0) &&
            StoryEngine.Available(edition,returned.State).Any(a=>a.Id=="use") &&
            Lost(JsonSerializer.Deserialize<SavedRun>(JsonSerializer.Serialize(arrived))!),
            "A return or a skipped event became proof of loss, or a reload lost the actual transfer.");
        var item=arrived.State.PersonalItems.Single(i=>i.SourceId==Item);
        var duplicate=item with {Id=Guid.NewGuid(),SourceId=null,HolderId="clerk"};
        var cut=arrived.Moments.ToList();
        cut[1]=cut[1] with {PersonalItems=[]};
        Check.That(!Lost(arrived with {Moments=cut}) &&
            !Lost(arrived with {State=arrived.State with {PersonalItems=[item,duplicate]}}) &&
            !Lost(arrived with {State=arrived.State with {PersonalItems=[]}}) &&
            !Lost(arrived with {EditionDigest="other"}),"An absent receipt or an ambiguous copy became proof of custody.");
    }
}
