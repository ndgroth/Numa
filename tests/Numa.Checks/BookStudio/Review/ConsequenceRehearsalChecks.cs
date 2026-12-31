using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ConsequenceRehearsalChecks
{
    private const string Source="The shutters rattle against the wall.";
    private const string Opening="Four lamps remain lit.";
    private const string Changed="Only one lamp remains lit.";
    private const string Pledge="The tide still covers the lower steps.";
    private const string Hidden="The reserve shipment contains three silver bars.";

    internal static PublishedBook Edition(bool blocked=false)
    {
        var book=new BookEdition
        {
            Id="tides",Edition="1.0",FormatVersion=BookEdition.AuthorPolicyFormat,
            Title="Nightwatch",Author="Fixture",Description="A night watch.",StartScene="hut",Cover="cover.png",
            NarrativeStyle=new() { Tense="Present",Perspective="First person",Tone="Quiet" },IncidentalPolicy=new(),
            Facts=[new() { Id="h52",Kind="event",Label=Hidden }],
            Situations=[new("h12","protagonist","Lamps") {Minimum=0,Maximum=4,InitialValue=4}],
            Scenes=[
                new() {Id="hut",Chapter=1,Title="Desk",Location="Station",ViewpointName="Hal",Passage=Source,
                    Actions=[
                        new() {Id="n24",Label="Promise to return",Passage="I promise to return and put out three lights.",
                            Add=["h52"],SituationChanges=[new("h12"){Set=1}],Minutes=2,To=blocked ? "bypass" : "stairs"},
                        new() {Id="d11",Label="Say nothing",Passage="I slip out.",Minutes=2,To="stairs"}
                    ],
                    World=new() {Narrative=[new("return","n24","seed",Source,"I have a promise to keep.")]}},
                new() {Id="stairs",Chapter=2,Title="Steps",Location="Shore",ViewpointName="Hal",
                    Passage="The steps lead inland.",
                    Actions=[new() {Id="stairs-link",Label="Climb",Passage="I walk up.",Minutes=2,To="room"}]},
                new() {Id="room",Chapter=12,Title="Landing",Location="Shore",ViewpointName="Hal",
                    Passage=Opening+"\n\n"+Pledge,SituationClaims=[new("h12",4,0,Opening,Changed)],
                    World=new() {Narrative=[new("return","c21","abandon",Pledge,"I let my promise go.")]},
                    Actions=[
                        new() {Id="c21",Label="Give up the visit",Passage="I decide against going back."},
                        new() {Id="a61",Label="Go inside",Passage="I reach the door.",To="home"}
                    ]},
                new() {Id="home",Chapter=13,Title="Home",Location="House",ViewpointName="Hal",
                    Passage="The fire has burnt low.",Ending=true}
            ]
        };
        if (blocked) book.Scenes.Add(new()
        {
            Id="bypass",Chapter=3,Title="Track",Location="Fields",ViewpointName="Hal",
            Passage="There is a shorter crossing.",Actions=[
                new() {Id="f4",Label="Go home",Passage="I carry on.",To="home"}]
        });
        book.Validate();
        return new(book,new(),"proof-fixture",new Dictionary<string,string>());
    }

    internal static async Task RunAsync()
    {
        await ReviewLongRoutesAsync();
        var edition=Edition();
        var book=edition.Book;
        var original=JsonSerializer.Serialize(book,JsonSerializerOptions.Web);
        var atlas=ManuscriptAtlas.For(book);
        Check.That(ReferenceEquals(atlas,ManuscriptAtlas.For(book)) && atlas.Coverage.Count==10 &&
            atlas.Coverage.Single(c=>c.Category=="Narrative") is {Covered:1,Total:1} &&
            atlas.Coverage.All(c=>c.Score is >=0 and <=100) && atlas.Issues.All(c=>c.Depth=="Supporting"),
            "The atlas did not keep separate dimensions, role depth and a revision-scoped projection.");
        var physical=atlas.Connections.Single(c=>c.Category=="Physical" && c.Action=="n24");
        var trial=await ConsequenceRehearsal.RunAsync(edition,physical);
        Check.That(trial is {Status:"Verified",Divergence:1,SameContinuation:true,Chosen.Status:"Reached",
            Alternative.Status:"Reached",Chosen.Impact.DirectChanges:>0} &&
            trial.Chosen.Steps.Select(s=>s.Action).SequenceEqual(["n24","stairs-link"]) &&
            trial.Alternative.Steps.Select(s=>s.Action).SequenceEqual(["d11","stairs-link"]) &&
            trial.Chosen.Passage!.Contains(Changed) && trial.Alternative.Passage!.Contains(Opening) &&
            !JsonSerializer.Serialize(trial).Contains(Hidden),
            "An independently replayed choice failed to change the later opening or exposed a private fact.");
        var repeated=await ConsequenceRehearsal.RunAsync(edition,physical);
        Check.That(JsonSerializer.Serialize(trial)==JsonSerializer.Serialize(repeated),
            "The same compiled edition did not reproduce both paths.");
        var setup=atlas.Connections.Single(c=>c.Category=="Narrative" && c.Action=="n24");
        var abandoned=await ConsequenceRehearsal.RunAsync(edition,setup);
        Check.That(abandoned.Status=="Intentionally unresolved" && abandoned.Chosen.Steps[^1].Action=="c21" &&
            abandoned.Alternative.Steps.All(s=>s.Action!="c21"),
            "An explicit abandonment must be played and cannot be imposed on the route without the promise.");
        var blocked=Edition(true);
        var other=ManuscriptAtlas.For(blocked.Book).Connections.Single(c=>c.Category=="Narrative" && c.Action=="n24");
        var unreachable=await ConsequenceRehearsal.RunAsync(blocked,other);
        Check.That(unreachable.Chosen.Status=="Unreachable" && unreachable.Status=="Unreachable" &&
            unreachable.Chosen.Passage==null,"A later chapter number alone proved a payoff.");
        var key=ManuscriptIntelligence.Evidence(book,"current",default).Single(e=>e.Link.Quote==Pledge).Key;
        var policy=ManuscriptIntelligence.Approve(book,"current",new(),[key],default);
        Check.That(policy.PassageDependencies is [{Quote:Pledge}] && book.AuthorPolicy==null &&
            JsonSerializer.Serialize(book,JsonSerializerOptions.Web)==original,
            "Rehearsal or selective approval mutated the canonical edition.");
        await Check.ThrowsAsync<InvalidDataException>(()=>ConsequenceRehearsal.RunAsync(edition,physical with {Quote="Different"}),
            "A manufactured citation entered the rehearsal.");
        await Check.ThrowsAsync<OperationCanceledException>(()=>ConsequenceRehearsal.RunAsync(edition,physical,new(true)),
            "A cancelled path search still ran.");
        Console.WriteLine("Passed ten-dimensional evidence, paired Studio replay, selective approval, explicit abandonment and unreachable routes.");
    }

    private static async Task ReviewLongRoutesAsync()
    {
        // More than 640 navigation edges. A private arc can supply aggregate
        // structure, and a public rule can lack an approvable quotation.
        var book=new BookEdition
        {
            Id="watch",Edition="1.0",FormatVersion=BookEdition.AuthorPolicyFormat,
            Title="The ascent",Author="Fixture",Description="A winding path.",StartScene="s1",Cover="cover.png",
            NarrativeStyle=new() { Tense="Present",Perspective="First person",Tone="Quiet" },IncidentalPolicy=new(),
            Facts=[new() {Id="mark",Kind="knowledge",Label="The tower signalled twice.",ReaderVisible=true},
                new() {Id="post",Kind="knowledge",Label="The cottage bears a blue sign.",ReaderVisible=true},
                new() {Id="silent",Kind="event",Label=Hidden}],
            Arcs=[
                new() {Id="echo",Title=Hidden,Beats=[
                    new() {Id="bell",Title="Sound",Scenes=["s1"]},
                    new() {Id="echo",Title="Reply",Scenes=["s319"]}]},
                new() {Id="fork",Title=Hidden,Beats=[
                    new() {Id="two",Title="One beat with two locations",Scenes=["s2","s312"]}]}
            ]
        };
        for (int n=1;n<=321;n++)
            book.Scenes.Add(new()
            {
                Id=$"s{n}",Chapter=n,Title=$"Step {n}",Location="Hill",Passage="Clouds drift over the plain.",
                Actions=[
                    new() {Id=$"a{n}",Label="Listen",Passage="I hear a chime.",To=$"s{n+1}",
                        Add=n==1 ? ["mark"] : n==3 ? ["silent"] : n==64 ? ["post"] : [],
                        Requires=n==2 ? ["mark"] : n==4 ? ["silent"] : n==66 ? ["post"] : []},
                    new() {Id=$"b{n}",Label="Hurry",Passage="I run ahead.",To=$"s{n+1}"}
                ]
            });
        book.Scenes.Add(new() {Id="s322",Chapter=322,Title="Peak",Location="Summit",Passage="The sea glows.",Ending=true});
        book.Validate();
        var atlas=ManuscriptAtlas.For(book);
        Check.That(!atlas.Truncated && atlas.Limits.Count==0 && atlas.Connections.Count(c=>c.Category=="Story")==642 &&
            atlas.Narrative is {ContinuingArcs:1,Arcs:2,Setups:0} &&
            atlas.Coverage.Single(c=>c.Category=="Narrative") is {Covered:1,Total:2} &&
            atlas.Coverage.Single(c=>c.Category=="Causal") is {Covered:2,Total:321} &&
            atlas.CitedOrigins==0 && atlas.Proposals.Count==0 && !JsonSerializer.Serialize(atlas).Contains(Hidden),
            "The atlas confused guards, citations and private arc beats or discarded routes below the global capacity.");
        var link=atlas.Connections.Single(c=>c.Category=="Causal" && c.Action=="a64");
        var trial=await ConsequenceRehearsal.RunAsync(new(book,new(),"walk",new Dictionary<string,string>()),link);
        Check.That(link is {Anchored:false,CanPropose:false,Quote:""} &&
            trial is {Status:"Verified",Divergence:64,SameContinuation:true,Attempts:<96},
            "A distant unquoted prerequisite must remain advisory while leaving time to verify the later command.");
    }
}
