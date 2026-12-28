using Numa.BookStudio;
using Numa.Web.Services;
using System.Text.Json;
using Claim=Numa.BookStudio.EditorialEvidenceChecks.Claim;

namespace Numa.Checks;

internal static class IndexedEvidenceChecks
{
    private const string Loan="Dev did not sell the brass sextant.";
    private const string Terms="Jin borrowed it for one week.";
    private const string Return="Jin returned the sextant on Friday.";
    private const string Earlier=Loan+" "+Terms;
    private const string Later="A bell rang 2 times. "+Return;
    private const string WrongCount="Jin returned 2 sextants.";
    private const string Difference="A loan creates different obligations from a sale.";
    private const string Reason="Jin returned what he had borrowed.";
    private static readonly Claim Pair=new(1,"motif","The loan suggests trust.","The loan reflects necessity.",Earlier,Later,Reason);

    internal static async Task RunAsync()
    {
        CheckIndex();
        var temp=Directory.CreateTempSubdirectory("numa-indexed-check-");
        try
        {
            foreach (var mode in new[]{"empty-provider","malformed","direct","empty-list","oversized-list","overflow","refusal","oversized-refusal",
                "duplicate","wild-index","wrong-side","indexed-no","bad-difference","failed-index","unproven","failed-challenge"})
            {
                var folder=temp.CreateSubdirectory(mode).FullName;
                var reader=new Reader(mode);
                var critic=new StudioModelCalls(reader,folder);
                var claim=mode=="oversized-refusal" ? Long(1) : Pair;
                var found=await EditorialEvidenceChecks.VerifyAsync([claim],critic,default);
                var saved=await EditorialEvidenceChecks.VerifyAsync([claim],new(StudioModelCalls.CacheOnly,folder),default);
                var repeated=await EditorialEvidenceChecks.VerifyAsync([claim],critic,default);
                bool retry=mode is not ("direct" or "empty-list" or "oversized-list" or "overflow" or "refusal" or "oversized-refusal");
                Check.That(reader.Reads==1 && reader.Recoveries==(retry?1:0) &&
                    found.SequenceEqual(saved) && found.SequenceEqual(repeated),
                    $"one optional recovery respects a refusal, a valid empty result and saved checkpoints ({mode})");
                if (mode is "empty-provider" or "malformed" or "direct")
                    Check.That(found.GetValueOrDefault(1) is {Passed:true,EarlierWords:Loan,LaterWords:Return},
                        "a valid answer cites the actual sentence on each side");
                else if (mode=="unproven")
                    Check.That(found.GetValueOrDefault(1) is {Indexed:true,Passed:false,Grounded:false},
                        "an authentic quotation that fails independent corroboration cannot support a claim");
                else if (mode is "refusal" or "indexed-no")
                    Check.That(found.GetValueOrDefault(1) is {Passed:false,Ownership:false},
                        "an explicit negative assessment must survive reload");
                else Check.That(found.Count==0,"invalid or omitted evidence cannot be promoted ("+mode+")");
            }
            var mixed=new Reader("mixed");
            var result=await EditorialEvidenceChecks.VerifyAsync([Pair,Long(2),Pair with {Id=3}],
                new(mixed,temp.CreateSubdirectory("mixed").FullName),default);
            Check.That(mixed.Requested.SequenceEqual([2]) && result.Count==3 &&
                result[1].Passed && result[2].EarlierWords==Terms && !result[3].Passed,
                "only a malformed positive row can request recovery, preserving the approved and vetoed neighbours");

            var duplicates=new Reader("malformed-duplicates");
            var folderDuplicates=temp.CreateSubdirectory("malformed-duplicates").FullName;
            Claim[] group=[Pair,Pair with {Id=2},Pair with {Id=3}];
            var unique=await EditorialEvidenceChecks.VerifyAsync(group,new(duplicates,folderDuplicates),default);
            var reopened=await EditorialEvidenceChecks.VerifyAsync(group,new(StudioModelCalls.CacheOnly,folderDuplicates),default);
            Check.That(duplicates.Reads==1 && duplicates.Recoveries==0 && unique.Count==1 && unique[3].Passed &&
                unique.SequenceEqual(reopened),"a malformed refusal before or after an approval invalidates only its own id");

            var all=new Reader("empty-provider");
            var expensive=Enumerable.Range(1,18).Select(id=>Pair with {Id=id}).ToArray();
            var bounded=await EditorialEvidenceChecks.VerifyAsync(expensive,
                new(all,temp.CreateSubdirectory("bounded").FullName),default);
            Check.That(all.Reads==6 && all.Recoveries==3 && bounded.Count==9,"bulk recovery has a fixed call ceiling");
            await Check.ThrowsAsync<OperationCanceledException>(()=>EditorialEvidenceChecks.VerifyAsync([Pair],
                new(all,temp.FullName),new(true)),"editorial recovery must observe cancellation");
            await WholeAndCloseAsync(temp);
            Console.WriteLine("Passed indexed evidence recovery, local citations, refusals, bounded calls, cancellation and offline replay.");
        }
        finally { temp.Delete(true); }
    }

    private static void CheckIndex()
    {
        Check.That(PassageIndex.Phrases(Earlier).SequenceEqual([Loan,Terms]) &&
            PassageIndex.Phrases(Loan+" "+Loan).Count==0 && PassageIndex.Phrases("").Count==0,
            "a unique negative sentence stays intact and repeated wording supplies no anchor");
        var longClause=string.Join(' ',Enumerable.Range(0,83).Select(i=>$"Éclat-{i}"));
        var choices=PassageIndex.Phrases(longClause);
        Check.That(choices.Count is >1 and <=8 && choices.All(p=>p.Length is >=8 and <=120 &&
            longClause.Contains(p,StringComparison.Ordinal) && p.StartsWith("Éclat-",StringComparison.Ordinal) &&
            char.IsDigit(p[^1])) && PassageIndex.Phrases("Dev did not give "+longClause).Count==0,
            "retain original accents and whole words, never detach a long negative predicate");
        Check.That(PassageIndex.Phrases(string.Join(' ',Enumerable.Range(1,33).Select(i=>$"A bell sounded {i} times."))).Count==8,
            "sample a bounded set across a long passage");
    }

    private static Claim Long(int id)=>Pair with {Id=id, Earlier=Earlier+
        " Dev had carried the instrument in his coat on the outward journey."+
        " The sextant was the only one in the harbour with an ivory scale."};

    private static async Task WholeAndCloseAsync(DirectoryInfo temp)
    {
        var source=new ImportedBook("sextant.md","sextant",2,[
            new(1,"Loan",[new("loan",1,1,Earlier)]),new(2,"Return",[new("return",2,2,Later)])],[]);
        var original=new LiteraryReading(1,source.Sha256,2,2,Earlier.Length+Later.Length,[
            new(2,new("return",Later),"event","source","The return.",["Jin"],"Jin",1)]){ EmptyWindows=1 };
        var editor=new Reader("malformed");
        var whole=await WholeBookAnalysis.AssessAsync(source,original,editor,
            temp.CreateSubdirectory("whole").FullName,null,default);
        Check.That(whole.WholeBook is {Findings:[{Decision:"supported",Verification:{EarlierWords:Loan,LaterWords:Return}}]} &&
            WholeBookAnalysis.Valid(whole.WholeBook,source),"verified indices become ordinary grounded, reloadable findings");
        var insight=new ReadingInsight("subtext","inference","Jin gives the instrument back.","gesture",3,new("return",Later),null);
        var assessed=CloseReading.Apply(original,new(1,[insight],2,0,null));
        var after=await EditorialEvidenceChecks.CheckCloseAsync(original,assessed,editor,
            temp.CreateSubdirectory("close").FullName,default);
        Check.That(after.Assessment is {Version:2,Findings:[{Verification:{Indexed:true,EarlierWords:"",LaterWords:Return,Difference:""}}]} &&
            LiteraryAnalysis.Problems(after,source).Count==0,
            "a single-passage review has no earlier citation or competing reading");

        var unsupported=await WholeBookAnalysis.AssessAsync(source,original,new Reader("wrong-count"),
            temp.CreateSubdirectory("whole-count").FullName,null,default);
        var wrong=CloseReading.Apply(original,new(1,[insight with {Interpretation=WrongCount}],2,0,null));
        var withheld=await EditorialEvidenceChecks.CheckCloseAsync(original,wrong,editor,
            temp.CreateSubdirectory("close-count").FullName,default);
        Check.That(unsupported.WholeBook is {Findings:[{Decision:"withheld"}]} &&
            withheld.Assessment is {Findings.Count:0,RejectedFindings:1} &&
            withheld.Observations.Single().Importance==1 && unsupported.Observations.Single().Importance==1,
            "a bell count outside the selected words cannot prove the number of sextants");
        var review=whole.WholeBook!;
        var close=after.Assessment!;
        Check.That(!WholeBookAnalysis.Valid(review with {Findings=[review.Findings.Single() with {Alternative=WrongCount}]},source) &&
            LiteraryAnalysis.Problems(after with {Assessment=close with {
                Findings=[close.Findings.Single() with {Interpretation=WrongCount}]}},source).Count>0,
            "saved indexed readings and alternatives must cite the claimed numbers in their selected phrases");
    }

    private sealed class Reader(string mode):IStoryProvider
    {
        public bool Enabled=>true;
        internal int Reads,Recoveries;
        internal readonly List<int> Requested=[];

        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,
            CancellationToken cancellationToken=default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            static Task<JsonElement?> Reply(object value)=>Task.FromResult<JsonElement?>(
                JsonSerializer.SerializeToElement(value,JsonSerializerOptions.Web));
            var request=JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
            if (instruction.StartsWith("NUMA_WHOLE_BOOK",StringComparison.Ordinal))
            {
                var item=new WholeBookAnalysis.Proposal("motif",1,2,mode=="wrong-count" ? WrongCount : Pair.Interpretation,Pair.Alternative);
                return Reply(new {findings=request.GetProperty("categories")[0].GetString()=="theme" ? new[]{item}:[]});
            }
            if (instruction.StartsWith("NUMA_WHOLE_CRITIC",StringComparison.Ordinal))
                return Reply(new {verdicts=new[]{new WholeBookAnalysis.Verdict(1,"supported",Reason)}});
            if (instruction.StartsWith("NUMA_INDEXED_CHALLENGE",StringComparison.Ordinal))
            {
                if (mode=="failed-challenge") return Task.FromResult<JsonElement?>(null);
                var questions=request.GetProperty("questions").EnumerateArray().ToArray();
                Check.That(questions.All(q=>!q.TryGetProperty("justification",out _) &&
                    !q.TryGetProperty("grounded",out _) && q.GetProperty("later").GetString()==Return),
                    "the independent challenge receives only the selected evidence and competing claims");
                return Reply(new {results=questions.Select(q=>new {id=q.GetProperty("id").GetInt32(),
                    supported=mode!="unproven",reason=Reason}).ToArray()});
            }
            var claims=request.GetProperty("claims").EnumerateArray().ToArray();
            if (instruction.StartsWith("NUMA_TEXTUAL_EVIDENCE.",StringComparison.Ordinal))
            {
                Reads++;
                if (mode=="empty-list") return Reply(new {checks=Array.Empty<object>()});
                if (mode=="oversized-list") return Reply(new {checks=Enumerable.Repeat(new {id=1,check=
                    new EditorialEvidence(Loan,Return,Difference,true,true,false,true,true,true,true,Reason)},7)});
                if (mode=="overflow")
                {
                    var checks=new object?[33];
                    checks[0]=new {id=1,check=new EditorialEvidence(Loan,Return,Difference,true,true,false,true,true,true,true,Reason)};
                    return Reply(new {checks});
                }
                if (mode=="malformed-duplicates")
                {
                    var proof=new EditorialEvidence(Loan,Return,Difference,true,true,true,true,true,true,true,Reason);
                    return Reply(new {checks=new object[]{new {id=1,check=proof},new {id=1,check=new {grounded=false}},
                        new {id=2,check=new {ownership=false}},new {id=2,check=proof},new {id=3,check=proof}}});
                }
                if (mode=="empty-provider") return Task.FromResult<JsonElement?>(null);
                if (mode is not ("mixed" or "direct" or "refusal" or "oversized-refusal")) return Reply(new {format="invalid"});
                return Reply(new {checks=claims.Select(row=>
                {
                    int id=row.GetProperty("id").GetInt32();
                    string proof=id==2 || mode=="oversized-refusal" ? row.GetProperty("earlier").GetString()! : Loan;
                    bool allowed=id!=3 && mode is not ("refusal" or "oversized-refusal");
                    return new {id,check=new EditorialEvidence(proof,Return,Difference,true,true,allowed,true,true,true,true,Reason)};
                }).ToArray()});
            }
            Check.That(task==StoryTask.Reasoning && instruction.StartsWith("NUMA_INDEXED_EVIDENCE.",StringComparison.Ordinal) &&
                maxTokens<=1200 && claims.Length is >0 and <=3,"a compact independent request uses only the affected rows");
            Recoveries++;
            if (mode=="failed-index") return Task.FromResult<JsonElement?>(null);
            var rows=claims.Select(row=>
            {
                int id=row.GetProperty("id").GetInt32();
                Requested.Add(id);
                bool single=row.GetProperty("earlier").GetProperty("text").GetString()=="";
                Check.That(row.GetProperty("later").GetProperty("options")[1].GetString()==Return,
                    "the caption cannot silently move to another passage");
                int selected=mode switch { "wild-index"=>42,"wrong-side"=>0,"mixed"=>2,_=>single?0:1 };
                return new {id,earlier=selected,later=2,chronology=true,quantities=true,ownership=mode!="indexed-no",
                    participants=true,causality=true,distinct=true,grounded=true,
                    difference=single || mode=="bad-difference"?"":Difference,reason=Reason};
            }).ToArray();
            return Reply(new {checks=mode=="duplicate" ? new[]{rows[0],rows[0]} : rows});
        }
    }
}
