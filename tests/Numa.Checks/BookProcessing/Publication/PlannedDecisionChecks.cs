using Numa.BookStudio;
using Numa.Core;

namespace Numa.Checks;

internal static class PlannedDecisionChecks
{
    internal static Task RunAsync()
    {
        static PlannedDecisionProof Prove(BookEdition book) =>
            new AgencyPlaytest(book).ProvePlan("s2","p8","q5","t0","s6","m2","n8");

        var edition = Workshop();
        var probe = new AgencyPlaytest(edition);
        var verified = probe.ProvePlan("s2","p8","q5","t0","s6","m2","n8");
        Check.That(verified is { Verified:true,Steps:2,FirstWitnessed:true,SecondWitnessed:false,
            FirstSuggested:true,SecondSuggested:true },
            $"A witnessed decision and a solitary alternative each earn their own action after reload. Got {verified.Status}.");
        Check.That(probe.ProvePlan("s2","q5","p8","t0","s6","n8","m2") is
            { Verified:true,FirstWitnessed:false,SecondWitnessed:true } &&
            !probe.ProvePlan("s2","p8","q5","t0","s6","n8","m2").Verified &&
            !probe.ProvePlan("s2","p8","q5","t0","s6","m2","m2").Verified,
            "The proof preserves the direction of both decisions and cannot reuse a single return.");
        Check.Throws<OperationCanceledException>(() => probe.ProvePlan("s2","p8","q5","t0","s6","m2","n8",new(true)),
            "A cancelled plan cannot reuse an earlier test.");
        Check.Throws<BookValidationException>(() => Prove(Workshop("blocked")),
            "An outcome leaving no way onward fails edition validation before replay.");
        foreach (var mode in new[] { "one-sided","same-result","same-return","skip","lost","alias",
            "locked","diverge","repeat","premature","change","alias-on-return" })
            Check.That(!Prove(Workshop(mode)).Verified,$"The {mode} plan cannot qualify as a verified pair.");
        Compiled();
        Console.WriteLine("Passed mutually exclusive planned choices, witnessed memory, skipped decision, common continuation and one-use return.");
        return Task.CompletedTask;
    }

    private static BookEdition Workshop(string mode="")
    {
        static Scene At(string id,int chapter,List<StoryAction> actions,bool ending=false) => new()
        {
            Id=id,Chapter=chapter,Title="The workshop",Location="The mill",ViewpointId="sana",ViewpointName="Sana",
            Passage="Sana entered the workshop.",Actions=actions,Ending=ending
        };
        var first = At("s2",2,[
            new() { Id="p8",Label="Read the first number to Jo",Passage="Sana read the first number to Jo.",
                EmotionalEffect=new("jo","Curious","I wondered who had written it.","Jo studied the page."),Add=["u"],To="s4" },
            new() { Id="q5",Label="Draw the machine",Passage=mode=="same-result" ? "Sana read the first number to Jo." :
                "Sana sketched a shadow on the axle.",Add=mode=="one-sided" ? [] : ["v"],
                Requires=mode=="locked" ? ["w"] : [],To=mode=="diverge" ? "s7" : "s4" },
            new() { Id="t0",Label="Walk on",Passage="Sana kept walking.",Add=mode=="skip" ? ["u"] : [],To="s4" }
        ]);
        first.People.Add(new() { Id="jo",Name="Jo",SubjectName="Sana",CanConverse=true,ObservesActions=true,HearsSpeech=true });
        var middle = At("s4",5,[
            new() { Id="a5",Label="Take the stairs",Passage="Sana went upstairs.",To="s6",
                Remove=mode=="lost" ? ["u"] : [] }
        ]);
        if (mode=="premature") middle.Actions.Add(new() { Id="b7",Label="Ask Jo to repeat the number",
            Passage="Jo turned away." });
        var later = At("s6",8,[
            new() { Id="m2",Label="Ask Jo to repeat the number",Passage="Sana asked Jo to repeat it.",
                Aliases=mode=="alias-on-return" ? ["Return to the mill"] : [],
                Requires=["u"],Remove=mode=="repeat" ? [] : ["u"],Add=mode is "blocked" or "change" ? ["w"] : [] },
            new() { Id="n8",Label="Compare the sketch with the plans",Passage=mode=="same-return" ?
                "Sana asked Jo to repeat it." : "Sana held up the sketch.",Requires=["v"],Remove=["v"] },
            new() { Id="h6",Label="Return to the mill",Passage="Sana crossed the yard.",
                Forbids=mode is "blocked" or "change" ? ["w"] : [],To="s7" }
        ]);
        later.People.Add(new() { Id="jo",Name="Jo",SubjectName="Sana",CanConverse=true,ObservesActions=true,HearsSpeech=true });
        if (mode=="alias") later.Actions.Add(new() { Id="y",Label="Test the wheel",Aliases=["Ask Jo to repeat the number"],
            Passage="Sana spun the wheel.",Forbids=["u"] });
        if (mode=="change") later.Actions.Add(new() { Id="alternative",Label="Take the other stairs",
            Passage="Sana went outside.",To="s7" });
        return new()
        {
            Id="wheel",Edition="1.0",FormatVersion=BookEdition.PsychologyFormat,Title="A wheel",Author="Writer",
            Cover="cover.jpg",Description="At the mill",StartScene="s1",IncidentalPolicy=new(),
            NarrativeStyle=new() { Tense="Past",Perspective="Third person",Tone="Quiet" },
            Characters=[new() { Id="sana",Name="Sana" },new() { Id="jo",Name="Jo" }],
            Scenes=[At("s1",1,[new() { Id="move",Label="Open the door",Passage="Sana went in.",To="s2" }]),
                first,middle,later,At("s7",9,[],true)],
            Facts=[
                new() { Id="u",Kind="event",Label="A reading." },
                new() { Id="v",Kind="event",Label="A drawing." },
                new() { Id="w",Kind="event",Label="A delay." }
            ]
        };
    }

    private static void Compiled()
    {
        const string first = "Ina opened her notebook beside the river.";
        const string later = "Ina examined the map at the harbour.";
        var source = new ImportedBook("River.md","river-test",2,[
            new(1,"The river",[new("left",1,1,first)]), new(2,"The map",[new("right",2,2,later)])],[]);
        var draft = FullBookCompiler.CreateDraft(source,new("The river","Author","",["Ina"]));
        var role = draft.Cast.Single(p => p.Name=="Ina").Id;
        var route = draft.Scenes.Where(s => s.Viewpoint == role).OrderBy(s => s.Order).ToArray();
        const string a = "Sketch the riverbank", b = "Record the boat names";
        const string aa = "Align the sketch with the map", bb = "Look for the boat names in the key";
        route[0].Choices.Add(new(a,"Ina traced the bend in the bank.","",null,null,aa,
            "Ina checked the outline of the bend against the map.")
            { ChoiceEvidence=route[0].Evidence[0],CallbackTarget=new(route[1].Order,route[1].Evidence[0]) });
        route[0].Choices.Add(new(b,"Ina copied three names.","",null,null,bb,
            "Ina ran down the list in the map key.")
            { ChoiceEvidence=route[0].Evidence[0],CallbackTarget=new(route[1].Order,route[1].Evidence[0]) });
        var package = EditionCompiler.Rehearse(draft,source,[role]);
        var origin = package.Book.Scenes.Single(s => s.Actions.Any(c => c.Label == a));
        var target = package.Book.Scenes.Single(s => s.Actions.Any(c => c.Label == aa));
        string Opening(string label) => origin.Actions.Single(c => c.Label == label).Id;
        string Closing(string label) => target.Actions.Single(c => c.Label == label).Id;
        var proof = new AgencyPlaytest(package).ProvePlan(origin.Id,Opening(a),Opening(b),
            Opening(route[0].Choices[0].Label),target.Id,Closing(aa),Closing(bb));
        Check.That(proof is { Verified:true,Steps:1,FirstWitnessed:false,SecondWitnessed:false },
            $"A compiled pair advances to a later encounter and preserves the original way out. Got {proof.Status}.");
    }
}
