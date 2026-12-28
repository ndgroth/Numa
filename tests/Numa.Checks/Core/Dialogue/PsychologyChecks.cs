using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class PsychologyChecks
{
    private const string Private = "The folded corner reminds me of my missing brother.";
    private const string Question = "What about the cobalt parcel?";

    internal static async Task RunAsync()
    {
        var book = Room();
        var opening = StoryEngine.Start(book);
        var moved = StoryEngine.Apply(book,opening,"w2");
        var passed = StoryEngine.Apply(book,opening,"x7");
        var scene = book.FindScene("l8")!;
        Reading Reload(Reading current) => JsonSerializer.Deserialize<Reading>(
            JsonSerializer.SerializeToUtf8Bytes(current,JsonSerializerOptions.Web),JsonSerializerOptions.Web)!;
        Reading Ask(Reading current,string words=Question) =>
            CharacterDialogue.Speak(book,current,"sue",words,null).State;
        SocialChange? Last(Reading current) => SocialDynamics.Transcript(current);
        CharacterPsychology? Profile(Reading current) =>
            CharacterDeliberation.Profile(book,scene,current,"sue","jo","cobalt parcel");

        var first = Ask(Reload(moved));
        var answer = Last(first) ?? throw new InvalidOperationException("The listener did not reply.");
        Check.That(Profile(moved) is { EmotionallySignificant:true,Aim:"support" } &&
            Profile(passed) is { EmotionallySignificant:false } &&
            answer is { DeliberateReply:true,Response:"clarifying" } && answer.Detail!.Contains("options") &&
            !answer.Detail.Contains(Private) && Last(Ask(passed)) is { Response:"inviting" } &&
            first.Facts.SequenceEqual(passed.Facts) && first.CharacterBeliefs.SequenceEqual(moved.CharacterBeliefs),
            "An actually felt encounter affects voluntary conversation without transferring the private memory.");
        var selected = StoryEngine.Available(book,moved).Single(a => a.Interaction?.Target == "sue");
        var chosen = StoryEngine.Apply(book,moved,selected.Id);
        Check.That(Last(chosen)?.Detail == Last(Ask(moved,selected.Interaction!.Words))?.Detail &&
            Last(chosen)?.Detail == answer.Detail,
            "The same delivered question invokes the same response from a menu or typed speech.");
        var published = new PublishedBook(book,new(),"parcel",new Dictionary<string,string>());
        var opened = ReaderTurn.Open(published,moved,MenuComposer.Local(published,moved));
        var direct = await ReaderActions.SpeakAsync(published,opened,"sue",Question,() =>
            throw new InvalidOperationException("The private profile may not be sent to a provider."));
        Check.That(Last(direct.State)?.Detail == answer.Detail && !direct.State.Turns[^1].Passage.Contains(Private),
            "The reader records only the volunteered line.");

        var settled = moved with { CharacterMemories=moved.CharacterMemories.Select(m =>
            m.Kind == "emotional-encounter" ? m with { FollowedUp=true } : m).ToList() };
        var misattributed = moved with { CharacterMemories=moved.CharacterMemories.Select(m =>
            m.Kind == "emotional-encounter" ? m with { TriggerActionId="x7" } : m).ToList() };
        var unseen = moved with { CharacterMemories=moved.CharacterMemories.Select(m =>
            m.Kind == "emotional-encounter" ? m with { ReceivedAt=moved.Minute+100 } : m).ToList() };
        var disguised = moved with { ExperienceHistory=[new(1,moved.Minute,"l8","sue","name","identity","alias","A stranger")
            { SubjectId="jo" }] };
        Check.That(new[] { settled,misattributed,unseen }.All(state =>
            Profile(state)?.EmotionallySignificant == false && Last(Ask(state))?.Response=="inviting") &&
            Profile(disguised) == null && Last(Ask(disguised))?.DeliberateReply != true &&
            Last(Ask(moved with { Directives=[new(0,"jo","freedom","faithful")] }))?.DeliberateReply != true,
            "Unreceived memories, settlement, bad evidence, disguises and faithful reading cannot confer the reaction.");

        Reading Change(SocialChange entry) => passed with { SocialHistory=[..passed.SocialHistory,entry] };
        var tension = new SocialChange(1,"p4","attitude","sue","jo","reaction")
            { Minute=passed.Minute,Attitude=new(Trust:2,Suspicion:1,Loyalty:1) {Resentment=1} };
        Check.That(Last(Ask(Change(tension)))?.Detail?.Contains("wrong") == true &&
            Last(Ask(Change(tension with { ActorId="jo",SubjectId="sue" })))?.Response == "inviting" &&
            Last(Ask(Change(tension with { Minute=passed.Minute+100 })))?.Response == "inviting",
            "A supportive listener can weigh risk even at positive net trust. The opposite direction is independent.");

        var duty = new Agreement(1,"sue","jo","Bring the package",passed.Minute+10,"accepted")
            { Created=1,Audience=["sue","jo"] };
        var receipt = tension with { Kind="agreement",Promise=duty,Attitude=null };
        var obliged = Change(receipt);
        var busy = moved with
        {
            SocialHistory=[tension,receipt,..Enumerable.Repeat(tension with { ActorId="jo",SubjectId="sue" },220)],
            CharacterMemories=[..moved.CharacterMemories,..Enumerable.Repeat(new CharacterMemory("jo","sue",
                "observed-detail","The bell rings.","p4",1),220)]
        };
        Check.That(Profile(Reload(busy)) is { EmotionallySignificant:true,OwesDuty:true,Attitude.Trust:2,Attitude.Suspicion:1 },
            "Unrelated conversations and observations do not erase a standing obligation or a mixed relationship.");
        Check.That(Profile(obliged) is { OwesDuty:true,OwedDuty:false } &&
            Last(Ask(obliged))?.Detail == answer.Detail &&
            Profile(Change(receipt with { Promise=duty with { Audience=["jo"] } }))?.OwesDuty == false &&
            Profile(Change(receipt with { Promise=duty with { Status="offered" } }))?.OwesDuty == false &&
            Profile(obliged with { Minute=passed.Minute+11 })?.OwesDuty == false,
            "Only a known, current commitment matters, without treating an offer as accepted.");

        var questioned = StoryEngine.Apply(book,opening,"r9");
        Check.That(Profile(questioned)?.ConflictingMotives == true &&
            Last(Ask(questioned))?.Detail?.Contains("basing") == true &&
            Last(Ask(questioned,"What about the lamp?"))?.Response == "inviting",
            "Competing witnessed explanations lead to a request for evidence only on their own subject.");
        var persistent = first;
        for (int i=0;i<4;i++) persistent=Ask(Reload(persistent));
        Check.That(Last(persistent) is { Response:"silent" },
            "An unresolved emotional memory and a supportive aim cannot overrule withdrawal.");
        var path = PreviewNavigation.Open(published,opening);
        foreach (var id in new[] { "t5","c8","f6" })
            path = await PreviewNavigation.AdvanceAsync(published,path,id,null,() => null);
        var worried = Reload(path.State);
        Check.That(Profile(worried) is { Aim:"support",Outlook:SocialDecision.Defer } &&
            Last(Ask(worried)) is { Response:"deferred" } guarded &&
            !guarded.Detail!.Contains("dread") && Last(Ask(worried,"What about the lamp?"))?.Response=="inviting",
            "Sustained topic-specific fear can outweigh support without revealing a private perspective.");
        var legacy = Room(BookEdition.SocietyFormat);
        var old = StoryEngine.Apply(legacy,StoryEngine.Start(legacy),"w2");
        Check.That(Last(CharacterDialogue.Speak(legacy,old,"sue",Question,null).State)?.Response == "inviting",
            "Earlier editions retain their prior decision policy.");
        Console.WriteLine("Passed evolving speaker psychology, directed tensions, witnessed motives, commitments, pressure and privacy.");
    }

    private static BookEdition Room(int format=BookEdition.PsychologyFormat)
    {
        static ScenePerson Clerk() => new()
        {
            Id="sue",Name="Sue",CanConverse=true,HearsSpeech=true,ObservesActions=true,SubjectName="Jo"
        };
        static Scene Visit(string id,int chapter,string text,string action,string to) => new()
        {
            Id=id,Chapter=chapter,Title="Collection",Location="The depot",ViewpointId="sue",ViewpointName="Sue",
            Passage=text,Perspectives=[new("cobalt parcel","fear-rises",text)],
            Actions=[new() { Id=action,Label="Leave the depot",Passage="Sue took the path.",To=to }]
        };
        return new()
        {
            FormatVersion=format, Id="postroom",Title="Late delivery",Author="Writer",Edition="1.0",Cover="cover.jpg",
            Description="A late parcel.",StartScene="p4",IncidentalPolicy=new(),
            NarrativeStyle=new() { Tense="Present",Perspective="Third",Tone="Quiet" },
            Characters=[new() { Id="jo",Name="Jo" },new() { Id="sue",Name="Sue" }],
            Scenes=[
                new() { Id="p4",Chapter=1,Title="Counter",Location="The post office",ViewpointId="jo",ViewpointName="Jo",
                    People=[Clerk()],Passage="Sue stood beside a cobalt parcel.",Actions=[
                        new() { Id="w2",Label="Fold the paper",Passage="Jo folded the corner.",To="l8",
                            EmotionalEffect=new("sue","Uneasy",Private,"Sue touched the corner.") },
                        new() { Id="x7",Label="Put down the paper",Passage="Jo set the paper down.",To="l8" },
                        new() { Id="t5",Label="Follow Sue",Passage="Sue opened the door.",To="u1" },
                        new() { Id="r9",Label="Point to the ticket",Passage="Jo pointed to the ticket.",To="l8",
                            WitnessSummary="Jo pointed to the ticket.",Motives=[new("sue","cobalt parcel","pointed to the ticket",
                                [new("Seeking a receipt",1),new("Signalling a delay",1)])] }
                    ] },
                Visit("u1",2,"Sue felt a growing dread of the cobalt parcel.","c8","h2"),
                Visit("h2",5,"Sue feared the cobalt parcel more than ever.","f6","l8"),
                new() { Id="l8",Chapter=8,Title="Meeting",Location="The library",ViewpointId="jo",ViewpointName="Jo",
                    People=[Clerk()],Passage="Jo stood beside Sue.",ResponsePolicies=[new("sue","jo","support")],
                    Actions=[new() { Id="n9",Label="Close the book",Passage="Jo closed the book.",To="y4" }] },
                new() { Id="y4",Chapter=9,Title="The end",Location="The street",ViewpointId="jo",ViewpointName="Jo",
                    Ending=true,Passage="The street was empty." }
            ]
        };
    }
}
