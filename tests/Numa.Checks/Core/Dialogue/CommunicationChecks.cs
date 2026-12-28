using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class CommunicationChecks
{
    private const string Secret = "The berth number is seventeen.";
    private const string Question = "Can you hear the bell?";
    private const string Answer = "I can hear it.";
    private const string Signal = "tilts an ear.";

    internal static BookEdition Book() => new()
    {
        Id="landing", Edition="1.0", Title="The landing", Description="A crossing", Author="Writer",
        StartScene="dock", Cover="cover.png", FormatVersion=6,
        NarrativeStyle=new() { Perspective="Third person", Tense="Past", Tone="Quiet" }, IncidentalPolicy=new(),
        Characters=[
            new() { Id="protagonist", Name="Ari", Communication=new() { Speaks=["Tun","Lume"] } },
            new() { Id="echo", Name="Echo", Communication=new() { Speaks=["Lume"] } },
            new() { Id="spark", Name="Spark", PublicDescription="A small dog.", Communication=new()
                { Speaks=[], Understands=["Lume"], Signal=Signal } },
            new() { Id="cadet", Name="Cai", Communication=new() { Speaks=["Vey"], Understands=["Lume"] } },
            new() { Id="watch", Name="Kit", Communication=new() { Speaks=["Tun"] } },
            new() { Id="visitor", Name="Rei", Aliases=["the traveller"], Communication=new() { Speaks=[], Understands=[] } }
        ],
        Scenes=[
            new() { Id="dock", Title="The dock", Location="Wharf", ViewpointName="Ari", Passage="Ari waited by the water.",
                People=[
                    new() { Id="echo", CanConverse=true, SubjectName="Ari", HearsSpeech=true },
                    new() { Id="spark", CanConverse=true, SubjectName="Ari", HearsSpeech=true },
                    new() { Id="cadet", CanConverse=true, SubjectName="Ari" },
                    new() { Id="watch", HearsSpeech=true, CanConverse=true, SubjectName="Ari" },
                    new() { Id="visitor", CanConverse=true, HearsSpeech=true, ObservesActions=true, SubjectName="Ari" }
                ],
                Actions=[
                    new() { Id="follow", Label="Follow Spark", Passage="Ari stepped back.", To="steps" },
                    new() { Id="later", Label="Meet again", Passage="Ari waited.", To="crossing" }
                ] },
            new() { Id="steps", Title="At the steps", Location="Wharf", ViewpointId="spark", ViewpointName="Spark",
                Passage="A gull circled overhead.", People=[new() { Id="protagonist", CanConverse=true, SubjectName="Spark" }],
                Actions=[new() { Id="return", Label="Follow Ari", Passage="The gull flew away.", To="dock" }] },
            new() { Id="crossing", Title="The crossing", Location="Ferry", ViewpointName="Ari", Passage="The ferry drew away.",
                People=[new() { Id="echo", CanConverse=true, SubjectName="Ari" }],
                Communication=new() { ["echo"]=new() { Speaks=["Lume"], Understands=["Tun","Lume"] } },
                Actions=[new() { Id="land", Label="Go ashore", Passage="Ari went ashore.", To="dock" }] }
        ]
    };

    internal static async Task RunAsync()
    {
        var book = Book();
        var initial = StoryEngine.Start(book);
        var dock = book.Scenes.Single(s => s.Id == initial.SceneId);
        Check.That(CharacterDialogue.Partners(dock).Any(p => p.Id == "echo") &&
            CharacterDialogue.Modes(dock,"echo").Select(m => m.Id).SequenceEqual(["speech:Lume","signal"]) &&
            CharacterDialogue.Modes(dock,"watch").Select(m => m.Id).SequenceEqual(["speech:Tun","signal"]) &&
            CharacterDialogue.Contacts(dock).Any(p => p.Id == "visitor") &&
            CharacterDialogue.Partners(dock).All(p => p.Id != "visitor") &&
            CharacterDialogue.Modes(dock,"visitor") is [{ Signal:true }],
            "each contact offers only intelligible speech, with signals available separately");
        Check.Throws<InvalidOperationException>(() => CharacterDialogue.Speak(book,initial,"echo",Secret,Answer,"speech:Tun"),
            "supplying a reply cannot authorize speech in a language the recipient does not understand");
        var old = initial with { CharacterMemories=[new(dock.ViewpointId,"echo","said-to",Secret,dock.Id,initial.Revision)
            { Language="Tun" }] };
        Check.That(!CharacterDialogue.CanReply(dock,old,"echo",out _),
            "an older receipt cannot authorize a reply in a language the recipient did not understand");
        Check.Throws<InvalidOperationException>(() => CharacterDialogue.Speak(book,initial,"visitor",Secret,null),
            "a spoken request without a common language cannot silently become a gesture");
        Check.That(initial.Revision == 0 && initial.Turns.Count == 0 && initial.CharacterMemories.Count == 0,
            "blocked speech cannot create turns, reactions or memories for either participant or a witness");
        var gesture = CharacterDialogue.Speak(book,initial,"visitor","points to the pier.",null,"signal");
        Check.That(gesture.Action.Speech.Count == 0 && Remembers(gesture.State,"visitor","points to the pier."),
            "an explicit signal remains available when the recipient understands no spoken language");
        Check.Throws<InvalidOperationException>(() => CharacterDialogue.WithReply(book,gesture,"visitor",Answer),
            "a nonverbal contact cannot gain a spoken reply after resolution");
        var state = CharacterDialogue.Speak(book,initial,"watch",Secret,null,"speech:Tun").State;
        Check.That(state.Revision == 1 && state.Turns.Single().Speech is { Count:1 } &&
            state.CharacterMemories.Any(m => m.CharacterId == "echo" && m.Kind == "unfamiliar-speech" &&
                m.SubjectId == dock.ViewpointId && m.Language is null && m.Item.Length == 0) &&
            Remembers(state,"protagonist",Secret) && Remembers(state,"watch",Secret) &&
            !Remembers(state,"echo",Secret) && !Remembers(state,"visitor",Secret) && !Remembers(state,"spark",Secret),
            "an uninvolved witness may hear speech without learning the words");
        Check.That(CharacterRecall.For(dock,state,Secret,"echo").All(m => !m.Contains(Secret)),
            "the speaker's own line cannot become shared memory through recall ranking");
        Check.Throws<InvalidOperationException>(() => CharacterDialogue.Speak(book,initial,"echo",Secret,null,"speech:Vey"),
            "a dialogue participant cannot borrow another role's speech mode");
        Check.Throws<InvalidOperationException>(() => CharacterDialogue.Speak(book,initial,"echo",$"“{Secret}”",null,"signal"),
            "a gesture cannot smuggle an utterance into visible memories");
        Check.That(new CommunicationProfile { Speaks=[], Understands=[] }.IsValid &&
            !new CommunicationProfile { Speaks=["Tun","tun"] }.IsValid &&
            !new CommunicationProfile { Understands=[""] }.IsValid &&
            !new CommunicationProfile { Signal="says “Hello”." }.IsValid,
            "intentional silence is valid while ambiguous languages and quoted signal templates are rejected");
        var later = StoryEngine.Apply(book,state,"later");
        var fluent = CharacterDialogue.Speak(book,later,"echo",Question,Answer,"speech:Tun");
        Check.That(fluent.State.CharacterMemories.Any(m => m.CharacterId=="echo" && m.Item==Question && m.Language=="Tun") &&
            fluent.State.CharacterMemories.Any(m => m.CharacterId=="protagonist" && m.Item==Answer && m.Language=="Lume") &&
            !Remembers(fluent.State,"echo",Secret) && !Remembers(state,"echo",Question),
            "a scene override permits a two-language exchange without retroactive understanding");

        await PreviewAsync(book);
        await ReaderAsync();
        Reports();
        LanguageExceptions();
        await DeliveryAsync();
        await ActionHearingChecks.RunAsync();
        await AdaptiveRoutingChecks.DemandRepliesAsync();
        await IndirectCommandChecks.RunAsync();
        ConfrontationAccessChecks.Run();
        await DialoguePrivacyChecks.RunAsync();
        CapabilityChecks.Run();
        var speaking = Book();
        speaking.Characters[2] = new() { Id="spark", Name="Spark", PublicDescription="A small dog.",
            Communication=new() { Speaks=["Lume"] } };
        var talking = CharacterDialogue.Speak(speaking,StoryEngine.Start(speaking),"spark",Question,Answer,"speech:Lume");
        Check.That(talking.Action.Speech.Count == 2 && Remembers(talking.State,"protagonist",Answer),
            "a nonhuman character can speak when the manuscript grants that ability");
        Console.WriteLine("Passed language barriers, witnesses, nonverbal dialogue, scene overrides, reports and recall.");
    }

    private static bool Remembers(Reading state, string who, string text) =>
        state.CharacterMemories.Any(m => m.CharacterId == who && m.Item.Contains(text,StringComparison.Ordinal));

    private static async Task DeliveryAsync()
    {
        const string cue = "The guard was behind glass, and a door stood between the hall and the desk.";
        var book = new BookEdition
        {
            Id = "signal-house", Title = "Signal house", Edition = "1.0", Author = "Writer", Cover = "cover.png",
            Description = "A return in fog.", FormatVersion = 17, StartScene = "hall",
            NarrativeStyle = new() { Perspective = "Third person", Tense = "Past", Tone = "Quiet" }, IncidentalPolicy = new(),
            Characters = [new() { Id = "audible", Name = "Lou", Communication = new() { Speaks = [], Understands = [], Signal = "whistles" } }],
            Scenes = [new()
            {
                Id = "hall", Title = "The hall", Location = "Station", ViewpointName = "Kit", Passage = cue,
                People = new[] { "glass", "wall", "audible", "door", "listener" }.Select(id => new ScenePerson
                    { Id = id, Name = id == "audible" ? "Lou" : id, CanConverse = true, HearsSpeech = true, ObservesActions = true }).ToList(),
                World = new()
                {
                    Senses = ["hearing"],
                    WitnessSenses = new Dictionary<string, IReadOnlyList<string>>
                        { ["audible"] = ["hearing"], ["listener"] = ["hearing"] },
                    Social = new() { Attention = [
                        new("glass", cue) { Barrier = "glass" },
                        new("wall", cue) { Barrier = "wall" },
                        new("door", cue) { Barrier = "door", SpeakerId = "protagonist" }
                    ] }
                },
                Actions = [new() { Id = "wait", Label = "Wait", Passage = "Kit waited." }]
            }]
        };
        var state = StoryEngine.Start(book);
        var scene = book.Scenes[0];
        Check.That(CharacterDialogue.Modes(scene, "wall").Count == 0 &&
            CharacterDialogue.Modes(scene, "glass") is [{ Signal: true, AudibleOnly: false }] &&
            CharacterDialogue.Modes(scene, "audible") is [{ Signal: true, AudibleOnly: true }] &&
            CharacterDialogue.Modes(scene, "door") is [{ Signal: false }] &&
            CharacterDialogue.QuotedRequest(scene, "Tell listener, “Wait.”") != null,
            "walls, glass and directional hearing project the available communication methods");
        Check.Throws<InvalidOperationException>(() => CharacterDialogue.QuotedRequest(scene, "Tell wall, “Wait.”"),
            "naming a contact behind a wall does not fall through to free dialogue");
        Check.Throws<InvalidOperationException>(() => CharacterDialogue.Speak(book, state, "audible", "points to the door", null, "signal"),
            "a visual gesture cannot reach an audible-only contact");
        var whistle = CharacterDialogue.Speak(book, state, "audible", "knocks on the desk", null, "signal");
        Check.That(whistle.Action.Passage.Contains("Lou whistles.") && whistle.Action.Speech.Count == 0 &&
            Remembers(whistle.State, "audible", "knocks on the desk") &&
            Remembers(whistle.State, "listener", "knocks on the desk") &&
            !Remembers(whistle.State, "glass", "knocks on the desk") && !Remembers(whistle.State, "wall", "knocks on the desk"),
            "an audible signal reaches a hearing-only contact and eligible witnesses without becoming dialogue");
        var gesture = CharacterDialogue.Speak(book, state, "glass", "waves at the glass", null, "signal");
        Check.That(Remembers(gesture.State,"glass","waves at the glass") &&
            !gesture.Action.Passage.Contains("returns a signal") && !Remembers(gesture.State,"protagonist","returns a signal"),
            "a viewpoint that cannot see does not get a visual acknowledgment in prose or memory");
        Check.Throws<InvalidOperationException>(() => CharacterDialogue.Speak(book, state, "door", "Please wait.", null, "speech"),
            "ordinary speech does not clear a closed door");
        var raised = CharacterDialogue.Speak(book, state, "door", "Please wait.", null, "shout|speech");
        Check.That(Remembers(raised.State, "door", "Please wait.") && state.Revision == 0,
            "volume can establish actual reception before the action commits");
        var published = new PublishedBook(book, new(), "signal-house", new Dictionary<string, string>());
        using var provider = new ProviderStub();
        using var http = new HttpClient(provider);
        var (writer, _) = ProviderStub.Services(http, true);
        var opening = PreviewNavigation.Open(published, state);
        await Check.ThrowsAsync<InvalidOperationException>(() =>
            PreviewNavigation.AdvanceAsync(published, opening, null, "Tell wall, “Wait.”", () => writer),
            "blocked addressed speech stops in the ordinary Studio preview");
        Check.That(provider.Calls == 0, "an unreachable addressee never enters provider interpretation");
    }

    private static void LanguageExceptions()
    {
        var book = Book();
        var scene = book.Scenes[0];
        book.Characters.Add(new() { Id="caller", Name="Sol",
            Communication=new() { Speaks=["Tun","Lume"], DoesNotUnderstand=["Tun"] } });
        scene.People.Add(new() { Id="caller", CanConverse=true, HearsSpeech=true,
            Agency=new("accept","lend"), GuardedItems=["basket"] });
        var initial = StoryEngine.Start(book);
        Check.Throws<InvalidOperationException>(() => CharacterDialogue.Speak(book,initial,"caller",Secret,Answer,"speech:Tun"),
            "a named comprehension exception overrides the recipient's ability to pronounce a language");
        var reply = CharacterDialogue.Speak(book,initial,"caller",Question,Answer);
        Check.That(Remembers(reply.State,"caller",Question) && reply.Action.Speech.Count == 2 &&
            reply.State.CharacterMemories.Any(m => m.CharacterId == "caller" && m.Item == Question && m.Language == "Lume"),
            "a request without an explicit mode uses the first language the recipient understands");
        var mimic = Book();
        mimic.Characters[0] = new() { Id="protagonist", Name="Ari",
            Communication=new() { Speaks=["Tun","Lume"], DoesNotUnderstand=["Tun"] } };
        var speaker = StoryEngine.Start(mimic);
        Check.That(CharacterDialogue.Modes(mimic.Scenes[0],"watch") is [{ Signal:true }],
            "pronouncing a language without understanding it does not permit dialogue");
        Check.Throws<InvalidOperationException>(() => CharacterDialogue.Speak(mimic,speaker,"watch",Secret,null,"speech:Tun"),
            "the speaker must understand the selected language too");
        Check.That(!new CommunicationProfile { Understands=["Tun"], DoesNotUnderstand=["tun"] }.IsValid,
            "a single profile cannot both affirm and deny understanding the same language");

        var item = new PersonalItem(Guid.NewGuid(),"basket","caller",scene.Id,null,"caller");
        var withItem = initial with { PersonalItems=[item] };
        var request = StoryEngine.Available(book,withItem).Single(a => a.Id.StartsWith("ask-caller-"));
        var lent = StoryEngine.Apply(book,withItem,request.Id);
        Check.That(lent.PersonalItems.Single().HolderId == scene.ViewpointId && Remembers(lent,"echo","basket") &&
            !Remembers(lent,"watch","basket"),"a loan request uses one common language for the entire exchange");
        book.Characters[^1] = new() { Id="caller", Name="Sol", Communication=new() { Speaks=["Vey"], Understands=[] } };
        var incompatible = StoryEngine.Start(book) with { PersonalItems=[item] };
        Check.That(StoryEngine.Available(book,incompatible).All(a => !a.Id.StartsWith("ask-caller-")),
            "a verbal loan request cannot transfer an item to someone without a common language");
    }

    internal static BookCatalog WriteCatalog(string folder)
    {
        File.WriteAllBytes(Path.Combine(folder,"book.json"),JsonSerializer.SerializeToUtf8Bytes(Book(),JsonSerializerOptions.Web));
        File.WriteAllText(Path.Combine(folder,"world.json"),"""{"entries":[]}""");
        var assets = Directory.CreateDirectory(Path.Combine(folder,"assets"));
        File.Copy(Program.Fixture("station","assets","cover.png"),Path.Combine(assets.FullName,"cover.png"));
        return new BookCatalog(folder);
    }

    private static void Reports()
    {
        const string topic = "the berth";
        var book = Book();
        book.Characters[0] = new() { Id="protagonist", Name="Ari", Communication=new() { Speaks=["Tun"] } };
        book.Characters.Add(new() { Id="listener", Name="Sol", Communication=new() { Speaks=[], Understands=["Tun"] } });
        var dock = book.Scenes[0];
        dock.People.Add(new() { Id="listener", HearsSpeech=true, CanConverse=true, SubjectName="Ari" });
        dock.Actions.Add(new()
        {
            Id="announce", Label="Announce the berth", Passage=$"“{Secret}”",
            Account=new("protagonist",topic,Secret,"observed") { HeardBy=["echo","listener","visitor"] }
        });
        dock.Actions.Add(new() { Id="follow-echo", Label="Follow Echo", Passage="Ari looked up.", To="quay" });
        book.Scenes.Add(new()
        {
            Id="quay", Title="The quay", Location="Wharf", ViewpointId="echo", ViewpointName="Echo", Passage="The quay was clear.",
            Actions=[
                new() { Id="wait", Label="Wait", Passage="Time passed." },
                new() { Id="find-berth", Label="Go to berth seventeen", Passage="Echo headed there.",
                    BeliefRequires=new("echo",topic,Secret) }
            ]
        });
        var heard = StoryEngine.Apply(book,StoryEngine.Start(book),"announce");
        Check.That(Remembers(heard,"listener",Secret) && !Remembers(heard,"echo",Secret) && !Remembers(heard,"visitor",Secret),
            "authored listeners need receptive knowledge, including listeners who cannot speak");
        var offered = StoryEngine.Available(book,heard).Where(a => a.Account?.Basis == "reported").ToArray();
        Check.That(offered.Length == 1 && offered[0].Label.Contains("Kit"),
            "repeating an account requires a language that can reach the recipient");
        var reported = StoryEngine.Apply(book,heard,offered.Single().Id);
        Check.That(Remembers(reported,"watch",Secret) && !Remembers(reported,"echo",Secret) && !Remembers(reported,"visitor",Secret),
            "automatic reports filter witnesses independently of the direct recipient");
        var echo = StoryEngine.Apply(book,reported,"follow-echo");
        Check.That(StoryEngine.Available(book,echo).All(a => a.Id != "find-berth"),
            "merely overhearing the account cannot satisfy a belief gate on a later viewpoint");
    }

    private static async Task PreviewAsync(BookEdition book)
    {
        var published = new PublishedBook(book,new WorldGuide(),"dialogue",new Dictionary<string,string>());
        var opening = PreviewNavigation.Open(published,published.StartReading(null));
        using var provider = new ProviderStub();
        using var http = new HttpClient(provider);
        var (writer,_) = ProviderStub.Services(http,true);
        provider.Reply = (instruction,input) =>
        {
            Check.That(!input.GetRawText().Contains(Secret,StringComparison.Ordinal),
                "neither reply generation nor review receives previously misunderstood content");
            return input.TryGetProperty("proposedReply",out _) ? """{"approved":true}""" : JsonSerializer.Serialize(new { reply=Answer });
        };
        await Check.ThrowsAsync<InvalidOperationException>(
            () => PreviewNavigation.AdvanceAsync(published,opening,null,Secret,()=>writer,"echo",mode:"speech:Tun"),
            "Studio rejects a forged language selection before requesting a reply");
        await Check.ThrowsAsync<InvalidOperationException>(
            () => PreviewNavigation.AdvanceAsync(published,opening,null,$"Tell Rei, “{Secret}”",()=>writer),
            "Studio blocks quoted requests across a barrier before provider routing");
        await Check.ThrowsAsync<InvalidOperationException>(
            () => PreviewNavigation.AdvanceAsync(published,opening,null,$"Ask the traveller, “{Secret}”",()=>writer),
            "a known alias cannot bypass the language barrier");
        Check.That(provider.Calls == 0 && opening.State.Revision == 0 && opening.State.CharacterMemories.Count == 0,
            "a rejected Studio submission leaves no dialogue, witnesses or generated text");
        var silent = await PreviewNavigation.AdvanceAsync(published,opening,null,Question,()=>writer,"spark",mode:"speech:Lume");
        var asymmetric = await PreviewNavigation.AdvanceAsync(published,opening,null,Question,()=>writer,"cadet",mode:"speech:Lume");
        Check.That(provider.Calls == 0 && Remembers(asymmetric.State,"cadet",Question) &&
            asymmetric.State.Turns.Single().Speech is { Count:1 } &&
            Remembers(silent.State,"spark",Question) && silent.Moments[^1].Text.Contains("Spark " + Signal) &&
            Remembers(silent.State,"visitor",Signal) && !Remembers(silent.State,"watch",Signal) &&
            PassageLayout.Current(book,silent).All(b => !b.Text.Contains(Signal) || b.VoicedLength == 0),
            "a listener who understands the question may respond nonverbally without invented speech");
        var overheard = await PreviewNavigation.AdvanceAsync(published,opening,null,Secret,()=>null,"watch",mode:"speech:Tun");
        var common = await PreviewNavigation.AdvanceAsync(published,overheard,null,Question,()=>writer,"echo",mode:"speech:Lume");
        Check.That(provider.Calls == 2 && common.State.Turns[^1].Speech is { Count:2 } &&
            Remembers(common.State,"protagonist",Answer) && Remembers(common.State,"echo",Question) &&
            Remembers(common.State,"spark",Answer) && !Remembers(common.State,"watch",Answer) &&
            !Remembers(common.State,"visitor",Answer) && !Remembers(common.State,"watch",Question),
            "a compatible language supports reviewed dialogue and each witness understands only its own languages");
    }

    private static async Task ReaderAsync()
    {
        var folder = Directory.CreateTempSubdirectory("numa-communication-");
        try
        {
            var catalog = WriteCatalog(folder.FullName);
            var store = new MemoryStore();
            using var provider = new ProviderStub();
            using var http = new HttpClient(provider);
            var (writer,menu) = ProviderStub.Services(http,false);
            var reader = new ReaderLibrary(catalog,store,new TestIdentity("reader-a"),writer,menu);
            var initial = await reader.StartAsync("landing");
            var (online,_) = ProviderStub.Services(http,true);
            var live = new ReaderLibrary(catalog,store,new TestIdentity("reader-a"),online,menu);
            await Check.ThrowsAsync<InvalidOperationException>(
                () => live.SpeakAsync(initial.Id,initial.Revision,"spark",Secret,initial.SubmissionId,"speech:Tun"),
                "an animal's ability to signal cannot authorize speech it cannot understand");
            await Check.ThrowsAsync<InvalidOperationException>(
                () => live.CustomAsync(initial.Id,initial.Revision,$"Say “{Secret}” to Rei",initial.SubmissionId),
                "a quoted request to a signal-only contact cannot become a custom spoken exchange");
            var unchanged = await store.GetAsync("reader-a",initial.Id);
            Check.That(unchanged.Revision == initial.Revision && unchanged.Save.LastSubmission is null &&
                unchanged.Save.State.CharacterMemories.Count == 0 && unchanged.Save.State.Turns.Count == 0 &&
                unchanged.Save.Moments.Count == 1 && provider.Calls == 0,
                "incompatible speech has no persisted effect and cannot trigger an AI request");
            var called = await reader.SpeakAsync(initial.Id,initial.Revision,"watch",Secret,initial.SubmissionId,"speech:Tun");
            var understood = await reader.SpeakAsync(called.Id,called.Revision,"spark",Question,mode:"speech:Lume");
            var observed = await reader.ChooseAsync(initial.Id,understood.Revision,"follow");
            Check.That(observed.KnownFacts.All(f => !f.Contains(Secret)) && observed.KnownFacts.Any(f => f.Contains(Question)),
                "changing viewpoint discloses only words understood by that participant");
            await Check.ThrowsAsync<InvalidOperationException>(
                () => reader.SpeakAsync(observed.Id,observed.Revision,"protagonist",Secret,mode:"speech:Lume"),
                "understanding a language does not grant the ability to speak it");
            await Check.ThrowsAsync<InvalidOperationException>(
                () => reader.CustomAsync(observed.Id,observed.Revision,$"Tell Ari, “{Secret}”"),
                "typing a quoted request cannot bypass the character's inability to speak");
            var signal = await reader.SpeakAsync(observed.Id,observed.Revision,"protagonist","taps the step.",mode:"signal");
            var resumed = await reader.GetAsync(signal.Id);
            Check.That(signal.Passage.SequenceEqual(resumed.Passage) && resumed.Passage.All(b => b.VoicedLength == 0) &&
                resumed.Paragraphs.Any(p => p.Contains("taps the step.")) &&
                (await store.GetAsync("reader-a",signal.Id)).Save.State.Turns[^1].Speech is null or { Count:0 },
                "a nonverbal viewpoint can participate and reread the exchange without synthetic human dialogue");
        }
        finally { folder.Delete(true); }
    }
}
