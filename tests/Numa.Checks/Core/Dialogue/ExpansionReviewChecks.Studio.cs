using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;
using Numa.BookStudio;
using Numa.BookStudio.Pages;
using Numa.Core;

namespace Numa.Checks;

internal static partial class ExpansionReviewChecks
{
    internal static async Task FindAsync(string edition,string reference,bool extended=false)
    {
        var book=new Numa.Web.Services.BookCatalog(Path.GetFullPath(edition)).Latest.Single();
        Check.That(book.AudienceAge>=18,"select an adult edition");
        var sites=ExpansionAssessment.Inspect(book.Book,null,default);
        var start=System.Diagnostics.Stopwatch.StartNew();
        var report=await ExpansionSearch.FindAsync(sites,Path.GetFullPath(reference),null,default,extended);
        Check.That(report.Examined<=(extended ? ExpansionSearch.ExtendedLimit : ExpansionSearch.Limit) && report.Leads.Count<=12 &&
            report.Leads.All(t=>t.Site.Scene.Expansion==null && t.Site.Scene.Passage.Contains(t.Passage,StringComparison.Ordinal)),
            "similarity only nominates existing text");
        Console.WriteLine($"{book.Book.Title} · {report.Examined}/{report.Considered} excerpts · {report.Leads.Count} leads · {report.Leads.Count(l=>l.NeedsBoundaryReview)} with power or boundary questions · {start.Elapsed.TotalSeconds:F2}s");
        foreach (var lead in report.Leads) Console.WriteLine($"Ch. {lead.Site.Scene.Chapter} · {lead.Site.Scene.ViewpointName} · {lead.Site.Status}");
        if (extended)
        {
            string[] passages=[Opening,
                "Em said, “Is the visiting hour over?” Robin replied, “Yes, the nurse has the schedule.” They waited for the next appointment.",
                "Jules asked, “Will you stay the night?” Lia said, “No, please leave.” She stepped away from the closed door.",
                "Mira replied, “I am fond of that coat.” Anne said, “It is my favourite.” They folded the coat and put it away."];
            var examples=passages.Select((p,i)=>new ExpansionSite(new Scene {Id=$"sample-{i}",Passage=p,Chapter=i+1},
                null,ExpansionStatus.Unmarked,"",null)).ToArray();
            var fixtures=await ExpansionSearch.FindAsync(examples,Path.GetFullPath(reference),null,default);
            Console.WriteLine($"Independent control leads · {string.Join(", ",fixtures.Leads.Select(c=>c.Site.Scene.Chapter))}");
            Check.That(fixtures.Leads.All(t=>t.Site.Scene.Expansion==null),"discovery cannot grant approval");
            var root=Directory.CreateTempSubdirectory("numa-expansion-studio-");
            try
            {
                var files=new[]{"references.json","authoring/cast.json","authoring/cast-relationships.json",
                    "authoring/cast-identity-review.json"}.Where(n=>File.Exists(Path.Combine(edition,n)))
                    .ToDictionary(n=>n,n=>File.ReadAllBytes(Path.Combine(edition,n)));
                await using var host=new StudioReviewHost(root,title:book.Book.Id,expansionReference:reference,
                    editorial:new BookReviewChecks.StoredEditorial(files));
                host.LoadTitle(CatalogStorageChecks.ReadPackages(edition,new Numa.Web.Services.BookCatalog(edition)));
                var url=$"/manuscripts/{book.Book.Id}/review";
                var html=await host.GetAsync(url+"?tab=themes");
                var token=System.Text.RegularExpressions.Regex.Match(html,"name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;
                var cookie=string.Join("; ",host.Headers.SetCookie.Select(header=>header!.Split(';')[0]));
                Check.That(token.Length>0 && html.Contains("Find passages for review"),"Studio can request a private search");
                var chapter=report.Leads.FirstOrDefault()?.Site.Scene.Chapter ?? sites.First().Scene.Chapter;
                async Task<string> Search(string digest,int status)
                {
                    using var form=new FormUrlEncodedContent(new Dictionary<string,string> {
                        ["__RequestVerificationToken"]=token,["digest"]=digest,["searchChapter"]=chapter.ToString()});
                    return await host.SendAsync(url+"?handler=FindExpansions",status,form,cookie);
                }
                await Search("stale",400);
                var searched=await Search(book.Digest,200);
                Check.That(searched.Contains("Examined ") && searched.Contains(" excerpts"),"a chapter query returns its coverage");
                Console.WriteLine("Passed private Studio search, source digest check and live chapter query.");
            }
            finally {root.Delete(true);}
        }
    }

    internal static void Audit(string path)
    {
        var package=StoryPackage.Load(Path.GetFullPath(path));
        var book=package.Book;
        var sites=ExpansionAssessment.Inspect(book,null,default);
        var probe=new AgencyPlaytest(package).ProbeExpansions(sites,default);
        Console.WriteLine($"{book.Title} {book.Edition} · format {book.FormatVersion} · "+
            $"{sites.Count(s=>s.Action==null)} character openings and {sites.Count(s=>s.Action!=null)} participation decisions.");
        foreach (var category in Enum.GetValues<ExpansionStatus>())
            Console.WriteLine($"{category} · {sites.Count(s=>s.Status==category)}");
        foreach (var site in sites.Where(s=>s.Status is ExpansionStatus.Candidate or ExpansionStatus.Incomplete).Take(12))
            Console.WriteLine($"Ch. {site.Scene.Chapter} · {site.Scene.ViewpointName} · {site.Reason}");
        Console.WriteLine($"Visited {probe.Visited} sampled sites from real openings, {probe.Replayed} identical opening checks after restore, {probe.Eligible} eligible expansions.");
        Check.That(probe.Visited>0 && probe.Visited==probe.Replayed &&
            (book.HasExpansions || probe.Eligible==0),"a scan cannot turn evidence gaps into permissions");
    }

    internal static void Run()
    {
        var fixture=Fixture();
        var state=StoryEngine.Start(fixture.Book);
        var room=fixture.Scene(state.SceneId);
        Check.That(ExpansionSearch.ConversationWindows(Opening).Single()==Opening &&
            !ExpansionSearch.ConversationWindows(First+" "+Cue).Any() &&
            !ExpansionSearch.ConversationWindows(First+" "+Second).Any(),
            "a local search excerpt needs two different complete statements followed by narrative space");
        Check.That(fixture.Book.HasExpansions && fixture.AudienceAge>=18 &&
            ExpansionRules.ForScene(fixture.Book,room,state)?.Cue==Cue,"age confirmation follows the approved opening");
        var hidden=state with {ExperienceHistory=[new(0,0,room.Id,"lia","person","identity","hidden","Stranger")
            {SubjectId="jules"}]};
        Check.That(ExpansionRules.ForScene(fixture.Book,room,hidden)==null &&
            ExpansionRules.ForScene(fixture.Book,room,state with { Edition="other" })==null,
            "identity and edition must still match");
        var pressure=state with { Revision=1,Turns=[new() {Revision=1,SceneId=room.Id,FromSceneId="earlier",
            Participation=new("lia",new("jules","quiet room","before dusk"),"pressured",null,null,null)}] };
        Check.That(ExpansionRules.ForScene(fixture.Book,room,pressure)==null,"prior pressure cannot grant expansion");
        var aged=JsonSerializer.SerializeToNode(fixture.Book,JsonSerializerOptions.Web)!.AsObject();
        aged["calendar"]=JsonSerializer.SerializeToNode(new StoryCalendar { FirstYear=2040,
            Ages=[new("lia",2025,1,room.Id,Cue)] },JsonSerializerOptions.Web);
        var conflicting=aged.Deserialize<BookEdition>(JsonSerializerOptions.Web)!;
        var young=StoryEngine.Start(conflicting);
        Check.That(ExpansionRules.ForScene(conflicting,conflicting.FindScene(young.SceneId)!,young)==null,
            "a known age below 18 overrides the approval flag");
        void Reject(Action<JsonObject,JsonObject> edit)
        {
            var raw=JsonSerializer.SerializeToNode(fixture.Book,JsonSerializerOptions.Web)!.AsObject();
            var scene=raw["scenes"]![0]!.AsObject();
            edit(raw,scene);
            Check.Throws<BookValidationException>(()=>StoryPackage.Load(JsonSerializer.SerializeToUtf8Bytes(raw),
                """{"entries":[]}"""u8.ToArray()),"malformed or unsupported approvals fail package validation");
        }
        Reject((book,_)=>book["formatVersion"]=BookEdition.MotiveFormat);
        Reject((_,s)=>s["expansion"]!["adultsVerified"]=false);
        Reject((_,s)=>s["expansion"]!["voluntaryVerified"]=false);
        Reject((_,s)=>s["expansion"]!["partnerEvidence"]=First);
        Reject((_,s)=>s["expansion"]!["cue"]=Second);
        Reject((_,s)=>s["passage"]=Opening+"\n\n"+Cue);
        Reject((_,s)=>s["speech"]![1]!["characterId"]="lia");
        Reject((_,s)=>s["direction"]=JsonSerializer.SerializeToNode(new SceneDirection(Cue,
            new Dictionary<string,string>{{"detail","authored only"}}),JsonSerializerOptions.Web));
        var source=new ImportedBook("evening.md",new string('a',64),1,
            [new(1,"Evening",[new("p",1,1,Opening)])],[]);
        var cite=new StudioEvidence("p",Cue);
        var first=new AdaptedScene(1,1,"lia","Evening","Room",Opening,["jules"],[],[cite],[],
            [new("Leave the room","Lia stepped out.","",null,null,"","")])
        {
            Participants=[new("jules",true,null,[cite]){HearsSpeech=true,CanConverse=true}],
            ContentNotice=new("A voluntary encounter"){SexualContent=2}
        };
        var draft=new StudioDraft(new("A summer","Beach",["Stay at the beach."],[],[cite]),
            [new("lia","Lia",[],"A visitor.","","",[cite]),new("jules","Jules",[],"A second visitor.","","",[cite])],[first]);
        var fields=new Dictionary<string,StringValues>
        {
            ["expansion.mode"]="approve",["expansion.target"]="0",["expansion.source"]="0",
            ["expansion.partner"]="jules",["expansion.cue"]=Cue,["expansion.first"]=First,["expansion.second"]=Second,
            ["expansion.adults"]="yes",["expansion.voluntary"]="yes",["expansion.reviewed"]="yes"
        };
        StudioDraft Review(StudioDraft input) => ExpansionEdit.Apply(input,source,0,new FormCollection(fields));
        var approved=Review(draft);
        var built=EditionCompiler.Rehearse(approved,source,["lia"]);
        var open=built.StartReading(built.Book.Scenarios.Single().Id);
        var scene=built.Book.FindScene(open.SceneId)!;
        Check.That(built.Book.FormatVersion==50 && ExpansionRules.ForScene(built.Book,scene,open)?.Cue==Cue &&
            !JsonSerializer.Serialize(built.Book).Contains(source.Sha256),"only verified visible words reach the edition");
        Check.Throws<InvalidDataException>(()=>EditionCompiler.Rehearse(approved,source with {Sha256=new string('b',64)},["lia"]),
            "a revised manuscript needs a new review");
        var changed=approved with {Scenes=[approved.Scenes[0] with {Passage=Opening+" A different sentence."}]};
        Check.Throws<InvalidDataException>(()=>EditionCompiler.Rehearse(changed,source,["lia"]),
            "unchanged individual anchors cannot authorize a different passage");
        fields["expansion.voluntary"]="no";
        Check.Throws<InvalidDataException>(()=>Review(approved),"voluntary status needs explicit editorial review");
        fields["expansion.mode"]="withdraw";
        var revoked=Review(approved);
        var prior=EditionCompiler.Rehearse(revoked,source,["lia"]).Book;
        Check.That(!prior.HasExpansions && prior.FormatVersion<50 &&
            ExpansionAssessment.Inspect(prior,revoked,default).Single().Status==ExpansionStatus.Candidate,
            "two attributed lines and a mature notice are only material for human review");
        var dashboard=new ThemeReview(null,revoked,source,prior,null,null);
        Check.That(dashboard.Entries(default).Any(e=>e.Kind=="Expansion review · Candidate" && e.Edit?.Index==0),
            "Studio routes the candidate to its exact working scene without making it playable");
        ParticipationChecks.ExpansionActions();
        Console.WriteLine("Passed reviewed adult openings, agreement stages, withdrawal, version pinning, identity, replay and blocked passages.");
    }
}

internal static partial class ParticipationChecks
{
    private static (ImportedBook Source,StudioDraft Draft,Dictionary<string,StringValues> Fields) StageDraft()
    {
        var (source,original)=Fixture();
        var draft=SequenceDraft(original,roles:true);
        var choices=draft.Scenes[0].Choices;
        var fields=new Dictionary<string,StringValues>
        {
            ["expansion.mode"]="approve",["expansion.target"]=(choices.FindIndex(c=>c.Label==First)+1).ToString(),
            ["expansion.source"]="0",["expansion.cue"]="They recorded the opening.",
            ["expansion.adults"]="yes",["expansion.voluntary"]="yes",["expansion.reviewed"]="yes"
        };
        return (source,draft,fields);
    }

    internal static void ExpansionActions()
    {
        var (source,draft,fields)=StageDraft();
        var choices=draft.Scenes[0].Choices;
        var approved=ExpansionEdit.Apply(draft,source,0,new FormCollection(fields));
        var edition=EditionCompiler.Rehearse(approved,source,["ina"]);
        var book=edition.Book;
        var state=edition.StartReading(book.Scenarios.Single().Id);
        var scene=book.FindScene(state.SceneId)!;
        var action=scene.Actions.Single(a=>a.Label==First);
        Reading Play(Reading from,string label)=>StoryEngine.Apply(book,from,StoryEngine.ResolveCustom(book,from,label)!);
        var agreed=Play(state,Negotiate);
        var step=Play(agreed,First);
        Check.That(ExpansionRules.ForAction(book,scene,agreed,action,step)==action.Expansion && action.Expansion!=null &&
            ExpansionRules.ForAction(book,scene,EditionPlaytest.Restore(agreed),action,EditionPlaytest.Restore(step))!=null,
            "only the resolved voluntary stage qualifies, including after reload");
        var stop=Play(agreed,Withdraw);
        Check.That(ExpansionRules.ForAction(book,scene,agreed,action,stop)==null &&
            ExpansionRules.ForAction(book,scene,state,action,step)==null &&
            ExpansionRules.ForAction(book,scene,agreed,action,step with
                {Turns=[agreed.Turns[0] with {Participation=null},step.Turns[1]]})==null &&
            ExpansionRules.ForAction(book,scene,agreed,action,step with
                {Turns=[agreed.Turns[0],step.Turns[1] with {Passage="Different outcome."}]})==null,
            "a skipped agreement, withdrawal or changed outcome cannot substitute for the agreed stage");
        fields["expansion.target"]=(choices.FindIndex(c=>c.Label==Ignored)+1).ToString();
        Check.Throws<InvalidDataException>(()=>ExpansionEdit.Apply(draft,source,0,new FormCollection(fields)),
            "an ignored refusal stays authored");
    }

    internal static async Task StageExpansionReaderAsync()
    {
        var (source,draft,fields)=StageDraft();
        var approved=ExpansionEdit.Apply(draft,source,0,new FormCollection(fields));
        var book=EditionCompiler.Rehearse(approved,source,["ina"]).Book;
        var temp=Directory.CreateTempSubdirectory("numa-stage-expansion-");
        try
        {
            var catalog=await SocialDynamicsChecks.CouncilCatalogAsync(temp.FullName,book);
            var store=new MemoryStore();
            var account=await store.BookOwnerAsync(ExpansionReaderChecks.Owner,book.Id);
            var credit=new Numa.Web.Services.AiCreditAccess(new ReadingGenerationChecks.Meter());
            var provider=new ExpansionReaderChecks.Pipeline(credit){Error="unsuitable"};
            var library=new Numa.Web.Services.ReaderLibrary(catalog,store,account,new(provider),new(provider,credit),credit);
            foreach(var decision in new[]{Withdraw,First})
            {
                var view=await library.StartAsync(book.Id,book.Scenarios.Single().Id);
                view=await library.SetGenerationAsync(view.Id,view.Revision,new(Numa.Web.Services.GenerationMode.FullyDynamic,32,68){Explicit=true});
                var agreed=await library.CustomAsync(view.Id,view.Revision,Negotiate,view.SubmissionId);
                Check.That(provider.Calls.Count==0 && !agreed.CanExpand,"an agreement does not generate an explicit paragraph");
                var result=await library.CustomAsync(view.Id,agreed.Revision,decision,agreed.SubmissionId);
                Check.That(result.ExplicitPassage==null && !result.CanExpand &&
                    (decision==Withdraw ? provider.Calls.Count==0 :
                        provider.Calls.Count==1 && provider.Calls[0].Task==Numa.Web.Services.StoryTask.Reasoning &&
                        result.Paragraphs.Any(p=>p.Contains("They recorded the opening."))),
                    "withdrawal is free and the suitability review can reject a nonsexual stage before writing");
            }
        }
        finally {temp.Delete(true);}
    }
}
