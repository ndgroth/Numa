using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;
using Numa.BookStudio;
using Numa.BookStudio.Pages;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ActionHearingChecks
{
    private const string Choice="Pass the fenrel";
    private const string Nod="Nod to Toma";
    private const string Act="Open the rear gate";
    private const string Ask="Check the signal";
    private const string Sight="Vera raises a token.";
    private const string Code="Wylthorn turns at dusk.";
    private const string Reply="The rear latch works.";
    private const string Line="“"+Code+"”";
    private const string Answer="“"+Reply+"”";
    private const string Advice="Use the west entrance.";
    private const string Passage="Vera waits beside Bea. Toma watches her. Oren stands behind glass. "+
        "Mila waits outside. Ness stays by the gate. Rill listens from the bench.";
    private const string Outcome=Sight+" Vera whispers, "+Line+" Bea says, "+Answer;

    internal static async Task RunAsync()
    {
        var source=new ImportedBook("Crossing.md",new string('c',64),1,
            [new(1,"Gate",[new("opening",1,1,Passage)])],[]);
        var anchor=new StudioEvidence("opening",Passage);
        string[] names=["Vera","Bea","Toma","Oren","Mila","Ness","Rill"];
        var cast=names.Select(n=>new CastProfile(n.ToLowerInvariant(),n,[],"A traveller.","","",[anchor])).ToList();
        var participants=cast.Skip(1).Select(c=>new SceneParticipant(c.Id,true,null,[anchor])
            { HearsSpeech=c.Id!="toma",CanConverse=true }).ToList();
        static SceneChoice Local(string title,string outcome)=>new(title,outcome,"",null,null,"","") { Local=true };
        CitedWorldRule<AttentionRule> Listener(string actor,string evidence,string? barrier=null,string distance="close") =>
            new(new(actor,evidence) { SpeakerId="vera",Barrier=barrier,Distance=distance },"source",new("opening",evidence));
        var scene=new AdaptedScene(1,1,"vera","Gate","Wharf",Passage,participants.Select(p=>p.PersonId).ToList(),
            [],[anchor],[],[Local(Choice,Outcome),Local(Nod,"Vera nods."),Local(Act,"Vera lifts the latch."),
                Local(Ask,"Vera waits for a signal."),new("Leave the gate","Vera leaves.","",null,null,"","")])
        {
            Participants=participants,
            World=new()
            {
                Reality=new(new()
                {
                    Impressions=[new("focus","toma","clue","The nod calls for attention.") { ActionId=Nod,Sense="sight" },
                        new("saw","oren","clue",Sight) { ActionId=Choice,Sense="sight" },
                        new("heard","oren","clue",Code) { ActionId=Choice,Sense="hearing" }],
                    Identities=[new("bea","vera","The ferrier","uncertain")]
                },"inferred",anchor),
                Social=new()
                {
                    Attention=[Listener("bea","beside Bea"),Listener("toma","Toma watches her"),
                        Listener("oren","behind glass","glass"),Listener("mila","Mila waits outside",distance:"near")],
                    Conversations=[new(new("advice","west entrance",[new("toma","vera","say",Advice)])
                        { ActionId=Ask,Believes=new("toma","turn",Code) },"inferred",anchor)]
                }
            }
        };
        AdaptedScene Edit(AdaptedScene current,string mode,string quote,string? person,string? evidence,
            params (string Key,string Value)[] extra)
        {
            var form=new Dictionary<string,StringValues>
            {
                ["hearing.mode"]=mode,["hearing.choice"]="0",["hearing.person"]=person,
                ["hearing.quotation"]=quote,["hearing.evidence"]=evidence
            };
            foreach (var (key,value) in extra) form["hearing."+key]=value;
            return HearingEdit.Apply(current,cast,new FormCollection(form));
        }
        scene=Edit(scene,"line",Line,"bea","beside Bea",("speaker","vera"),("delivery","whisper"),
            ("topic","turn"),("sight",Sight));
        scene=Edit(scene,"line",Answer,"vera","Vera waits beside Bea.",("speaker","bea"),("topic","latch"));
        scene=Edit(scene,"other",Line,"toma","Toma watches her",("listenAfter","focus"));
        scene=Edit(scene,"other",Line,"oren","behind glass");
        scene=Edit(scene,"other",Line,"mila","Mila waits outside",("fragment","at dusk"));
        scene=Edit(scene,"gate",Answer,null,null,("choice","2"),("topic","latch"));
        scene.Choices[0]=scene.Choices[0] with
        {
            Motives=[
                new("oren","signal",Code,[new("warning",2),new("routine",-1)]),
                new("toma","signal",Code,[new("warning",2),new("routine",-1)]),
                new("mila","signal",Code,[new("warning",2),new("routine",-1)]),
                new("oren","token",Sight,[new("authority",2),new("habit",-1)])]
        };
        var draft=new StudioDraft(new("Today","Wharf",["A crossing."],[],[anchor]),cast,[scene]);
        var issues=EditionCompiler.Check(draft,source,["vera"]);
        Check.That(issues.Count==0,string.Join(" ",issues));
        var saved=await ParticipationChecks.EditPrivateSceneAsync(draft,source,0,new()
        {
            ["hearing.mode"]="other",["hearing.choice"]="0",["hearing.quotation"]=Line,
            ["hearing.person"]="rill",["hearing.evidence"]="Rill listens from the bench",["hearing.fragment"]="Wylthorn"
        });
        Check.That(saved.Form.Contains("hearing.quotation") && saved.Reopened.Contains("Rill listens from the bench") &&
            saved.Book.Scenes.SelectMany(s=>s.Actions).Single(a=>a.Hearing!=null).Hearing!.Lines
                .Single(l=>l.Quote==Line).Overhearers.Any(h=>h.PersonId=="rill" && h.Fragment=="Wylthorn"),
            "the normal Studio form saves a cited overhearer and validates the locally compiled outcome");
        var package=EditionCompiler.Rehearse(draft,source,["vera"]);
        var book=package.Book;
        var start=package.StartReading(book.Scenarios.Single().Id);
        Reading Take(Reading s,string choice)=>EditionPlaytest.Restore(StoryEngine.Apply(book,s,
            StoryEngine.ResolveCustom(book,s,choice) ?? throw new InvalidOperationException(choice)));
        var ordinary=Take(start,Choice);
        var focused=Take(Take(start,Nod),Choice);
        var turn=focused.Turns[^1];
        bool Knows(Reading s,string actor)=>KnowledgeHistory.Matches(s,actor,new("turn","current",Code));
        var receipts=focused.CharacterMemories.Where(m=>m.TriggerActionId==turn.ActionId).ToList();
        Check.That(book.FormatVersion==BookEdition.PerceptionFormat && turn.Speech is
                [{CharacterId:"vera",Delivery:"whisper"},{CharacterId:"bea"}] &&
            receipts.Any(m=>m is {CharacterId:"bea",SubjectId:"vera",SubjectName:"The ferrier",Kind:"heard-from",Item:Code}) &&
            !receipts.Any(m=>m.CharacterId=="bea" && m.Item.Contains("Vera")) &&
            receipts.Any(m=>m is {CharacterId:"vera",SubjectId:"bea",Kind:"heard-from",Item:Reply}) &&
            receipts.Any(m=>m is {CharacterId:"oren",Kind:"witnessed-action",Item:Sight}) &&
            receipts.Any(m=>m is {CharacterId:"mila",Kind:"speech-fragment",Item:"at dusk"}) &&
            !receipts.Any(m=>m.CharacterId is "oren" or "mila" or "ness" or "rill" && m.Item is Code or Reply) &&
            focused.ExperienceHistory.Any(e=>e.Key=="saw") && !focused.ExperienceHistory.Any(e=>e.Key=="heard") &&
            !Knows(focused,"oren") && !Knows(focused,"mila") && Knows(focused,"bea"),
            "each speaker, viewer, intended recipient, fragment and bystander has independent evidence");
        Check.That(!ordinary.SocialHistory.Any(s=>s.Kind=="motive" && s.Key=="signal") &&
            focused.SocialHistory.Single(s=>s.Kind=="motive" && s.Key=="signal").ActorId=="toma" &&
            focused.SocialHistory.Single(s=>s.Kind=="motive" && s.Key=="token").ActorId=="oren",
            "a motive tied to exact words needs the line, while a visible gesture can support another interpretation");
        Check.That(!Knows(ordinary,"toma") && Knows(focused,"toma") &&
            StoryEngine.ResolveCustom(book,start,Act)==null && StoryEngine.ResolveCustom(book,focused,Act)!=null &&
            SocialDynamics.Transcript(Take(ordinary,Ask))==null &&
            SocialDynamics.Transcript(Take(focused,Ask))?.Detail?.Contains(Advice)==true &&
            !focused.SocialHistory.Any(s=>s.Kind is "reported-to" or "asserted" && s.SubjectId=="toma") &&
            focused.CharacterMemories.Any(m=>m.CharacterId=="bea" && m.Topic=="turn" && !m.InCompany),
            "only actual hearing supports a later choice or an independent reply without exposing a hidden listener");
        Check.Throws<InvalidDataException>(()=>Edit(scene,"other",Line,"mila","Mila waits outside",("fragment","at dawn")),
            "a fragment must be a strict part of this line");
        Check.Throws<InvalidDataException>(()=>Edit(scene,"sight",Line,null,null,("sight",Code)),
            "a claim cannot become a visual receipt");
        Check.Throws<InvalidDataException>(()=>Edit(scene,"line",Line,"vera","beside Bea",("speaker","bea")),
            "an explicit speaker cannot be reassigned");
        Boundaries();
        await ReaderAsync(book);
        Console.WriteLine("Passed Studio hearing, mixed sight and speech, masked attribution, fragments, attention and retained reports.");
    }

    private static void Boundaries()
    {
        const string evidence="Bea is at the door with Sol. Vera stands by the window.";
        const string quote="«Pola varré.»";
        static BookEdition Edition(string? barrier=null,int format=BookEdition.PerceptionFormat)
        {
            var line=new ActionLine("bea",quote,new("vera","by the window"))
            {
                Topic="crossing",Language="Rian",Delivery="shout",
                Overhearers=[new("sol","with Sol"),new("ren","the door")]
            };
            var hearing=new ActionHearing([line]);
            var channel=new CommunicationProfile { Speaks=["Rian"] };
            return new()
            {
                Id="hall",Edition="1.0",FormatVersion=format,Author="Writer",Description="A signal.",Title="Quay",
                Cover="cover.png",StartScene="room",NarrativeStyle=new() { Tense="Present",Perspective="Third person",Tone="Quiet" },
                IncidentalPolicy=new(),
                Scenes=[new()
                {
                    Id="room",Title="The quay",ViewpointId="vera",ViewpointName="Vera",Location="Landing",Passage=evidence,
                    Communication=new() { ["bea"]=channel,["vera"]=channel,["ren"]=channel,
                        ["sol"]=new() { Speaks=["Lume"] } },
                    People=[new() { Id="bea",Name="Bea" },new() { Id="sol",Name="Sol",HearsSpeech=true },
                        new() { Id="ren",Name="Ren",HearsSpeech=true }],
                    World=new()
                    {
                        Social=new() { Attention=[new("vera",evidence) { SpeakerId="bea",Barrier=barrier }] },
                        Reality=new()
                        {
                            Encounters=[new("entrance","ren","enter","Ren comes inside.") { ActionId="call" },
                                new("exit","bea","exit","Bea goes outside.") { ActionId="leave" }]
                        }
                    },
                    Actions=[new() { Id="voice",Label="Catch the words",Passage=quote,Speech=hearing.Bind(quote),
                            Hearing=hearing,Audible=true },
                        new() { Id="call",Label="Ring the chime",Passage="Vera rings the chime." },
                        new() { Id="leave",Label="Dismiss Bea",Passage="Vera points to the gate." },
                        new() { Id="wait",Label="Wait",Passage="Vera sits down." }]
                }]
            };
        }
        var book=Edition("door");
        var start=StoryEngine.Start(book);
        Reading ActHere(Reading state,string id)=>EditionPlaytest.Restore(StoryEngine.Apply(book,state,id));
        var spoken=ActHere(start,"voice");
        var joined=ActHere(ActHere(start,"call"),"voice");
        var gone=ActHere(start,"leave");
        var wall=Edition("wall");
        var blocked=StoryEngine.Start(wall);
        Check.That(!spoken.CharacterMemories.Any(m=>m.CharacterId=="ren") &&
            spoken.CharacterMemories.Any(m=>m is { CharacterId:"sol",Kind:"unfamiliar-speech",Item:"" }) &&
            !spoken.CharacterMemories.Any(m=>m.CharacterId=="sol" && m.Item.Contains("Pola")) &&
            joined.CharacterMemories.Any(m=>m is { CharacterId:"ren",Kind:"overheard-speech",Item:"Pola varré." }) &&
            StoryEngine.ResolveCustom(book,gone,"Catch the words")==null &&
            StoryEngine.ResolveCustom(wall,blocked,"Catch the words")==null &&
            StoryEngine.Suggest(wall,blocked).All(c=>c.Id!="voice"),
            "a shout carries through the door, an absent observer receives nothing and a language barrier preserves no words");
        Check.Throws<InvalidOperationException>(()=>StoryEngine.Apply(wall,blocked,"voice"),"a wall blocks the quoted outcome");
        Check.Throws<BookValidationException>(Edition(format:BookEdition.SubtextFormat).Validate,"spoken audiences require format 54");
    }

    private static async Task ReaderAsync(BookEdition book)
    {
        var temp=Directory.CreateTempSubdirectory("numa-action-hearing-");
        try
        {
            var catalog=await SocialDynamicsChecks.CouncilCatalogAsync(temp.FullName,book);
            using var provider=new ProviderStub();
            using var http=new HttpClient(provider);
            var (writer,menus)=ProviderStub.Services(http,false);
            var reader=new ReaderLibrary(catalog,new MemoryStore(),new TestIdentity("walker"),writer,menus);
            var start=await reader.StartAsync(book.Id,book.Scenarios.Single().Id);
            Task<ReadingView> Type(ReadingView v,string label)=>reader.CustomAsync(v.Id,v.Revision,label,v.SubmissionId);
            var listened=await Type(await Type(start,Nod),Choice);
            var restored=await reader.GetAsync(listened.Id);
            var fork=await reader.ForkAsync(restored.Id,0);
            var after=await Type(restored,Ask);
            var skipped=await Type(await Type(fork,Choice),Ask);
            Check.That(after.Paragraphs.Any(p=>p.Contains(Advice)) && !skipped.Paragraphs.Any(p=>p.Contains(Advice)) &&
                provider.Calls==0,"a saved hearing and a skipped preparation give different replies offline");
        }
        finally { temp.Delete(true); }
    }
}
