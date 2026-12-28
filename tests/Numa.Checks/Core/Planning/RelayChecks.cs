using System.Text.Json;
using Numa.Core;

namespace Numa.Checks;

internal static class RelayChecks
{
    private const string Topic = "the dusk berth";
    private const string Claim = "The dusk berth is number six.";
    private const string Misheard = "The dusk berth is number ten.";
    private const string Place = "A painted board hangs behind the desk. " + Claim;

    private static StoryEventRule Send(string id,string from,string to,int delay) =>
        new(id,null,from,"desk","Pass the news to a colleague.")
        {
            OnEntry=["desk"],Evidence=Claim,Topic=Topic,Delay=delay,Permanent=true,
            Initiative=new(10) { Relay=new(to) }
        };

    private static BookEdition Fixture(bool chain=true,bool barrier=false,int format=BookEdition.SocietyFormat)
    {
        static ScenePerson Person(string id,string name,bool hears=false) =>
            new() { Id=id, Name=name, CanConverse=true, HearsSpeech=hears };
        var first = Send("r12","eli","kit",2);
        var rules = new List<StoryEventRule>();
        if (chain)
        {
            rules.Add(new("r73",null,"eli","desk","Consult the board.")
            {
                OnEntry=["desk"],Delay=1,Permanent=true,Evidence=Claim,Topic=Topic,
                Initiative=new(9) { Inquiry=new(Topic,"Which berth?") { Observation=Claim,Sense="sight",MaxAge=9 } }
            });
            rules.Add(first with { OnEntry=[],AfterEvent="r73",Initiative=new(10) { AfterResult="completed",
                Relay=new("kit") { Expected=Claim,MisunderstoodAs=Misheard } } });
            rules.Add(Send("r98","kit","uma",2) with { OnEntry=[],AfterEvent="r12",
                Initiative=new(10) { AfterResult="received",Relay=new("uma") { Expected=Misheard } } });
            rules.Add(Send("r45","uma","eli",1) with { OnEntry=[],AfterEvent="r98",
                Initiative=new(10) { AfterResult="received",Relay=new("eli") } });
        }
        else rules.Add(first);
        return new()
        {
            Id="tides",Edition="1.0",FormatVersion=format,Title="Last boat",Author="Writer",Cover="cover.png",
            Description="An evening crossing.",StartScene="desk",IncidentalPolicy=new(),
            NarrativeStyle=new() { Tense="Present",Perspective="First person",Tone="Quiet" },
            Characters=[new() { Id="eli",Name="Eli" },new() { Id="kit",Name="Kit" },
                new() { Id="uma",Name="Uma" },new() { Id="wes",Name="Wes" }],
            EventRules=rules,
            Scenes=[
                new() { Id="desk",Title="Board",Location="Landing",Passage=Place,ViewpointName="Sal",
                    People=[Person("eli","Eli"),Person("kit","Kit"),Person("uma","Uma"),Person("wes","Wes",true)],
                    World=barrier ? new() { Social=new() { Attention=[new("kit",Claim) { SpeakerId="eli",Barrier="wall" }] } } : null,
                    Actions=[new() { Id="a5",To="road",Label="Go to the road",Passage="I cross the yard.",Minutes=1 }] },
                new() { Id="road",Title="Hill",Location="Hill",Passage="I look down at the landing.",ViewpointName="Sal",
                    Actions=[new() { Id="a2",To="desk",Label="Return",Passage="I walk back.",Minutes=1 }] }
            ]
        };
    }

    private static Reading Wait(BookEdition book,Reading state,int minutes) =>
        PhysicalItems.Wait(book,state,$"wait {minutes} minutes")!.Value.State;

    internal static Task RunAsync()
    {
        var package = StoryPackage.Load(JsonSerializer.SerializeToUtf8Bytes(Fixture(),JsonSerializerOptions.Web),
            """{"entries":[]}"""u8.ToArray());
        var book = package.Book;
        var away = StoryEngine.Apply(book,package.StartReading(),"a5");
        var first = Wait(book,away,2);
        Check.That(first.Events is [_,{ Outcome:EventOutcome.Applied },{ Outcome:EventOutcome.Pending,RelayIndex:not null }]
            && KnowledgeHistory.Preferred(first,"kit",Topic)?.Item == Misheard &&
            KnowledgeHistory.Preferred(first,"wes",Topic)?.Item == Claim &&
            KnowledgeHistory.Preferred(first,"uma",Topic) == null &&
            first.CharacterMemories.Any(m => m.CharacterId == "kit" && m.Kind == "heard-from" && m.Item == Claim) &&
            !first.CharacterMemories.Any(m => m.CharacterId == "wes" && m.Item == Misheard),
            "a listener can misunderstand a report while bystanders hear the actual words");
        var saved = JsonSerializer.Deserialize<Reading>(JsonSerializer.SerializeToUtf8Bytes(first))!;
        var returned = StoryEngine.Apply(book,Wait(book,saved,2),"a2");
        Check.That(KnowledgeHistory.Preferred(returned,"protagonist",Topic) == null,
            "returning cannot reveal a private discussion");
        var asked = CharacterDialogue.Speak(book,returned,"uma","What have you heard about the dusk berth?",null).State;
        var reply = SocialDynamics.Transcript(asked);
        Check.That(reply?.Detail?.Contains(Misheard,StringComparison.Ordinal) == true &&
            !reply.Detail.Contains("Eli") && !reply.Detail.Contains("Kit") &&
            KnowledgeHistory.Preferred(asked,"protagonist",Topic) is { ReportedBy:"uma",Item:Misheard },
            "asking the last listener reveals their account without exposing private intermediaries");
        foreach (var run in new[] { Wait(book,saved,5), Wait(book,away,7) })
        {
            var last = KnowledgeHistory.Preferred(run,"uma",Topic);
            Check.That(run.Events is [_,_,{ Outcome:EventOutcome.Applied },{ Outcome:EventOutcome.Cancelled }] &&
                run.SocialHistory.Count(c => c.Kind == "relay") == 2 &&
                last is { Item:Misheard,ObservedAt:1,ReceivedAt:5,ValidUntil:10,ReportedBy:"kit" } &&
                last.EvidenceSource == KnowledgeHistory.Preferred(run,"eli",Topic)!.EvidenceSource &&
                !run.CharacterMemories.Any(m => m.CharacterId == "protagonist" && m.Topic == Topic) &&
                KnowledgeHistory.Supporting(run,KnowledgeHistory.Evidence(run,"wes",Topic)).Length == 1 &&
                SocialDynamics.Attitude(run,"uma","kit") == new SocialAttitude() &&
                KnowledgeHistory.Preferred(Wait(book,run,2),"uma",Topic) == null,
                "multi-hop evidence keeps its origin and expiry, never loops, votes twice or affects an absent reader");
        }
        var erased = saved with { SocialHistory=saved.SocialHistory.Where(s => s.Kind != "relay").ToList() };
        var corrupted = saved with { CharacterMemories=saved.CharacterMemories.Select(m =>
            m.CharacterId=="kit" && m.Topic==Topic ? m with { RelayPath=["wes"] } : m).ToList() };
        var replaced = saved with { CharacterMemories=[..saved.CharacterMemories,
            new("kit","kit","account-correction",Claim,"desk",saved.Revision)
                { Topic=Topic,EvidenceVersion=1,EvidenceSource=KnowledgeHistory.Preferred(saved,"kit",Topic)!.EvidenceSource,ObservedAt=3 }] };
        Check.That(new[] { erased,corrupted,replaced }.All(s => KnowledgeHistory.Preferred(Wait(book,s,3),"uma",Topic) == null),
            "a missing receipt or fresh correction stops the old version at the next hop");
        CheckGuards();
        MixedRoute();
        Console.WriteLine("Passed secondary reports, interpretation, corrections, allegiance, source limits and replay.");
        return Task.CompletedTask;
    }

    private static void MixedRoute()
    {
        var book = Fixture(chain:false);
        book.EventRules.Add(new("r33",null,"uma","desk","Consult another passenger.")
        {
            OnEntry=["desk"],Evidence=Claim,Topic=Topic,Delay=4,Permanent=true,
            Initiative=new(10) { Inquiry=new(Topic,"Which berth?") { SourceId="kit" } }
        });
        book.EventRules.Add(Send("r42","uma","eli",1) with
        {
            AfterEvent="r33",OnEntry=[],Initiative=new(10) { AfterResult="answered",Relay=new("eli") }
        });
        book.Validate();
        var state = StoryEngine.Start(book) with
        {
            CharacterMemories=[new("eli","eli","account-observed",Claim,"desk",0)
                { Topic=Topic,EvidenceSource="harbour",EvidenceVersion=2,ObservedAt=0 }]
        };
        var half = Wait(book,state,4);
        var reload = JsonSerializer.Deserialize<Reading>(JsonSerializer.SerializeToUtf8Bytes(half))!;
        var end = Wait(book,reload,2);
        Check.That(KnowledgeHistory.Preferred(end,"uma",Topic) is
                { EvidenceSource:"harbour",EvidenceVersion:2,RelayPath:["eli","kit"] } &&
            end.Events.Single(e => e.RuleId == "r42").Outcome == EventOutcome.Cancelled &&
            end.SocialHistory.Count(c => c.Kind == "relay") == 1,
            "an inquiry in the middle of a chain cannot bypass cycle protection across a save");
    }

    private static void CheckGuards()
    {
        var ordinary = Fixture(chain:false);
        ordinary.Validate();
        var start = StoryEngine.Start(ordinary);
        var account = new CharacterMemory("eli","eli","account-observed",Claim,"desk",0)
            { Topic=Topic,ObservedAt=0,EvidenceSource="cooperative",EvidenceVersion=4,ValidUntil=8 };
        Reading Read(BookEdition book,CharacterMemory item) =>
            Wait(book,StoryEngine.Start(book) with { CharacterMemories=[item] },3);
        static bool Delivered(Reading state) => state.SocialHistory.Any(s => s.Kind == "relay");
        var publicReport = Read(ordinary,account);
        Check.That(Delivered(publicReport) &&
            KnowledgeHistory.Preferred(publicReport,"kit",Topic) is { EvidenceSource:"cooperative",EvidenceVersion:4,
                ObservedAt:0,ReceivedAt:2,ValidUntil:8 } &&
            KnowledgeHistory.Preferred(publicReport,"protagonist",Topic)?.Item == Claim,
            "a current correction reaches the listener and only the attentive local audience");
        foreach (var invalid in new[] { account with { Confidential=true },account with { ValidUntil=2 },
            account with { ReceivedAt=4 },account with { ReportedBy="kit" },account with { Kind="account-inferred" },
            account with { RelayPath=["a","b","c","d"] } })
            Check.That(!Delivered(Read(ordinary,invalid)),"do not repeat private, stale, future or cyclic evidence");
        var wall = Fixture(chain:false,barrier:true);
        wall.Validate();
        Check.That(!Delivered(Read(wall,account)),"a blocked listener cannot earn a report");
        var reluctant = start with { CharacterMemories=[account],
            SocialHistory=[new(0,"desk","rebuff","eli","kit","reaction") { Attitude=new(Trust:-4) }] };
        var masked = start with { CharacterMemories=[account],
            ExperienceHistory=[new(0,0,"desk","kit","eli","identity","alias","A stranger") { SubjectId="eli" }] };
        Check.That(!Delivered(Wait(ordinary,reluctant,3)) && !Delivered(Wait(ordinary,masked,3)),
            "unwillingness and an unrecognized sender stop a voluntary report");
        var support = Fixture(chain:false);
        var option = support.EventRules[0] with { Initiative=new(10)
            { Relay=new("kit") { Support=true },Alignment=new("kit","uma") } };
        support.EventRules[0] = option;
        support.EventRules.Add(option with { Id="r14",Delay=3 });
        support.Validate();
        var backed = Read(support,account);
        Check.That(backed.SocialHistory.Count(s => s.Kind == "relay") == 1 &&
            SocialDynamics.Attitude(backed,"kit","eli") is { Trust:1,Loyalty:1 } &&
            SocialDynamics.Attitude(backed,"wes","eli") == new SocialAttitude(),
            "explicit support strengthens the named relationship once, with no bystander allegiance");
        Check.Throws<BookValidationException>(Fixture(chain:false,format:BookEdition.AgencyFormat).Validate,
            "earlier editions cannot silently enable reports");
        foreach (var relay in new SocialRelay[] { new("eli"),new("kit") { MisunderstoodAs=Misheard },
            new("kit") { Expected="Unpublished clue." },new("kit") { Support=true } })
        {
            var bad = Fixture(chain:false);
            bad.EventRules[0] = bad.EventRules[0] with { Initiative=new(5) { Relay=relay } };
            Check.Throws<BookValidationException>(bad.Validate,"reject ungrounded reports and unsupported alliances");
        }
    }
}
