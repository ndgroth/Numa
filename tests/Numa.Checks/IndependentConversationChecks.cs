using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class IndependentConversationChecks
{
    private const string Evidence = "The two guides work beside the window.";
    private const string Claim = "The east trail is open.";
    private const string Question = "Which trail is open?";
    private static ScenePerson Guide(string id,string name) => new()
        { Id=id, Name=name, CanConverse=true, SubjectName="Lee", HearsSpeech=true, ObservesActions=true };

    private static BookEdition Lodge(IReadOnlyList<AttentionRule>? attention=null,bool third=false,
        StoryCalendar? calendar=null)
    {
        var cast = new List<ScenePerson> { Guide("guide","Rory"), Guide("scout","Finn") };
        if (third) cast.Add(Guide("porter","Quinn"));
        return new()
        {
            Id="trail", Edition="1.0", Title="The pass", Description="A mountain journey.", Author="Writer",
            FormatVersion=25, Cover="cover.png", StartScene="lodge", IncidentalPolicy=new(), Calendar=calendar,
            NarrativeStyle=new() { Tense="Present", Perspective="First person", Tone="Quiet" },
            Scenes=[
                new() { Id="lodge", Title="Lodge", Location="The lodge", ViewpointId="lee", ViewpointName="Lee",
                    Passage=Evidence, People=cast, World=attention == null ? null : new() { Social=new() { Attention=attention } },
                    Actions=[
                        new() { Id="cross", Label="Cross the ridge", Passage="I crossed the ridge.", To="ridge", Minutes=6 },
                        new() { Id="go", Label="Go outside", Passage="I left.", To="ridge" },
                        new() { Id="end", Label="Leave", Passage="I went home.", To="home" }] },
                new() { Id="ridge", Title="Ridge", Location="A ridge", ViewpointId="lee", ViewpointName="Lee",
                    Passage="The ridge is quiet.", Actions=[
                        new() { Id="return", Label="Go back", Passage="I went back.", To="lodge" },
                        new() { Id="end", Label="Go home", Passage="I went home.", To="home" }] },
                new() { Id="home", Title="Home", Location="Home", ViewpointId="lee", ViewpointName="Lee",
                    Passage="I arrived.", Ending=true }
            ],
            EventRules=[new("exchange",null,"guide","lodge","Discuss the route.")
            {
                Delay=2, OnEntry=["lodge"], Evidence=Evidence, Topic="trail",
                Exchange=[new("guide","scout","say",Claim) { Intent="inform" },
                    new("scout","guide","say","I will help.") { Intent="support" }]
            }]
        };
    }

    private static Reading Wait(BookEdition book,Reading state,int minutes=6) =>
        PhysicalItems.Wait(book,state,$"wait {minutes} minutes")!.Value.State;
    private static Reading Reload(Reading state) => JsonSerializer.Deserialize<Reading>(JsonSerializer.Serialize(state))!;

    internal static async Task RunAsync()
    {
        var book = Lodge();
        var start = StoryEngine.Start(book);
        var here = Wait(book,start);
        var away = Reload(StoryEngine.Apply(book,start,"cross"));
        Check.That(here.CharacterMemories.Any(m=>m.CharacterId=="lee" && m.Kind=="overheard-speech") &&
            !away.CharacterMemories.Any(m=>m.CharacterId=="lee" && m.Item.Contains(Claim)) &&
            away.Events.Single().Outcome==EventOutcome.Applied, "an offstage conversation proceeds while the traveller hears nothing");
        CharacterMemory Receipt(Reading state) => state.CharacterMemories.Single(m=>m.CharacterId=="scout" && m.Topic=="trail");
        Check.That(Receipt(here).InCompany && !Receipt(away).InCompany,
            "a traveller cannot turn private testimony into a public statement");
        Check.That(away.CharacterMemories.Single(m=>m.CharacterId=="scout" && m.Kind=="heard-from").ObservedAt==2 &&
            away.SocialHistory.Any(s=>s.Kind=="reaction" && s.Minute==2 && s.Attitude?.Trust==1),
            "speech and social reactions are dated at the exchange rather than arrival");
        var masked = Wait(book,start with { ExperienceHistory=[
            new(0,0,"lodge","lee","disguise","identity","masked","the visitor") { SubjectId="guide" }] });
        Check.That(masked.CharacterMemories.Any(m=>m.Kind=="heard-from" && m.CharacterId=="scout" && m.SubjectName=="Rory") &&
            !masked.CharacterMemories.Any(m=>m.CharacterId=="lee" && m.SubjectName=="Rory"),
            "the reader's disguise knowledge does not change the other listener's recognition");
        var blocked = Lodge([new("scout",Evidence) { SpeakerId="guide", Barrier="wall" }]);
        var silent = Wait(blocked,StoryEngine.Start(blocked));
        Check.That(silent.Events.Single().Outcome==EventOutcome.Cancelled && !silent.SocialHistory.Any(s=>s.Attitude!=null) &&
            !silent.CharacterMemories.Any(m=>m.Item==Claim), "an inaccessible exchange cannot silently transfer trust or knowledge");
        Console.WriteLine("Passed travel privacy, private company, precise moments, independent recognition and blocked speech.");
        Inquiries();
        Priorities();
        await InReader();
    }

    private static BookEdition InquiryBook(StoryCalendar? calendar=null,IReadOnlyList<AttentionRule>? attention=null,
        bool alternative=false,int grace=4,int backupValue=5)
    {
        var book = Lodge(attention,third:true,calendar);
        StoryEventRule Ask(string id,string source,int value) => new(id,null,"guide","lodge","Check the trail.")
        {
            OnEntry=["lodge"], Delay=2, Evidence=Evidence, PlanId=alternative ? "route" : null,
            Initiative=new(value) { GraceMinutes=grace, Inquiry=new("trail",Question) { SourceId=source } }
        };
        book.EventRules[0] = Ask("ask","scout",10);
        if (alternative) book.EventRules.Add(Ask("backup","porter",backupValue));
        return book;
    }

    private static Reading Informed(BookEdition book,string line=Claim)
    {
        var state = StoryEngine.Start(book);
        return state with { CharacterMemories=[new("scout","scout","account-observed",line,"lodge",0)
            { Topic="trail", ObservedAt=0, EvidenceSource="chart", EvidenceVersion=2, ValidUntil=20 }] };
    }

    private static void Inquiries()
    {
        StoryCalendar calendar = new() { Schedules=[
            new("scout",[new(0,4,"lodge","work",Evidence)]),
            new("guide",[new(4,1,"lodge","work",Evidence)]) ] };
        var scheduled = InquiryBook(calendar);
        var later = Wait(scheduled,Informed(scheduled));
        var pending = Reload(Wait(scheduled,Informed(scheduled),3));
        var resumed = Wait(scheduled,pending,3);
        Check.That(later.Events.Single().ResolvedMinute==5 && pending.Events.Single().DueMinute==5 &&
            resumed.CharacterMemories.Any(m=>m.CharacterId=="guide" && m.Topic=="trail" && m.ReceivedAt==5),
            "actor and source wait for a joint gap after a saved postponement");
        var late = InquiryBook(calendar,grace:2);
        Check.That(Wait(late,Informed(late)).Events.Single().Outcome==EventOutcome.Cancelled,
            "the grace period stays anchored to the initial request");
        var choice = InquiryBook(calendar,alternative:true);
        var now = Wait(choice,Informed(choice));
        Check.That(now.Events.Single() is { RuleId:"backup", ResolvedMinute:2, Outcome:EventOutcome.Applied } &&
            !now.CharacterMemories.Any(m=>m.CharacterId=="guide" && m.Topic=="trail"),
            "an available alternative takes precedence without reading a source's private answer");
        var partial = InquiryBook(attention:[new("guide",Evidence) { SpeakerId="scout", Distance="far",
            Fragments=[new(Claim,"east trail")] }]);
        var heard = Wait(partial,Informed(partial));
        Check.That(heard.CharacterMemories.Any(m=>m.CharacterId=="guide" && m.Kind=="speech-fragment" && m.Item=="east trail") &&
            !heard.CharacterMemories.Any(m=>m.CharacterId=="guide" && m.Topic=="trail") &&
            !heard.SocialHistory.Any(s=>s.Kind=="reported-to" || s.Estimate!=null),
            "a fragment cannot be mistaken for a full reply or create a delivery receipt");
        Check.That(heard.CharacterMemories.Single(m=>m.CharacterId=="porter" && m.Topic=="trail") is
            { EvidenceSource:"chart", EvidenceVersion:2, ObservedAt:0, ReceivedAt:2, ValidUntil:20 } &&
            heard.CharacterMemories.Any(m=>m.CharacterId=="lee" && m.Topic=="trail"),
            "a listener with a clear channel retains the original date, edition and expiry");
        var plain = InquiryBook();
        var quoted = StoryEngine.Apply(plain,Informed(plain,"I promise to check the lamp within 5 minutes."),"cross");
        Check.That(!quoted.CharacterMemories.Any(m=>m.CharacterId=="lee" && m.Item.Contains("lamp")) &&
            Negotiations.Known(quoted,"scout").Count==0 && quoted.CharacterMemories.Any(m=>m.CharacterId=="guide" &&
                m.Topic=="trail" && m.Item.Contains("lamp")), "an answer about a promise is not a new agreement");
        Console.WriteLine("Passed shared availability, alternative sources, partial replies, overheard evidence and quoted promises.");
    }

    private static void Priorities()
    {
        var book = InquiryBook(alternative:true,backupValue:10);
        var start = Informed(book);
        var reluctant = new SocialChange(0,"lodge","snub","scout","guide","reaction") { Attitude=new(Trust:-3) };
        var early = Wait(book,start with { SocialHistory=[reluctant with { Minute=5 }] });
        var refused = Wait(book,start with { SocialHistory=[reluctant] });
        Check.That(early.CharacterMemories.Any(m=>m.CharacterId=="guide" && m.Topic=="trail") &&
            refused.Events.Single().RuleId=="ask" &&
            refused.SocialHistory.Any(s=>s.Kind=="consultation" && s.Response=="unanswered") &&
            !refused.CharacterMemories.Any(m=>m.CharacterId=="guide" && m.Topic=="trail"),
            "a later disagreement cannot change an earlier answer, and reluctance is private to the respondent");
        var next = StoryEngine.Apply(book,StoryEngine.Apply(book,Reload(refused),"go"),"return");
        var retry = Wait(book,next);
        Check.That(retry.Events.Last().RuleId=="backup" && refused.Events.Count==1 &&
            retry.CharacterMemories.Any(m=>m.CharacterId=="porter" && m.Kind=="heard-from" && m.Item==Question),
            "after an unanswered question an equally attractive new source gets a turn");
        var cold = Wait(book,start with { SocialHistory=[reluctant with { ActorId="guide", SubjectId="scout",
            Attitude=new() { Resentment=1 } }] });
        Check.That(cold.Events.Single().RuleId=="backup" && early.Events.Single().RuleId=="ask",
            "the investigator's own resentment affects the choice of source");

        var work = Lodge();
        var optional = new StoryEventRule("optional",null,"guide","lodge","Check the equipment.")
            { OnEntry=["lodge"], Delay=2, Evidence=Evidence, PlanId="jobs", Initiative=new(4) };
        work.EventRules[0] = optional;
        work.EventRules.Add(optional with { Id="promise", Intention="Keep the agreement.",
            Fulfils=new("scout","work beside the window"), Witnesses=["scout"] });
        var idle = StoryEngine.Start(work);
        var accepted = idle with { SocialHistory=[new(0,"lodge","duty","guide","scout","agreement")
            { Promise=new(1,"guide","scout","work beside the window",2,"accepted") { Audience=["guide","scout"] } }] };
        var kept = Wait(work,accepted);
        Check.That(Wait(work,idle).Events.Single().RuleId=="optional" && kept.Events.Single().RuleId=="promise" &&
            Negotiations.Known(kept,"scout").Single().Status=="fulfilled" &&
            SocialDynamics.Attitude(kept,"scout","guide").Trust==1, "an accepted duty breaks a tie and changes trust once");
        var delivery = Lodge();
        delivery.Facts.Add(new() { Id="finished", Kind="event", Label="The job is finished.", KnownTo=["guide"] });
        delivery.EventRules[0] = optional with { PlanId=null, Add=["finished"], Witnesses=["lee"] };
        var agreed = StoryEngine.Start(delivery) with { SocialHistory=[new(0,"lodge","job","guide","lee","agreement")
            { Promise=new(1,"guide","lee","check the window",9,"accepted")
                { Audience=["guide","lee"], ResultFact="finished" } }] };
        var present = Wait(delivery,agreed);
        var absent = StoryEngine.Apply(delivery,agreed,"cross");
        Check.That(Negotiations.Known(present,"lee").Single().Status=="fulfilled" &&
            Negotiations.Known(absent,"guide").Single().Status=="fulfilled" &&
            Negotiations.Known(absent,"lee").Single().Status=="accepted" &&
            SocialDynamics.Attitude(absent,"lee","guide").Trust==0,
            "a traveller cannot grant trust for a job completed out of sight during the journey");
        Console.WriteLine("Passed decision-time trust, private refusals, changes of source, resentment and promised work.");
    }

    private static async Task InReader()
    {
        var temp = Directory.CreateTempSubdirectory("numa-overheard-");
        try
        {
            var catalog = await SocialDynamicsChecks.CouncilCatalogAsync(temp.FullName,Lodge());
            var edition = catalog.Current("trail");
            var store = new MemoryStore();
            using var provider = new ProviderStub();
            using var http = new HttpClient(provider);
            var (writer,menus) = ProviderStub.Services(http,false);
            var reader = new ReaderLibrary(catalog,store,new TestIdentity("witness"),writer,menus);
            var opening = PreviewNavigation.Open(edition,StoryEngine.Start(edition.Book));
            Task<SavedRun> Submit(PublishedBook book,SavedRun save,string text) =>
                PreviewNavigation.AdvanceAsync(book,save,null,text,() => null);
            var here = await Submit(edition,opening,"wait 6 minutes");
            var moment = here.Moments[^1];
            Check.That(moment.Text.Contains("Rory said") && moment.Text.Contains("Finn said") &&
                moment.Text.IndexOf(Claim,StringComparison.Ordinal)<moment.Text.IndexOf("I will help",StringComparison.Ordinal) &&
                moment.GeneratedSpeech is [{ CharacterId:"guide" } first,{ CharacterId:"scout" }] &&
                moment.Text.Substring(first.Start,first.Length)==$"“{Claim}”",
                "the reader gets the witnessed lines in order with the correct spoken ranges");
            var saved = JsonSerializer.Deserialize<SavedRun>(JsonSerializer.Serialize(here))!;
            var recall = await Submit(edition,saved,"What did I overhear?");
            Check.That(recall.State.Minute==here.State.Minute && recall.Moments[^1].Text.Contains(Claim) &&
                recall.Moments[^1].Text.Contains("Minute 2") &&
                !(await Submit(edition,saved,"wait 1 minute")).Moments[^1].Text.Contains(Claim),
                "recall is dated, costs no time and does not replay a conversation on later turns");
            await store.WriteAsync("witness",edition,saved,null);
            var view = await reader.GetAsync(here.State.Id);
            Check.That(view.Notes!.Value.Overheard is [{ Person:"Finn", Turn:1 },{ Person:"Rory", Turn:1 }] &&
                provider.Calls==0, "the notebook associates the two lines with the witnessed turn without a provider");
            var away = await Submit(edition,opening,"Cross the ridge");
            Check.That(!away.Moments[^1].Text.Contains(Claim) &&
                !(await Submit(edition,away,"What did I overhear?")).Moments[^1].Text.Contains(Claim),
                "neither narration nor recall discloses an exchange at the departure site");
            var quiet = Lodge([new("lee",Evidence) { SpeakerId="guide", Distance="far", Fragments=[new(Claim,"east trail")] },
                new("lee",Evidence) { SpeakerId="scout", Barrier="glass" }]);
            var quietBook = new PublishedBook(quiet,new WorldGuide(),"quiet",new Dictionary<string,string>());
            var bits = await Submit(quietBook,PreviewNavigation.Open(quietBook,StoryEngine.Start(quiet)),"wait 6 minutes");
            var partial = await Submit(quietBook,bits,"What did I only partly hear?");
            var words = await Submit(quietBook,bits,"Which words did I catch?");
            Check.That(bits.Moments[^1].GeneratedSpeech is not { Count:>0 } && bits.Moments[^1].Text.Contains("east trail") &&
                !bits.Moments[^1].Text.Contains(Claim) && !bits.Moments[^1].Text.Contains("I will help") &&
                partial.Moments[^1].Text.Contains("out of earshot") && words.Moments[^1].Text.Contains("east trail") &&
                !words.Moments[^1].Text.Contains("earshot") && !words.Moments[^1].Text.Contains(Claim),
                "a fragment and a silent sighting cannot be expanded into a quotation or full voice line");
            Console.WriteLine("Passed visible background dialogue, playback ranges, dated recall, partial hearing and notebook history.");
        }
        finally { temp.Delete(true); }
    }
}
