using System.Text.Json;
using Numa.Core;

namespace Numa.Checks;

internal static class OfflineConnectionChecks
{
    private const string Definition = "In Sera, talume means the opening bell.";
    private const string Later = "A tide chime rings twice.";
    private const string Effect = "The sluices stand wide open.";

    internal static void Run()
    {
        var edition = Edition(Definition,"The opening bell is called a tide chime.",Later);
        var marked = Mark(edition,"talume");
        var later = Reach(edition,marked);
        var offer = Link(edition,later);
        Check.That(offer?.Connection is { Relation:"alias", Quote:Later } && offer.Passage.Contains(Definition) &&
            StoryEngine.MatchAction(StoryEngine.Available(edition,later),offer.Label) == offer.Id,
            "a word acquired at a different encounter bridges two names on this character's route");
        var compared = Step(edition,later,offer!.Id);
        Check.That(Link(edition,compared) == null && compared.Minute == later.Minute &&
            compared.Facts.SequenceEqual(later.Facts) && compared.Turns[^1].Passage == offer.Passage,
            "the comparison is optional, one-use and changes no public facts or story time");
        var french = Edition("En Orane, talume signifie le sablier.","Le sablier est appelé horloge lente.",
            "Une horloge lente pend au mur.");
        Check.That(Link(french,Reach(french,Mark(french,"talume")))?.Connection is { Relation:"alias" },
            "definitions in a different book give the same unfamiliar term its own local meaning");
        const string chime = "A talume means the tide chime.";
        var first = Edition("I find the talume.","A boat drifts away.",Later,prelude:chime);
        Check.That(Link(first,Reach(first,Mark(first,"the talume")))?.Connection is { Relation:"alias" },
            "a definition known at revision zero uses the same article handling as the cue");
        var crossed = Edition("I see the word talume.","A boat drifts away.",Later,prelude:"Day breaks.",alternate:true);
        crossed.Scenes[^1].Actions[0] = new() { Id="commit",Label="Read the chart",Passage=chime,To="register" };
        foreach (var book in new[]
        {
            crossed,
            Edition(Definition,"The opening bell is called a tide chime.","A tide chimes twice."),
            Edition(chime,"Talume no longer means the tide chime.",Later),
            Edition(chime,"Talume means the iron gate.",Later),
            Edition("A talume is called a tide chime.","Talume is called a bone key.",Later),
            Edition("I see the word talume.","Perhaps talume means the tide chime.",Later),
            Edition("I see the word talume.","“Talume means the tide chime.”",Later),
            Edition("I see the word talume.",chime,Later,other:true),
            Edition("I see the word talume.","A boat drifts away.",Later,prelude:chime,alternate:true)
        })
            Check.That(Link(book,Reach(book,Mark(book,"talume"))) == null,
                "a fragment, conflicting definition, speculation, quotation or another perspective cannot connect two passages");

        var learned = Edition("I see the word talume.","A register lies open.",Later);
        learned.Scenes[0].Actions.Add(new() { Id="inspect", Label="Read the register", Passage=chime });
        var choice = Mark(learned,"talume");
        Check.That(Link(learned,Reach(learned,choice)) == null &&
            Link(learned,Reach(learned,Step(learned,choice,"inspect")))?.Connection is { Relation:"alias" },
            "an unplayed option cannot supply a missing definition");

        var gate = Edition("A scarlet cord hangs here.","The walkway creaks.","Mist covers the estuary.");
        gate.Facts.Add(new(){ Id="permission", Kind="knowledge", Label="A signal was sent.", ReaderVisible=true });
        gate.Scenes[0].Actions.Add(new() { Id="touch",Label="Pull the scarlet cord",Passage="I tug it once.",
            Add=["permission"],Forbids=["permission"] });
        gate.Scenes[0].Actions.Add(new() { Id="hail",Label="Wave the flag",Passage="I wave it once.",
            Add=["permission"],Forbids=["permission"] });
        var landing = gate.Scenes[2];
        landing.Arrivals.Add(new() { Requires=["permission"],Passage=landing.Passage+"\n\n"+Effect });
        var opening = Mark(gate,"scarlet cord");
        var helped = Reach(gate,Step(gate,opening,"touch"));
        var otherMethod = Reach(gate,Step(gate,opening,"hail"));
        Check.That(Link(gate,helped)?.Connection is { Relation:"cause", Quote:Effect } &&
            SceneContinuity.Passage(landing,otherMethod) == SceneContinuity.Passage(landing,helped) &&
            Link(gate,otherMethod) == null && Link(gate,Reach(gate,opening)) == null,
            "only a choice establishing the relevant fact can connect the cue to a later conditional opening");
        Console.WriteLine("Passed offline aliases, competing meanings, withdrawals, alternative histories and enacted consequences.");
    }

    private static StoryAction? Link(BookEdition book,Reading state) =>
        StoryEngine.Available(book,state).SingleOrDefault(a => a.FulfillsIntention != null);

    private static Reading Mark(BookEdition book,string cue)
    {
        var state = StoryEngine.Start(book);
        if (state.SceneId == "prior") state = Step(book,state,"commit");
        return StoryAudit.Check(book,state,ReaderIntentions.Notice(book,state,cue).State);
    }

    private static Reading Step(BookEdition book,Reading before,string action) =>
        StoryAudit.Check(book,before,StoryEngine.Apply(book,before,action));

    private static Reading Reach(BookEdition book,Reading state)
    {
        var arrived = Step(book,Step(book,state,"walk"),"enter");
        return JsonSerializer.Deserialize<Reading>(JsonSerializer.SerializeToUtf8Bytes(arrived))!;
    }

    private static BookEdition Edition(string opening,string middle,string later,bool other=false,string? prelude=null,
        bool alternate=false)
    {
        var scope = alternate ? "changed" : null;
        Scene Site(string id, int chapter, string passage, string? action, string? to, bool outsider = false) => new()
        {
            Id=id, Title="Landing", Location="Port", Chapter=chapter, Passage=passage, Ending=action == null,
            ViewpointId=outsider ? "guest" : "protagonist", ViewpointName=outsider ? "Jo" : "Lio",
            HistoryScope=id == "prior" ? null : scope,
            Actions=action == null ? [] : [new() { Id=action, Label="Follow the path", To=to, Passage="I walk on." }]
        };
        var book = new BookEdition
        {
            Id="estuary", Edition="1.0", FormatVersion=BookEdition.HistoryFormat,
            Title="Two signals", Description="A crossing.", Author="Writer", Cover="cover.png",
            StartScene=prelude == null ? "register" : "prior",
            IncidentalPolicy=new(), NarrativeStyle=new(){ Tense="Present",Perspective="First person",Tone="Quiet" },
            Scenes=[Site("register",1,opening,"walk","bridge"), Site("bridge",2,middle,"enter","dock",other),
                Site("dock",3,later,"finish","home"),Site("home",4,"The tide turns.",null,null)]
        };
        if (prelude != null) book.Scenes.Add(Site("prior",1,prelude,"commit","register"));
        return book;
    }
}
