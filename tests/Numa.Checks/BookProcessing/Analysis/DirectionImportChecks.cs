using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;
using System.Text.Json;

namespace Numa.Checks;

internal static class DirectionImportChecks
{
    private const string Private="PRIVATE dossier from the author";
    private const string Reading="The list may have become a way of protecting the families.";
    private const string Alternative="The repeated checks could also be routine work at the desk.";
    private const string Reason="Both excerpts describe how the names are recorded and who can see them.";

    private static (ImportedBook Source,StudioDraft Draft,string Actor) Create()
    {
        string[] lines=[
            "Mira opened the ledger at the relief desk and made a fresh list for the families.",
            "Mira watched the queue grow and hoped to find a bed for every child.",
            "Mira checked the names twice and refused to put their addresses on the front page.",
            "Mira noticed a smear of ink on the desk where the list lay open.",
            "Mira saw a stranger copying the names and turned the ledger over.",
            "Mira carried the list to a back room to keep the families safe.",
            "Mira examined each card alone and sent the children to their beds.",
            "Mira closed the ledger and pinned a list of empty beds to the door."];
        var chapters=lines.Select((line,i)=>new ImportedChapter(i+1,$"Day {i+1}",
            [new("relief-"+(i+1),i+1,i+1,line)])).ToArray();
        var source=new ImportedBook("relief.md",ManuscriptCast.Hash(chapters),lines.Length,chapters,[]);
        var draft=FullBookCompiler.CreateDraft(source,new("The desk","Writer","",["Mira"]));
        var host=draft.Cast.Single(c=>c.Name=="Mira");
        var windows=StudioSource.Windows(source).Count();
        var reading=new LiteraryReading(1,source.Sha256,windows,windows,lines.Sum(l=>l.Length),[]){EmptyWindows=windows};
        var cast=draft.Cast.Select(c=>c with { PrivateProfile=Private,Motivation=Private }).ToList();
        return (source,draft with { Literary=reading,Cast=cast },host.Id);
    }

    internal static async Task<(ImportedBook Source,StudioDraft Draft,string Actor)> PrepareAsync(string folder)
    {
        var (source,draft,actor)=Create();
        var editor=new Editor();
        var result=await LiteraryDirection.PrepareAsync(draft,source,editor,folder,null,default);
        Check.That(result.Direction is {Version:1,Targets.Count:8,Proposed:8,Reviewed:8} study &&
            study.Findings.Any(f=>f.Decision=="ambiguous") && study.Findings.Any(f=>f.Kind=="desire") &&
            study.Findings.Any(f=>f.Kind=="turning-point") && LiteraryDirection.Valid(result,source) &&
            editor is {Reads:2,Checks:2},"eight focused comparisons are reviewed independently with at most four requests");
        return (source,result,actor);
    }

    internal static async Task RunAsync()
    {
        var temp=Directory.CreateTempSubdirectory("numa-direction-");
        try
        {
            var (source,prepared,actor)=await PrepareAsync(temp.FullName);
            var baseline=Create().Draft;
            var study=prepared.Direction!;
            var saved=JsonSerializer.Deserialize<StudioDraft>(JsonSerializer.Serialize(prepared,StudioWorkspace.Json),
                StudioWorkspace.Json)!;
            var cached=await LiteraryDirection.PrepareAsync(baseline,source,StudioModelCalls.CacheOnly,temp.FullName,null,default);
            var idle=new Editor();
            Check.That(cached.Direction?.Fingerprint==study.Fingerprint &&
                await LiteraryDirection.PrepareAsync(saved,source,idle,temp.FullName,null,default)==saved &&
                idle.Reads+idle.Checks==0 && LiteraryDirection.Valid(saved,source),
                "accepted readings survive a draft round trip and an offline rebuild");
            var challenged=LiteraryDirection.ChallengedScenes(saved,source);
            var usable=LiteraryDirection.ApprovedTargets(saved,source);
            Check.That(challenged.Count==2 && usable.Count>0 && usable.All(t=>
                !challenged.Contains((actor,t.Order)) && !challenged.Contains((actor,t.EarlierOrder))),
                "an unresolved inconsistency cannot trigger automatic rewriting");
            var original=EditionCompiler.Rehearse(baseline,source,[actor]);
            var package=EditionCompiler.Rehearse(saved,source,[actor]);
            Check.That(JsonSerializer.Serialize(original.Book)==JsonSerializer.Serialize(package.Book) &&
                !JsonSerializer.Serialize(package.Book).Contains(Reading),
                "private interpretations do not become book facts or character memories");
            var report=await EditionPlaytest.RunAsync(package,saved,source:source);
            Check.That(report.Editorial!.Checks.Any(c=>c.Area=="Focused literary review") &&
                !JsonSerializer.Serialize(report.Editorial).Contains(Reading),"only counts enter the quality report");
            var first=study.Targets[0];
            var revised=source with { Chapters=source.Chapters.Select(c=>c.Number==first.Chapter ? c with
                {Paragraphs=[c.Paragraphs.Single() with { Text="Mira covered the windows." }]}:c).ToArray() };
            var altered=prepared with { Direction=study with {Findings=study.Findings.Select(f=>f with
                {Interpretation="A different interpretation of the original text."}).ToArray()} };
            Check.That(!LiteraryDirection.Valid(saved,revised) && !LiteraryDirection.Valid(altered,source) &&
                LiteraryDirection.ApprovedTargets(saved,revised).Count==0,
                "changed evidence and altered readings cannot influence a later repair");
            foreach (var mode in new[]{"invented","missing","duplicate","uncertain","rejected","wrong-kind","same","contradiction"})
            {
                var editor=new Editor(mode);
                var folder=Path.Combine(temp.FullName,mode);
                var result=await LiteraryDirection.PrepareAsync(baseline,source,editor,folder,null,default);
                var again=await LiteraryDirection.PrepareAsync(baseline,source,editor,folder,null,default);
                Check.That(result.Direction!=null && LiteraryDirection.Valid(result,source) &&
                    again.Direction?.Fingerprint==result.Direction.Fingerprint && editor.Reads==2 && editor.Checks<=2 &&
                    LiteraryDirection.ApprovedTargets(result,source).Count==0,
                    "an unsupported comparison cannot authorize a repair or trigger repeated requests ("+mode+")");
            }
            var none=new Editor();
            await LiteraryDirection.PrepareAsync(baseline with { IncludesCompleteSource=false },source,none,temp.FullName,null,default);
            Check.That(none.Reads==0,"a partial draft spends nothing on whole-book rereading");
            await Check.ThrowsAsync<OperationCanceledException>(()=>LiteraryDirection.PrepareAsync(baseline,source,
                idle,temp.FullName,null,new(true)),"cancellation precedes any cached or paid work");
            Console.WriteLine("Passed focused literary direction, citations, critic disagreement, privacy, cancellation and offline replay.");
        }
        finally { temp.Delete(true); }
    }

    private sealed class Editor(string mode="") : IStoryProvider
    {
        public bool Enabled=>true;
        public int Reads,Checks;
        public Task<JsonElement?> AskAsync(StoryTask task,string prompt,object input,int maxTokens,CancellationToken token=default)
        {
            token.ThrowIfCancellationRequested();
            var data=JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
            var questions=data.GetProperty("questions").EnumerateArray().ToArray();
            Check.That(!data.GetRawText().Contains(Private) && !data.GetRawText().Contains("relief-") &&
                questions.Length is >0 and <=4 && maxTokens<=1600,
                "only bounded visible comparisons and neutral questions reach each reader");
            string Kind(JsonElement row)=>row.GetProperty("area").GetString() switch
            {
                "character"=>"desire","narrative"=>"turning-point",
                _=>mode=="contradiction" ? "contradiction" : "change"
            };
            static int Number(JsonElement row)=>row.GetProperty("number").GetInt32();
            static Task<JsonElement?> Reply(object value)=>Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(value));
            if (prompt.StartsWith("NUMA_DIRECTION_REVIEW",StringComparison.Ordinal))
            {
                Checks++;
                if (mode=="missing") return Task.FromResult<JsonElement?>(null);
                var reviews=questions.Select(q=>new
                {
                    number=mode=="duplicate" ? Number(questions[0]) : Number(q),
                    kind=mode=="wrong-kind" ? "tension" : Kind(q),
                    earlierCue=q.GetProperty("earlier").GetString(),
                    laterCue=mode=="invented" ? "a forged signature" : q.GetProperty("later").GetString(),
                    decision=mode switch
                    {
                        "uncertain"=>"ambiguous","rejected"=>"withheld",
                        "contradiction" when Kind(q)!="contradiction"=>"withheld",
                        "" when Number(q)==3=>"ambiguous",_=>"supported"
                    },
                    reason=Reason
                }).ToArray();
                return Reply(new {reviews});
            }
            Check.That(prompt.StartsWith("NUMA_DIRECTION.",StringComparison.Ordinal),"unexpected request");
            Reads++;
            return Reply(new {findings=questions.Select(q=>new
            {
                number=Number(q),kind=Kind(q),reading=Reading,alternative=mode=="same" ? Reading : Alternative
            }).ToArray()});
        }
    }
}
