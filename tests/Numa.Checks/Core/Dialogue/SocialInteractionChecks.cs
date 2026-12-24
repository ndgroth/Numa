using System.Text.Json;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class SocialInteractionChecks
{
    private const string Topic = "the next crossing";
    private const string Cue = "Bo and Kit wait under the clock.";
    private const string Boundary = "Bo has resolved to keep a confidence.";
    private const string Authored = "The last crossing was yesterday.";

    private static BookEdition Edition(bool company = false, bool wall = false, bool boundary = false,
        int caution = 0, bool authored = false, bool shared = true, string? habit = null)
    {
        static ScenePerson Guide(string id,string name) => new()
            { Id=id, Name=name, CanConverse=true, HearsSpeech=true, ObservesActions=true, SubjectName="Ari" };
        var contacts = new List<ScenePerson> { Guide("bo","Bo") };
        if (company) contacts.Add(Guide("kit","Kit"));
        return new()
        {
            Id="clock", Edition="1.0", Title="The quay", Author="Writer", Description="A crossing.",
            FormatVersion=28, StartScene="quay", Cover="cover.png", IncidentalPolicy=new(),
            NarrativeStyle=new() { Tense="Present", Perspective="Third person", Tone="Quiet" },
            Situations=[new("departure","ari",Topic) { InitialValue=1, KnownTo = !shared ? ["ari"] :
                company ? ["ari","bo","kit"] : ["ari","bo"] }],
            Scenes=[
                new()
                {
                    Id="quay", Title="Departure", Location="Wharf", ViewpointId="ari", ViewpointName="Ari",
                    People=contacts, Passage=(company ? Cue : "Bo waits under the clock.") + habit,
                    Actions=[new() { Id="leave", Label="Go home", Passage="Ari leaves.", To="home" }],
                    World=new()
                    {
                        Reality=new()
                        {
                            Reasoning=[new("bo","Bo counts the bells in private.","Short even phrases.") { Caution=caution }],
                            Dispositions=boundary ? [new("vow","bo","boundary","Bo considers a question.",Boundary) { Initial=2 }] : []
                        },
                        Social=wall ? new() { Attention=[new("kit",Cue) { SpeakerId="bo", Barrier="wall" }] } :
                            authored ? new() { Conversations=[new("crossing",Topic,[new("bo","ari","say",Authored)])
                                { WhenAddressed=true }] } : null
                    }
                },
                new() { Id="home", Title="Home", Location="Home", ViewpointId="ari", ViewpointName="Ari",
                    Passage="The door closes.", Ending=true }
            ]
        };
    }

    private static StoryAction Ask(BookEdition book, Reading state) =>
        StoryEngine.Available(book,state).Single(a => a.Interaction?.Target == "bo");

    internal static async Task RunAsync()
    {
        static (string Label,SocialChange Response) Play(BookEdition book, int trust=0)
        {
            var state = StoryEngine.Start(book) with
            {
                SocialHistory=[new(0,"quay","arrival","bo","ari","reaction") { Attitude=new(trust) }]
            };
            var action = Ask(book,state);
            var outcome = StoryEngine.Apply(book,state,action.Id);
            Check.That(SocialDynamics.Attitude(outcome,"bo","ari").Trust == trust &&
                outcome.Facts.SequenceEqual(state.Facts) && outcome.SituationHistory.SequenceEqual(state.SituationHistory) &&
                !outcome.CharacterMemories.Any(m => m.Item.Contains(Boundary)),
                "talk is no substitute for earning trust, changing the situation or learning a private intention");
            return (action.Label,SocialDynamics.Transcript(outcome)!);
        }
        var normal = Play(Edition());
        var guarded = Play(Edition(caution:2));
        var trusted = Play(Edition(caution:2),3);
        var silent = Play(Edition(boundary:true),9);
        Check.That(normal.Label.Contains(Topic) && normal.Label == guarded.Label && guarded.Label == trusted.Label &&
            normal.Label == silent.Label && normal.Response.Response == "Ask" && guarded.Response.Response == "Guarded" &&
            trusted.Response.Response == "Open" && silent.Response is { Response:"silent", Speech:null } &&
            !silent.Response.Detail!.Contains(Boundary), "private caution, trust and a firm limit affect the answer only");
        Check.That(!Play(Edition(shared:false)).Label.Contains(Topic) &&
            Play(Edition(habit:" Bo usually paused before answering.")).Response.Detail != normal.Response.Detail &&
            Play(Edition(habit:" Bo is a guide.")).Response.Detail == normal.Response.Detail,
            "only shared circumstances and witnessed habitual behavior affect local dialogue");
        Check.That(Play(Edition(authored:true)).Response.Detail!.Contains(Authored),
            "an exact authored answer always wins over a general reaction");

        var guests = Edition(company:true);
        var start = StoryEngine.Start(guests);
        var listen = StoryEngine.Suggest(guests,start).Single(a => a.Listening != null);
        var friendly = start with { SocialHistory=[
            new(0,start.SceneId,"prior","kit","bo","reaction") { Attitude=new(2) },
            new(0,start.SceneId,"prior","bo","kit","reaction") { Attitude=new(-1) }] };
        var heard = StoryEngine.Apply(guests,friendly,listen.Id);
        var restored = JsonSerializer.Deserialize<Reading>(JsonSerializer.Serialize(heard))!;
        var transcript = SocialDynamics.Transcript(restored)!;
        Check.That(transcript.Speech is [{ CharacterId:"kit" },{ CharacterId:"bo" }] && transcript.Detail!.Contains(Topic) &&
            restored.CharacterMemories.Count(m => m.CharacterId == "ari" && m.Kind == "overheard-speech") == 2 &&
            !restored.CharacterMemories.Any(m => m.CharacterId == "ari" && m.Kind == "said-to") &&
            StoryEngine.Available(guests,restored).All(a => a.Listening == null),
            "two other people decide who initiates and replies, and the viewpoint remains an observer");
        foreach (var closed in new[] { Edition(company:true,wall:true), Edition(company:true,shared:false) })
            Check.That(StoryEngine.Available(closed,StoryEngine.Start(closed)).All(a => a.Listening == null),
                "a wall or a private situation blocks the group exchange");
        var masked = start with { ExperienceHistory=[new(0,0,"quay","ari","veil","identity","masked","a stranger")
            { SubjectId="bo" }] };
        Check.That(StoryEngine.Available(guests,masked).All(a => a.Interaction?.Target != "bo" && a.Listening == null) &&
            StoryEngine.Available(guests,start with { Directives=[new(0,"ari","freedom","faithful")] })
                .All(a => !a.IsConversation), "a disguise or a faithful reading cannot expose the suggested interaction");

        var dock = CommunicationChecks.Book();
        var ari = StoryEngine.Start(dock);
        var options = StoryEngine.Available(dock,ari);
        var dog = options.Single(a => a.Interaction?.Target == "spark");
        var signalled = StoryEngine.Apply(dock,ari,dog.Id);
        Check.That(options.All(a => a.Interaction?.Target is not ("cadet" or "visitor")) &&
            SocialDynamics.Transcript(signalled) is { Speech:null, Response:"signal" } &&
            signalled.CharacterMemories.Any(m => m.CharacterId == "protagonist" && m.SubjectId == "spark" &&
                m.Kind == "observed-signal" && m.Item == "tilts an ear.") &&
            signalled.CharacterMemories.Any(m => m.CharacterId == "watch" && m.Kind == "unfamiliar-speech" && m.Item == ""),
            "a known nonvocal answer never acquires spoken words or a translation");
        var spark = StoryEngine.Apply(dock,ari,"follow");
        var gesture = StoryEngine.Available(dock,spark).Single(a => a.Interaction != null);
        var outcome = StoryEngine.Apply(dock,spark,gesture.Id);
        Check.That(gesture.Speech.Count == 0 && outcome.CharacterMemories.Any(m => m.CharacterId == "protagonist" &&
            m.SubjectId == "spark" && m.Kind == "observed-signal") && !outcome.CharacterMemories.Any(m => m.Kind == "said-to"),
            "a signal-only viewpoint can initiate using its own demonstrated signal");

        var reserved = Edition(boundary:true);
        var initial = StoryEngine.Start(reserved);
        var published = new PublishedBook(reserved,new(),"crossing",new Dictionary<string,string>());
        var save = ReaderTurn.Open(published,initial,MenuComposer.Local(published,initial));
        var direct = await ReaderActions.SpeakAsync(published,save,"bo","Is there time?",() =>
            throw new InvalidOperationException("A private limit must not be sent for live override."));
        Check.That(SocialDynamics.Transcript(direct.State)?.Response == "silent" &&
            direct.State.CharacterMemories.All(m => m.CharacterId != "bo" || m.Kind != "said-to"),
            "a reader's own words respect the same boundary without inventing speech");
        var plain = Edition();
        var opening = StoryEngine.Start(plain);
        var option = Ask(plain,opening);
        var windowed = new PublishedBook(plain,new(),"clock",new Dictionary<string,string>()) { Metadata = new()
        {
            ChoiceWindows = new Dictionary<string, IReadOnlyDictionary<string,ChoiceWindow>>
            {
                ["quay"] = new Dictionary<string,ChoiceWindow> { ["leave"] = new(1) }
            }
        } };
        var entry = ReaderTurn.Open(windowed,opening,MenuComposer.Local(windowed,opening));
        var reader = new ReaderTurn(() => null,(book,state,_) => Task.FromResult(MenuComposer.Local(book,state)),(_,_,_) => null);
        var submission = new TurnSubmission(Guid.NewGuid(),0,option.Id,false,null,null);
        await Check.ThrowsAsync<InvalidOperationException>(() =>
            reader.AdvanceAsync(windowed,entry,submission,null,page:new(0,1)), "premature social choice");
        await Check.ThrowsAsync<InvalidOperationException>(() =>
            reader.AdvanceAsync(windowed,entry,submission with { ActionId=null },option.Label,page:new(0,1)),
            "typed choices observe the same page boundary");
        var typed = await ReaderActions.SpeakAsync(windowed,entry,"bo",option.Interaction!.Words,() => null);
        Check.That(SocialDynamics.Transcript(typed.State)?.Detail == normal.Response.Detail,
            "speaking the same question through the ordinary dialogue channel gets the same local reaction");
        Console.WriteLine("Passed independent voices, witnessed gestures, boundaries, shared topics, authorship and group initiative.");
    }
}
