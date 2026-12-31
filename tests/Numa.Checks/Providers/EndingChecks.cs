using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Intelligence;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class EndingChecks
{
    private const string Source = "The lamp stood by the window.";
    private const string First = "I lit the lamp.";
    private const string Other = "I left the wick untouched.";
    private const string Typed = "I turned to the last entry in the log.";
    private const string Last = "I locked the door.";
    private const string Ending = "The tide had turned.";
    private const string Promise = "I still owed the crew a visit.";
    private const string Relationship = "I trusted Mara with the keys.";
    private const string PrivateRelationship = "Mara secretly doubted my account.";
    private const string Epilogue = "The light shone across the bay until morning.";
    private const string PrivateEpilogue = "Mara took a different boat.";

    private static PublishedBook Edition(bool enabled=true,bool invalid=false,IReadOnlyList<ClosingRule>? rules=null)
    {
        var book=new BookEdition
        {
            Id="signal-house", Title="The Signal House", Author="Writer", Description="A coastal watch.",
            FormatVersion=BookEdition.AuthorPolicyFormat, Edition="1.0", Cover="cover.png", StartScene="lamp",
            NarrativeStyle=new() { Tense="Past", Perspective="First person", Tone="Quiet" }, IncidentalPolicy=new(),
            AuthorPolicy=new() { Epilogue=enabled, ClosingRules=rules, EpiloguePassages=new Dictionary<string,string>
                { ["lit"]=Epilogue, ["private-crossing"]=PrivateEpilogue } },
            Characters=[new() { Id="keeper",Name="Kit" },new() { Id="sailor",Name="Mara" }],
            Facts=[
                new() { Id="lit", Kind="event", Label="The lantern was lit.", ReaderVisible=true, KnownTo=["keeper"] },
                new() { Id="private-crossing", Kind="event", Label="Mara chose another boat.",
                    ReaderVisible=!invalid, KnownTo=["sailor"] },
                new() { Id="trust",Kind="relationship",Label=Relationship,ReaderVisible=true,
                    Relationship=new("keeper","sailor","trust") },
                new() { Id="doubt",Kind="relationship",Label=PrivateRelationship,ReaderVisible=true,
                    Relationship=new("sailor","keeper","trust") }
            ],
            Scenes=[
                new()
                {
                    Id="lamp", Title="Window", Chapter=1, Location="Tower", Passage=Source,
                    ViewpointId="keeper", ViewpointName="Kit",
                    World=new() { Narrative=[new("crew","light","seed",Source,Promise)] },
                    Actions=[
                        new() { Id="light",Label="Light the lamp",Passage=First,To="desk",
                            Add=["lit","private-crossing","trust","doubt"] },
                        new() { Id="leave",Label="Leave it dark",Passage=Other,To="desk",Add=["private-crossing"] }
                    ]
                },
                new() { Id="desk", Title="Desk", Chapter=2, Location="Tower", Passage="The log lay open.",
                    ViewpointId="keeper",ViewpointName="Kit",
                    Actions=[new() { Id="read",Label="Inspect the log",Passage=Typed,To="gate" }] },
                new() { Id="gate", Title="Gate", Chapter=3, Location="Door", Passage="My key fitted the lock.",
                    ViewpointId="keeper",ViewpointName="Kit",
                    Actions=[new() { Id="lock",Label="Lock the door",Passage=Last,To="shore" }] },
                new() { Id="shore", Title="Shore", Chapter=4, Location="Beach", Passage=Ending,
                    ViewpointId="keeper",ViewpointName="Kit",Ending=true }
            ]
        };
        return new(book,new WorldGuide(),enabled ? "epilogue-on" : "epilogue-off",new Dictionary<string,string>());
    }

    private static async Task<SavedRun> FinishAsync(PublishedBook book,string choice)
    {
        var start=PreviewNavigation.Open(book,StoryEngine.Start(book.Book));
        var chosen=await PreviewNavigation.AdvanceAsync(book,start,choice,null,()=>null);
        var typed=await PreviewNavigation.AdvanceAsync(book,chosen,null,"Inspect the log",()=>null);
        var interim=await EndingAgent.PrepareAsync(book,typed);
        Check.That(interim.Moments[^1].Closing==null && EndingAgent.Project(book,interim)==null,
            "A reading received an afterword before the ending.");
        var end=await PreviewNavigation.AdvanceAsync(book,typed,"lock",null,()=>null);
        var executor=new AiExecutor();
        using var work=new ReadingWork(new("closure",end.State.Id,end.State.Revision,book.Digest,Guid.NewGuid()),
            executor:executor);
        var prepared=await EndingAgent.PrepareAsync(book,end);
        var trace=executor.Activity.Snapshot("closure",end.State.Id,book.Digest);
        Check.That(trace.Any(x=>x.Sender==AgentNames.Display(AgentRole.Ending) &&
            x.Recipient==AgentNames.Display(AgentRole.Memory) && x.Status==AgentExchangeStatus.Answered) &&
            executor.Snapshot("closure",end.State.Id,book.Digest).Count==0 && prepared.State==end.State &&
            prepared.Moments[^1].Text==end.Moments[^1].Text && prepared.Moments[^1].Text.EndsWith(Ending,StringComparison.Ordinal),
            "The ending changed story state or prose, or required model work.");
        return prepared;
    }

    internal static async Task RunAsync()
    {
        var book=Edition();
        var save=await FinishAsync(book,"light");
        var afterword=EndingAgent.Project(book,save);
        Check.That(afterword is { Epilogue:Epilogue, Decisions:[{Turn:1,Chapter:1,Outcome:First},
                {Turn:2,Chapter:2,Outcome:Typed},{Turn:3,Chapter:3,Outcome:Last}] }
            && afterword.Relationships.Contains(Relationship) && afterword.OpenQuestions.Contains(Promise),
            "The ending lost an independently authored consequence of a typed decision.");
        string projected=JsonSerializer.Serialize(afterword,JsonSerializerOptions.Web);
        Check.That(new[] { Other,"Inspect the log",PrivateEpilogue,PrivateRelationship }.All(t=>!projected.Contains(t)) &&
            !JsonSerializer.Serialize(save.Moments[^1].Closing).Contains(First),
            "A private prompt, unselected or other-role passage reached the afterword or its stored receipt.");
        var loaded=JsonSerializer.Deserialize<SavedRun>(JsonSerializer.Serialize(save,JsonSerializerOptions.Web),
            JsonSerializerOptions.Web)!;
        Check.That(JsonSerializer.Serialize(EndingAgent.Project(book,loaded),JsonSerializerOptions.Web)==projected,
            "Reload changed the closing evidence.");
        var final=save.Moments[^1];
        SavedRun WithFinal(Moment moment) => save with { Moments=[..save.Moments.SkipLast(1),moment] };
        var receipt=final.Closing!;
        Check.That(EndingAgent.Project(book,save with { EditionDigest="foreign" })==null &&
            EndingAgent.Project(book,save with { State=save.State with { Branch=new(1,"A different path.") } })==null &&
            EndingAgent.Project(book,WithFinal(final with { ViewpointId="sailor" }))==null &&
            EndingAgent.Project(book,WithFinal(final with { Closing=receipt with { Actor="sailor" } }))==null &&
            EndingAgent.Project(book,WithFinal(final with { Closing=receipt with { Version=1,Decisions=[2] } }))==null &&
            EndingAgent.Project(book,WithFinal(final with { Closing=receipt with { Decisions=[0] } }))==null &&
            EndingAgent.Project(book,save with { Moments=[..save.Moments.Take(2),save.Moments[2] with {Request=Typed},final] })==null &&
            EndingAgent.Project(book,save with { Moments=[save.Moments[0],save.Moments[1] with {Text=Other},
                ..save.Moments.Skip(2)] })==null,
            "A stale receipt, different route, typed turn or undelivered passage survived projection.");
        var unearned=await FinishAsync(book,"leave");
        var disabled=Edition(enabled:false);
        Check.That(EndingAgent.Project(book,unearned) is { Epilogue:null } &&
            EndingAgent.Project(disabled,await FinishAsync(disabled,"light")) is { Epilogue:null },
            "An absent fact or disabled author permission granted an epilogue.");
        Check.Throws<BookValidationException>(()=>Edition(invalid:true).Book.Validate(),
            "The edition accepted an epilogue keyed to a non-visible fact.");
        await ConditionalAsync();
    }

    private static async Task ConditionalAsync()
    {
        var fallback=new ClosingRule("tower",1,"epilogue","The door stayed shut.") { Decisions=["lock"] };
        var both=new ClosingRule("tower",3,"epilogue","The crew saw the tower from the channel.")
            {Requires=["lit","trust"],Decisions=["read","light","lock"]};
        var answer=new ClosingRule("answer",2,"reply","I kept the second key.")
            {CharacterId="sailor",Requires=["trust"],Question="What did you keep?"};
        var rules=new ClosingRule[]
        {
            fallback,both,answer,
            new("courier",4,"letter","Thank you for keeping watch.") {CharacterId="sailor",Decisions=["read"]},
            new("memo",1,"message","I will return at dusk.") {CharacterId="keeper",Requires=["lit"]},
            new("fate",1,"outcome","Mara kept her appointment.") {CharacterId="sailor",Requires=["trust"]},
            new("private",5,"epilogue",PrivateEpilogue) {Requires=["lit"],Forbids=["private-crossing"]},
            new("dark",9,"epilogue","Nobody lit the lantern.") {Decisions=["leave"],Forbids=["lit"]}
        };
        var book=Edition(rules:rules);
        var save=await FinishAsync(book,"light");
        var closing=EndingAgent.Project(book,save)!;
        Check.That(closing.Epilogue==both.Text+"\n\n"+Epilogue &&
            closing.Material.Select(m=>m.Kind).SequenceEqual(["letter","reply","message","outcome"]) &&
            closing.Material[1] is {Character:"Mara",Question:"What did you keep?"} &&
            !JsonSerializer.Serialize(closing).Contains("private-crossing"),
            "Closing alternatives lost their order, witnessed decision or visibility constraints.");
        var other=EndingAgent.Project(book,await FinishAsync(book,"leave"));
        Check.That(other?.Epilogue==rules[^1].Text+"\n\n"+fallback.Text && other.Material.Count==0,
            "A different route inherited a relationship or an unavailable correspondent.");
        var dormant=Edition(enabled:false,rules:rules);
        Check.That(EndingAgent.Project(dormant,await FinishAsync(dormant,"light")) is
            {Epilogue:null, Material.Count:0},"Dormant closing passages were shown.");
        foreach (var invalid in new[]{both with {Decisions=["missing"]},both with {Forbids=["lit"]},
            answer with {Question=null},answer with {CharacterId="missing"},answer with {Version=3}})
            Check.Throws<BookValidationException>(()=>Edition(rules:[invalid]).Book.Validate(),
                "The book accepted invalid ending conditions.");
        Check.Throws<BookValidationException>(()=>Edition(rules:[both,both]).Book.Validate(),
            "Equally ranked alternatives in the same group must fail publication.");
        Console.WriteLine("Passed conditional endings, private typed input, exclusive passages and approved correspondence.");
    }
}
