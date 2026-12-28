using Numa.Core;
using Numa.BookStudio;
using Numa.Web.Services;
using System.Text.Json;

namespace Numa.Checks;

internal static class SocialAwarenessChecks
{
    private const string Topic = "kelpie berth";
    private const string Cover = "The kelpie berth is seven.";
    private const string Other = "The kelpie berth is four.";
    private const string Question = "What can you tell me about the kelpie berth?";
    private const string Private = "PRIVATE inference about the ledger.";
    private const string Scripted = "The tide has turned.";

    private static BookEdition Edition(bool hidden = false,bool scripted = false,string? aim = null,
        int version = BookEdition.InfluenceFormat)
    {
        static ScenePerson Person(string id,string name) => new()
        {
            Id=id, Name=name, CanConverse=true, HearsSpeech=true, ObservesActions=true
        };
        static StoryAction Go(string id,string label,string? to=null) => new()
        {
            Id=id, Label=label, To=to, Passage="The gulls circle."
        };
        const string omitted = "Siv keeps the kelpie berth from Tane.";
        static ConversationRule Inform(string key,string claim,string intent) =>
            new(key,Topic,[new("siv","tane","say",claim) { Intent=intent }]) { ActionId=key,Repeat=intent=="deceive" };
        static ConversationRule Reply(string key,string aspect,string text=Private,string topic=Topic) =>
            new(key,topic,[new("tane","siv","say","I read the notice.")
                { Inference=new("tane",topic,text) { Aspect=aspect } }]) { ActionId=key };

        var book = new BookEdition
        {
            FormatVersion=version, Id="anchorage", Edition="1.0", Title="Anchorage", Author="Writer",
            Cover="cover.jpg", Description="A crossing.", StartScene=hidden ? "path" : "wharf",
            NarrativeStyle=new() { Tense="Present", Perspective="Third", Tone="Direct" }, IncidentalPolicy=new(),
            Characters=[new() { Id="uma",Name="Uma" }, new() { Id="tane",Name="Tane" }, new() { Id="siv",Name="Siv" }],
            Scenes=[
                new()
                {
                    Id="wharf", Chapter=2, Location="Wharf", Title="Ashore", ViewpointId="uma", ViewpointName="Uma",
                    Passage="Uma stands beside Siv and Tane.", People=[Person("siv","Siv"),Person("tane","Tane")],
                    Actions=[Go("mislead","Watch the clerk"),Go("agree","Raise the lamp"),
                        Go("doubt","Read the notice"),Go("learn","Open the book"),Go("elsewhere","Watch the boats"),
                        Go("challenge","Count the boats"),Go("correct","Speak again"),Go("follow","Follow Tane","hold")],
                    World=new() { Social=new() { Conversations=[
                        Inform("mislead",Cover,"deceive"),Reply("agree","belief","The kelpie berth is 7."),Reply("doubt","suspicion"),
                        Reply("learn","knowledge"),Reply("elsewhere","suspicion",topic:"opposite pier"),
                        new("challenge",Topic,[new("tane","siv","say",Other) { Intent="inform" }]) { ActionId="challenge" },
                        Inform("correct",Other,"correct")
                    ] } }
                },
                new()
                {
                    Id="hold", Chapter=3, Location="Boat", Title="On board", ViewpointId="tane", ViewpointName="Tane",
                    Passage="Tane stands beside Siv.", People=[Person("siv","Siv")],
                    ResponsePolicies=aim == null ? null : [new("siv","tane",aim)],
                    World=scripted ? new() { Social=new() { Conversations=[
                        new("reply",Topic,[new("siv","tane","say",Scripted)]) { WhenAddressed=true }
                    ] } } : null,
                    Actions=[Go("leave","Disembark","land")]
                },
                new() { Id="land",Chapter=4,Title="Land",Location="Landing",Passage="Tane steps ashore.",
                    ViewpointId="tane",ViewpointName="Tane",Ending=true }
            ]
        };
        if (hidden) book.Scenes.Insert(0,new Scene
        {
            Id="path", Chapter=1, Location="Hill", Title="Overlook", ViewpointId="siv", ViewpointName="Siv",
            Passage=omitted,People=[Person("tane","Tane")],
            Perspectives=[new(Topic,"withholds",omitted,"tane")], Actions=[Go("down","Descend","wharf")]
        });
        return book;
    }

    private static Reading Reach(BookEdition book,params string[] steps)
    {
        var state=StoryEngine.Start(book);
        foreach (var step in steps) state=StoryEngine.Apply(book,state,step);
        return StoryEngine.Apply(book,state,"follow");
    }

    private static Reading Ask(BookEdition book,Reading state,string words=Question) =>
        CharacterDialogue.Speak(book,state,"siv",words,null).State;
    private static SocialChange? Last(Reading state) => SocialDynamics.Transcript(state);
    private static Reading Reload(Reading state) => JsonSerializer.Deserialize<Reading>(JsonSerializer.SerializeToUtf8Bytes(state))!;

    internal static async Task RunAsync()
    {
        var book=Edition();
        var delivered=Reach(book,"mislead");
        var privateReaction=delivered.SocialHistory.Single(c=>c.Kind=="reaction" && c.ActorId=="tane");
        var checkedPrivately=delivered with
        {
            CharacterMemories=[..delivered.CharacterMemories,new("tane","tane","account-observed",Other,"hold",delivered.Revision)
                { Topic=Topic }],
            SocialHistory=[..delivered.SocialHistory,new(delivered.Revision,"hold",Topic,"tane","siv","disputed")
                { Claim=new(Cover),Attitude=new(-1,1) }]
        };
        var first=Last(Ask(book,delivered)) ?? throw new InvalidOperationException("The listener can ask for the original report.");
        var stillPrivate=Last(Ask(book,checkedPrivately));
        Check.That(privateReaction.Response=="accepted" && first is { DeliberateReply:false } &&
            first.Detail!.Contains(Cover) && stillPrivate?.Detail==first.Detail,
            "delivery, a listener's unspoken acceptance and a private conflicting check look the same to the speaker");

        var agreed=Reach(book,"mislead","agree");
        var doubtful=Reach(book,"mislead","doubt");
        var exposed=Reach(book,"mislead","learn");
        var accepted=Last(Ask(book,Reload(agreed)));
        var doubt=Ask(book,Reload(doubtful));
        var discovery=Last(Ask(book,Reload(exposed)));
        Check.That(accepted?.Detail?.Contains("remember from our conversation")==true &&
            Last(doubt)?.Detail?.Contains("basing")==true && discovery?.Detail?.Contains("found out")==true &&
            new[]{accepted,Last(doubt),discovery}.All(t=>t is { DeliberateReply:true,Response:"clarifying" } &&
                !t.Detail!.Contains(Private) && !t.Detail.Contains(Other) && !t.Detail.Contains(Cover)) &&
            !doubt.CharacterMemories.Any(m=>m.Item==Private) && doubt.Facts.SequenceEqual(doubtful.Facts),
            "only feedback received by Siv can distinguish acceptance, a challenge and possible discovery");
        var objected=Last(Ask(book,Reach(book,"mislead","challenge")));
        var unrelated=Last(Ask(book,Reach(book,"mislead","elsewhere")));
        Check.That(objected?.Detail==Last(doubt)?.Detail && unrelated?.Detail==first.Detail,
            "a contradiction spoken back matters only for the subject discussed");
        var correction=Reach(book,"mislead","doubt","correct");
        var corrected=Last(Ask(book,correction));
        Check.That(correction.SocialHistory.Last(c=>c.Kind=="asserted" && c.ActorId=="siv").Claim is
            { Cover:false, Text:Other } && corrected is { DeliberateReply:false } && !corrected.Detail!.Contains(Cover),
            "a correction ends the old cover and its defensive response without inventing personal knowledge");
        var renewal=Reach(book,"mislead","learn","mislead");
        Check.That(renewal.SocialHistory.Count(c=>c.Kind=="asserted" && c.ActorId=="siv")==2 &&
            Last(Ask(book,renewal))?.Detail==first.Detail,"renewed presentation starts with fresh evidence");
        var estimate=exposed.SocialHistory.Single(c=>c.Estimate?.Aspect=="knowledge");
        foreach (var unavailable in new[] { estimate with { ActorId="uma" },estimate with { SubjectId="uma" },
            estimate with { Minute=int.MaxValue }, estimate with { Revision=int.MaxValue } })
        {
            var changed=exposed with
            {
                SocialHistory=exposed.SocialHistory.Select(c => c == estimate ? unavailable : c).ToList()
            };
            Check.That(Last(Ask(book,changed))?.Detail==first.Detail,
                "another person's private estimate or a future receipt cannot expose this cover");
        }
        var disguised=exposed with { ExperienceHistory=[new(exposed.Revision,exposed.Minute,"hold","siv",
            "identity-change","identity","uncertain","a visitor") { SubjectId="tane" }] };
        Check.That(Last(Ask(book,disguised))?.DeliberateReply!=true,
            "an unknown visitor cannot trigger recognition of a named listener");
        Check.That(StoryEngine.Available(book,agreed).Select(a=>a.Label)
            .SequenceEqual(StoryEngine.Available(book,doubtful).Select(a=>a.Label)) &&
            Last(Ask(book,doubtful,"What is the view like?"))==null &&
            Last(Ask(book,doubtful with { Directives=[new(0,"tane","freedom","faithful")] }))?.DeliberateReply!=true,
            "private estimates never choose the initiating menu, a different subject or a faithful response");
        var suggestion=StoryEngine.Available(book,doubtful).Single(a=>a.Account?.QuestionForm!=null);
        Check.That(Last(StoryEngine.Apply(book,doubtful,suggestion.Id))?.Detail==Last(doubt)?.Detail,
            "a suggested question and the typed line use the same speaker evidence");
        var repeated=Ask(book,doubt);
        var refused=Ask(book,repeated);
        Check.That(Last(refused)?.Response=="refused" && Last(Ask(book,refused))?.Response=="silent",
            "escalating pressure can still end a conversation");
        var scripted=Edition(scripted:true);
        var protectedRole=Edition(aim:"protect");
        Check.That(Last(Ask(scripted,Reach(scripted,"mislead","doubt")))?.Detail?.Contains(Scripted)==true &&
            Last(Ask(protectedRole,Reach(protectedRole,"mislead","learn")))?.Response=="deferred",
            "authored answers and explicit boundaries retain priority");
        var legacy=Edition(version:BookEdition.PerspectiveFormat);
        Check.That(Last(Ask(legacy,Reach(legacy,"mislead","learn")))?.Detail==first.Detail,
            "older books keep their ordinary reply");

        var omission=Edition(hidden:true);
        var published=new PublishedBook(omission,new(),"anchorage",new Dictionary<string,string>());
        async Task<SavedRun> Seen(params string[] actions)
        {
            var run=PreviewNavigation.Open(published,StoryEngine.Start(omission));
            foreach (var action in actions)
                run=await PreviewNavigation.AdvanceAsync(published,run,action,null,() => null);
            return run;
        }
        var hidden=await Seen("down","follow");
        var challenged=await Seen("down","doubt","follow");
        var reply=await ReaderActions.SpeakAsync(published,challenged,"siv",Question,
            () => throw new InvalidOperationException("The private interpretation must not be sent to a provider."));
        Check.That(Last(Ask(omission,hidden.State))?.Response=="deferred" &&
            Last(reply.State)?.Detail==Last(doubt)?.Detail && !reply.Action.Passage.Contains(Private) &&
            !reply.State.SocialHistory.Any(c=>c.Kind=="asserted"),
            "a witnessed omission can meet later, directly received doubt even without an assertion");
        await AuthoredAwarenessAsync();
        Console.WriteLine("Passed observer-specific cover stories, witnessed doubt, acceptance, renewed concealment and pressure.");
    }

    private static async Task AuthoredAwarenessAsync()
    {
        static StoryAction Go(string id,string label,string to) =>
            new() { Id=id,Label=label,To=to,Passage="The breeze shifts." };
        static Scene Visit(int chapter,string id,string text,string? kind,params StoryAction[] actions)
        {
            bool linked = kind != null && PerspectiveEvidence.Exposure(kind);
            return new()
            {
                Id=id,Chapter=chapter,Title="Departure",Location="The dock",ViewpointId="siv",ViewpointName="Siv",
                Passage=text,People=[new() { Id="tane",Name="Tane",CanConverse=true }],
                Perspectives=kind == null ? [] : [new(Topic,kind,text,"tane")
                    { EarlierSceneId=linked ? "arch" : null,EarlierIndex=linked ? 0 : null }],
                Actions=[..actions]
            };
        }
        var book=new BookEdition
        {
            FormatVersion=BookEdition.InfluenceFormat,Id="crossing",Edition="1.0",Title="The crossing",Author="Writer",
            Description="An exchange on the pier.",StartScene="steps",Cover="cover.jpg",
            NarrativeStyle=new() { Tense="Present",Perspective="Third",Tone="Quiet" },IncidentalPolicy=new(),
            Characters=[new() { Id="siv",Name="Siv" },new() { Id="tane",Name="Tane" }],
            Scenes=[
                Visit(1,"steps","Siv stands beside Tane.",null,
                    Go("enter","Walk through the arch","arch"),Go("skip","Take the shortcut","watch"),
                    Go("trust","Visit the office","office")),
                Visit(2,"arch","Siv pretends to Tane that the kelpie berth is empty.","pretends",
                    Go("wait","Watch Tane","watch"),Go("ask","Go aboard","deck")),
                Visit(3,"watch","Siv suspects that Tane sees through the story about the kelpie berth.","suspects-exposure",
                    Go("check","Read the note","note"),Go("ask","Go aboard","deck")),
                Visit(4,"note","Siv knows Tane has discovered the truth about the kelpie berth.","knows-exposure",
                    Go("correct","Correct the story","correction"),Go("ask","Go aboard","deck")),
                Visit(5,"correction","Siv tells Tane the truth about the kelpie berth.","tells",
                    Go("ask","Go aboard","deck")),
                Visit(6,"office","Siv trusts Tane less about the kelpie berth.","trust-falls",
                    Go("repair","Check the ledger","ledger"),Go("ask","Go aboard","deck")),
                Visit(7,"ledger","Siv trusts Tane more about the kelpie berth.","trust-rises",
                    Go("ask","Go aboard","deck")),
                new() { Id="deck",Chapter=8,Location="Deck",Title="At sea",Passage="Tane stands beside Siv.",
                    ViewpointId="tane",ViewpointName="Tane",
                    People=[new() { Id="siv",Name="Siv",CanConverse=true,HearsSpeech=true }],
                    Actions=[Go("land","Go ashore","island")] },
                new() { Id="island",Chapter=9,Location="Beach",Title="Landing",Passage="Tane lands.",
                    ViewpointId="tane",ViewpointName="Tane",Ending=true }
            ]
        };
        var published=new PublishedBook(book,new(),"crossing",new Dictionary<string,string>());
        async Task<Reading> OnDeck(params string[] actions)
        {
            var run=PreviewNavigation.Open(published,StoryEngine.Start(book));
            foreach (var action in actions.Append("ask"))
                run=await PreviewNavigation.AdvanceAsync(published,run,action,null,() => null);
            Check.That(run.State.SceneId=="deck" && PerspectiveTimeline.For(published,run).Count==0,
                "switching to Tane never publishes Siv's private interpretation");
            return Reload(run.State);
        }

        var pretended=await OnDeck("enter");
        var suspected=await OnDeck("enter","wait");
        var discovered=await OnDeck("enter","wait","check");
        Check.That(Last(Ask(book,pretended))?.Response=="deferred" &&
            Last(Ask(book,suspected))?.Detail?.Contains("basing")==true &&
            Last(Ask(book,discovered))?.Detail?.Contains("found out")==true &&
            Last(Ask(book,discovered,"What do you call this island?"))==null,
            "a concealed topic moves from deferral to probing and recognition only with each observed passage");
        var skipped=await OnDeck("skip","check");
        var corrected=await OnDeck("enter","wait","check","correct");
        var unconfirmed=discovered with { Turns=discovered.Turns.Select(t =>
            t.FromSceneId=="arch" ? t with { ObservedPerspectives=0 } : t).ToList() };
        Check.That(Last(Ask(book,skipped))==null && Last(Ask(book,unconfirmed))==null &&
            Last(Ask(book,corrected))==null && Last(Ask(book,discovered))?.Detail?.Contains("found out")==true,
            "skipping the pretense, losing its receipt or later correcting it leaves no active exposure on that route");
        var wary=await OnDeck("trust");
        var restored=await OnDeck("trust","repair");
        Check.That(Last(Ask(book,wary))?.Detail?.Contains("basing")==true &&
            Last(Ask(book,restored))?.Response=="inviting" &&
            Last(Ask(book,wary,"What about the lantern?"))==null &&
            SocialDynamics.Attitude(wary,"siv","tane")==SocialDynamics.Attitude(restored,"siv","tane"),
            "the latest observed change in trust affects this question without rewriting the global relationship");
    }
}
