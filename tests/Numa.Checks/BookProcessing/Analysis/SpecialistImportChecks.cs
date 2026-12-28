using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;
using System.Text.Json;

namespace Numa.Checks;

internal static class SpecialistImportChecks
{
    private const string Primary="Lina appears to set a deliberate limit on Cora's questions.";
    private const string Alternative="The clerk may be handling a temporary rush of work.";
    private const string Reason="Lina limits the discussion at both meetings about the cargo.";
    private const string Tie="The observer acts cautiously before deciding to ask for help.";
    private const string Rival="A practical obstacle offers another reason to delay a question.";

    private static EditorialModels Models(Editor editor)=>new(editor,editor)
    {
        Specialist=new(editor,"independent-check",0.05m,0.01m)
    };

    internal static async Task<(ImportedBook Source,StudioDraft Draft,string Actor)> PrepareAsync(string folder)
    {
        var (source,draft,actor)=SpecialistPlayChecks.Create();
        var editor=new Editor();
        var result=await LiterarySpecialists.PrepareAsync(draft,source,[actor],Models(editor),folder,null,default);
        var study=result.Specialists;
        Check.That(study is {Version:2,Readings:4,Findings.Count:4,Recoveries:1,Disputes:2,Assignments.Count:4} &&
            study.Findings.Single(f=>f.Area=="relationships") is
                {EarlierOrder:10,Order:30,Tendency:"distance",Decision:"supported"} &&
            study.Findings.Single(f=>f.Area=="structure") is {Recovered:true,Tendency:null} &&
            study.Findings.Single(f=>f.Area=="psychology") is {Resolution:"alternative",Decision:"supported",Tendency:null} &&
            study.Findings.Single(f=>f.Area=="world") is {Resolution:"unresolved",Decision:"ambiguous",Tendency:null} &&
            editor is {Proposals:4,Recoveries:1,Reviews:4,Referees:2} && LiterarySpecialists.Valid(result,source),
            $"four specialists, a focused repair and two blind comparisons ({editor.Proposals}, {editor.Recoveries}, {editor.Reviews}, {editor.Referees})");
        return (source,result,actor);
    }

    internal static async Task RunAsync()
    {
        var temp=Directory.CreateTempSubdirectory("numa-specialist-check-");
        try
        {
            var (source,result,actor)=await PrepareAsync(temp.FullName);
            var baseline=SpecialistPlayChecks.Create().Draft;
            var imported=FullBookCompiler.CreateDraft(source,new("The landing","Writer","",[])) with
                { Literary=baseline.Literary };
            var roles=imported.Scenes.Select(s=>s.Viewpoint).Where(id=>id!=FullBookCompiler.BaselineId).Distinct().ToArray();
            var prepared=await LiterarySpecialists.PrepareAsync(imported,source,roles,Models(new Editor()),
                Path.Combine(temp.FullName,"imported"),null,default);
            var contact=prepared.Specialists?.Findings.SingleOrDefault(f=>f.Area=="relationships");
            Check.That(contact is {EarlierChapter:1,Chapter:3,Tendency:"distance"} &&
                imported.Cast.Single(c=>c.Id==contact.Viewpoint).Name=="Cora" &&
                imported.Cast.Single(c=>c.Id==contact.Participant).Name=="Lina" &&
                SpecialistPlay.Applied(EditionCompiler.Rehearse(prepared,source,roles),prepared,contact),
                "automatic discovery includes the returning speaker's route with a listener and an onward step");
            var study=result.Specialists!;
            var saved=JsonSerializer.Deserialize<StudioDraft>(JsonSerializer.Serialize(result,StudioWorkspace.Json),
                StudioWorkspace.Json)!;
            var idle=new Editor();
            var again=await LiterarySpecialists.PrepareAsync(baseline,source,[actor],Models(idle),temp.FullName,null,default);
            Check.That(again.Specialists?.Fingerprint==study.Fingerprint && idle.Calls==0 &&
                await LiterarySpecialists.PrepareAsync(saved,source,[actor],Models(idle),temp.FullName,null,default)==saved &&
                result.Routing is {Calls:2,ReservedUsd:0.02m} && LiterarySpecialists.Valid(saved,source),
                "the draft, the independent vote and its reservations round trip without a new dispatch");
            var edition=EditionCompiler.Rehearse(saved,source,[actor]);
            var content=JsonSerializer.Serialize(edition.Book);
            Check.That(!content.Contains(Primary) && !content.Contains(Rival) && !content.Contains(Reason) &&
                SpecialistPlay.Applied(edition,saved,study.Findings.Single(f=>f.Area=="relationships")),
                "only an independently rehearsed response can cross into the reading");

            var altered=result with {Specialists=study with {Findings=study.Findings.Select(f=>f with
                {Reason="This is no longer the reviewed reason."}).ToArray()}};
            var stale=source with {Chapters=source.Chapters.Select(c=>c.Number==3 ? c with
                {Paragraphs=[c.Paragraphs.Single() with { Text="Cora left the room alone." }]}:c).ToArray()};
            Check.That(!LiterarySpecialists.Valid(altered,source) && !LiterarySpecialists.Valid(result,stale) &&
                !LiterarySpecialists.Valid(saved,source with {Sha256="different"}),
                "withdraw stale evidence even when a source hash was reused");
            foreach (var mode in new[]{"refusal","decline","invented","different","mismatch","no-arbiter"})
            {
                var editor=new Editor(mode);
                var models=mode=="no-arbiter" ? new EditorialModels(editor,editor) : Models(editor);
                var draft=await LiterarySpecialists.PrepareAsync(baseline,source,[actor],models,
                    Path.Combine(temp.FullName,mode),null,default);
                var s=draft.Specialists!;
                Check.That(LiterarySpecialists.Valid(draft,source) && editor.Recoveries==0 && editor.Referees==0 &&
                    s.Findings.All(f=>f.Tendency==null) && mode switch
                    {
                        "refusal"=>s.Findings.Count==4 && s.Findings.All(f=>f.Decision=="withheld"),
                        "decline" or "invented"=>s.Findings.Count==0 && editor.Reviews==0,
                        "mismatch"=>s.Findings.All(f=>f.Decision=="ambiguous"),
                        "no-arbiter"=>s.Findings.All(f=>f.Resolution=="unresolved"),
                        _=>s.Findings.Count==4
                    },"withheld, declined, disputed and mismatched evidence cannot delegate a reply: "+mode);
            }
            await Check.ThrowsAsync<OperationCanceledException>(()=>LiterarySpecialists.PrepareAsync(
                baseline,source,[actor],Models(idle),temp.FullName,null,new(true)),"cancel before the cached review");
            await ExtendedAsync(temp.FullName,source);
            Console.WriteLine("Passed compact and extended specialist readings, source requests, first person, blind disagreements, vetoes and recovery.");
        }
        finally {temp.Delete(true);}
    }

    private static async Task ExtendedAsync(string folder,ImportedBook original)
    {
        static (ImportedBook Source,StudioDraft Draft) Import(IEnumerable<string> lines)
        {
            var chapters=lines.Select((line,i)=>new ImportedChapter(i+1,$"Day {i+1}",
                [new($"day-{i}",i+1,i+1,line)])).ToArray();
            var source=new ImportedBook("visits.md",ManuscriptCast.Hash(chapters),chapters.Length,chapters,[]);
            var draft=FullBookCompiler.CreateDraft(source,new("The landing","Writer","",[]));
            int count=StudioSource.Windows(source).Count();
            return (source,draft with { Literary=new(1,source.Sha256,count,count,
                chapters.Sum(c=>c.Paragraphs.Single().Text.Length),[]){ EmptyWindows=count } });
        }

        var lines=original.Chapters.Select(c=>c.Paragraphs.Single().Text).ToArray();
        var (source,draft)=Import(lines.Concat(Enumerable.Range(5,6).Select(i=>$"{lines[1][..^1]} at {i}.")));
        var roles=draft.Scenes.Select(s=>s.Viewpoint).Distinct().ToArray();
        Check.That(!LiterarySpecialists.NamesCited("The alderman waved.","A white flag rose.",
                "The signal came from Port Marlin.") &&
            LiterarySpecialists.NamesCited("At Port Marlin, the alderman waved.","A white flag rose.",
                "The signal came from Port Marlin."),"A name elsewhere in the scene cannot replace the selected evidence.");
        var editor=new Editor("request");
        var directory=Path.Combine(folder,"requested");
        var result=await LiterarySpecialists.PrepareAsync(draft,source,roles,Models(editor),directory,null,default);
        var study=result.Specialists!;
        Check.That(study is {Version:2,Readings:8,Assignments.Count:8} &&
            study.Assignments.Select(a=>a.Area).SequenceEqual(LiterarySpecialists.Areas.Select(area=>area.Id)) &&
            study.Assignments.Count(a=>a.Outcome=="limit")==6 &&
            study.Assignments[0] is {Area:"relationships",Request:"between",Context.Chapter:2,Outcome:"reviewed"} &&
            study.Findings.All(f=>f is {Supplemented:true,Tendency:null,CanGuidePlay:false}) &&
            editor.Proposals<=10 && editor.Reviews<=2 && editor.Recoveries==0 && LiterarySpecialists.Valid(result,source),
            "eight disciplines share two extra evidence searches and supplemented readings remain private");
        var replay=await LiterarySpecialists.PrepareAsync(draft,source,roles,StudioModelCalls.CacheOnly,directory,null,default);
        Check.That(replay.Specialists?.Fingerprint==study.Fingerprint,"requests and the third citation survive offline replay");
        var stale=source with {Chapters=source.Chapters.Select(c=>c.Number==2 ? c with
            { Paragraphs=[c.Paragraphs.Single() with { Text=lines[3] }] } : c).ToArray()};
        Check.That(!LiterarySpecialists.Valid(result,stale),"changed additional evidence invalidates the reassessment");

        var (port,pair)=Import(lines);
        var silent=pair with { Scenes=pair.Scenes.Select(s=>s with {Participants=[],Present=[]}).ToList() };
        var social=await LiterarySpecialists.PrepareAsync(silent,port,[],Models(new("private")),
            Path.Combine(folder,"source-only"),null,default);
        Check.That(social.Specialists?.Findings.SingleOrDefault(f=>f.Area=="relationships") is
            {SourceOnly:true,CanGuidePlay:false,Tendency:null,Participant:not null} &&
            LiterarySpecialists.Valid(social,port) && SpecialistPlay.Index(social,port)==null,
            "a pair without a conversation can receive a private review but cannot gain speech");

        var (narration,book)=Import(lines.Select(line=>line.Replace("Cora","I",StringComparison.Ordinal)));
        var passive=book with { Cast=book.Cast.Where(p=>p.Id==FullBookCompiler.BaselineId).ToList(),
            Scenes=book.Scenes.Where(s=>s.Viewpoint==FullBookCompiler.BaselineId).ToList() };
        var firstPerson=await LiterarySpecialists.PrepareAsync(passive,narration,[],Models(new("different")),
            Path.Combine(folder,"narration"),null,default);
        Check.That(firstPerson.Specialists is {Findings.Count:>0} privateReadings &&
            privateReadings.Findings.All(f=>f.SourceOnly && !f.CanGuidePlay && f.Viewpoint==FullBookCompiler.BaselineId) &&
            LiterarySpecialists.Valid(firstPerson,narration) && SpecialistPlay.Index(firstPerson,narration)==null,
            "a first-person account supports private literary comparisons without creating a shared character");
        var (quoted,dialogue)=Import(lines.Select(line=>$"“{line}” said Lina."));
        var scan=LiteraryDirection.Scan(dialogue,quoted);
        Check.That(dialogue.Cast.All(p=>p.Name!="Cora") && scan.Targets.Any(t=>t.Name=="Lina") &&
            scan.Targets.All(t=>t.Name=="Lina"),
            "explicit attributions qualify, identities mentioned only inside the quote do not");
        var (addressed,exchange)=Import(["Cora spoke to Lina.", "Cora replied to Lina.", "Cora imagined she spoke to Glen."]);
        Check.That(exchange.Cast.All(p=>p.Name!="Glen") &&
            LiteraryDirection.Scan(exchange,addressed).Targets.Any(t=>t.Name=="Lina"),
            "direct addressees can recur without inheriting an imagined encounter");
    }

    private sealed class Editor(string mode="") : IStoryProvider
    {
        public bool Enabled=>true;
        public int Proposals,Reviews,Referees,Recoveries;
        public int Calls=>Proposals+Reviews+Referees+Recoveries;
        private static Task<JsonElement?> Reply(object value)=>Task.FromResult<JsonElement?>(
            JsonSerializer.SerializeToElement(value,JsonSerializerOptions.Web));

        public Task<JsonElement?> AskStructuredAsync(StoryTask task,string prompt,object input,JsonElement schema,
            int maxTokens,CancellationToken token=default)
        {
            if (task==StoryTask.Prose)
            {
                var data=JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
                var fields=schema.GetProperty("properties");
                var finding=fields.GetProperty("finding").GetProperty("anyOf")[0].GetProperty("properties");
                foreach (var side in new[]{"earlier","later"})
                {
                    int count=data.GetProperty(side).GetProperty("phrases").GetArrayLength();
                    Check.That(finding.GetProperty(side).GetProperty("enum").EnumerateArray()
                        .Select(e=>e.GetInt32()).SequenceEqual(Enumerable.Range(1,count)),
                        "the decoder menu exposes only supplied phrase numbers");
                }
                if (prompt.StartsWith("NUMA_SPECIALIST_RECOVERY",StringComparison.Ordinal) ||
                    data.GetProperty("additional").ValueKind!=JsonValueKind.Null)
                    Check.That(fields.GetProperty("request").GetProperty("type").GetString()=="null" &&
                        finding.GetProperty("tendency").GetProperty("enum")[0].GetString()=="none",
                        "reassessments and recoveries cannot request more work or influence gameplay");
            }
            return AskAsync(task,prompt,input,maxTokens,token);
        }

        public Task<JsonElement?> AskAsync(StoryTask task,string prompt,object input,int maxTokens,CancellationToken token=default)
        {
            token.ThrowIfCancellationRequested();
            var data=JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
            var pair=data.TryGetProperty("input",out var inner) ? inner : data;
            var area=pair.GetProperty("area").GetString();
            Check.That(maxTokens<=640 && !data.GetRawText().Contains("clerk-l") &&
                !data.GetRawText().Contains("quay-") && pair.GetProperty("earlier").GetProperty("phrases").GetArrayLength()>0,
                "the local review uses numbered passages without private identifiers");

            var inclination=area=="relationships" && mode is not ("request" or "private") ? "distance" : "none";
            if (prompt.StartsWith("NUMA_SPECIALIST_ARBITRATION",StringComparison.Ordinal))
            {
                Referees++;
                Check.That(!data.TryGetProperty("proposal",out _) && !data.GetRawText().Contains("decision") &&
                    !data.GetRawText().Contains("tendency"),"the third reader sees no prior vote or behavioral recommendation");
                Check.That(area!="world" || prompt.Contains("physical world",StringComparison.Ordinal),
                    "the blind reviewer judges the same discipline");
                int choice=area=="world" ? 0 : data.GetProperty("first").GetString()==Rival ? 1 : 2;
                return Reply(new { choice,earlier=1,later=1,reason="The competing reading better accounts for the time between the two passages." });
            }
            if (prompt.StartsWith("NUMA_SPECIALIST_REVIEW",StringComparison.Ordinal))
            {
                Reviews++;
                var decision=mode switch
                {
                    "refusal"=>"withheld","no-arbiter"=>"ambiguous","mismatch" or "different"=>"primary",
                    _=>area switch { "psychology"=>"alternative","world"=>"ambiguous",_=>"primary" }
                };
                return Reply(new {decision,earlier=mode=="mismatch"?99:1,later=1,
                    tendency=mode=="different"?"none":inclination,reason=Reason});
            }
            if (prompt.StartsWith("NUMA_SPECIALIST_RECOVERY",StringComparison.Ordinal)) Recoveries++;
            else
            {
                Proposals++;
                if (mode=="request" && pair.GetProperty("additional").ValueKind==JsonValueKind.Null)
                    return Reply(new { finding=(object?)null,request="between" });
                if (mode=="decline") return Reply(new { finding=(object?)null });
                if (mode=="" && area=="structure") return Reply(new { invalid=true });
            }
            return Reply(new { finding=new {earlier=1,later=1,
                interpretation=mode=="invented" ? "The clerk refuses 748 requests." : area=="relationships" ? Primary : Tie,
                alternative=area=="relationships" ? Alternative : Rival,
                tendency=inclination }});
        }
    }
}
