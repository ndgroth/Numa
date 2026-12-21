using Numa.Core;
using Numa.BookStudio;
using Numa.Web.Services;
using System.IO.Compression;
using System.Text.Json;

namespace Numa.Checks;

// The input contains private test journals. This offline regression emits
// only totals, categories and case numbers. No prompt or excerpt is exported.
internal static class MatchedReplay
{
    private sealed record Visit(string Edition,string Pair,int After,bool Control,string Scene,string Actor,
        string[] Old,string[] Current,string[] WithoutWeather,int Tested,int Offered);
    private sealed record Sample(int Number,string Edition,string Before,string After,bool Changed,int Actionable);
    private static readonly JsonSerializerOptions Json=JsonSerializerOptions.Web;

    internal static async Task RunAsync(string input,string output)
    {
        if(File.Exists(output))throw new IOException("Choose a new results file.");
        using var archive=new GZipStream(File.OpenRead(input),CompressionMode.Decompress);
        using var reader=new StreamReader(archive);
        var books=new Dictionary<(string,string),PublishedBook>();
        var requests=new List<Sample>();
        var visits=new List<Visit>();
        var review=new RequestReview();
        while(await reader.ReadLineAsync() is {} line)
        {
            if(line.Length>8*1024*1024 || requests.Count+visits.Count>=10000)
                throw new InvalidDataException("Oversized comparison.");
            var row=JsonSerializer.Deserialize<JsonElement>(line);
            var original=row.GetProperty("start").Deserialize<SavedRun>(Json)!;
            var state=original.State;
            var key=(state.BookId,state.Edition);
            if(!books.TryGetValue(key,out var book))
            {
                if(key.BookId.Length>100 || !key.BookId.All(c=>char.IsAsciiLetterOrDigit(c) || c=='-') ||
                    !Version.TryParse(key.Edition,out var version) || version.ToString()!=key.Edition)
                    throw new InvalidDataException("Invalid edition.");
                var directory=key.BookId switch
                {
                    "station-at-dawn"=>Program.Fixture("station"),
                    "ile-des-verres"=>Program.TestDataPath(null,"tests","playtest-editions","ile"),
                    _=>Path.Combine(key.Edition=="2.1.0" ? Program.TestDataPath(null,"local","edition-upgrades") : Program.FindBooks(),key.BookId,key.Edition)
                };
                var p=StoryPackage.Load(directory);
                book=new PublishedBook(p.Book,p.Guide,Convert.ToHexString(p.BookDigest.Span),new Dictionary<string,string>());
                books.Add(key,book);
            }
            if(book.Digest!=original.EditionDigest || book.Book.Id!=state.BookId || book.Book.Edition!=state.Edition)
                throw new InvalidDataException("The saved input no longer matches the edition.");
            Task<SavedRun> Submit(string text)=>PreviewNavigation.AdvanceAsync(book,original,null,text,()=>null,
                sourcePart:SourceReading.FinalPart(book,original));
            var parent=JsonSerializer.SerializeToUtf8Bytes(original,Json);
            if(row.GetProperty("kind").GetString()=="request")
            {
                var request=row.GetProperty("request").GetString()!;
                var before=row.GetProperty("status").GetString()!;
                string status,label="";
                int actionable=0;
                InvalidOperationException? issue=null;
                try
                {
                    var next=await Submit(request);
                    label=next.State.Turns[^1].Label;
                    status="accepted";
                }
                catch(ClarificationNeeded q)
                {
                    issue=q;
                    status="clarify";
                    if(q.Options.Count is <1 or >4)throw new InvalidDataException("Invalid confirmation count.");
                    foreach(var option in q.Options)
                    {
                        try
                        {
                            var next=await Submit(option);
                            if(next.State.Revision==state.Revision+1)actionable++;
                        }
                        catch(InvalidOperationException) { /* Count unusable suggestions separately. */ }
                    }
                    if(actionable!=q.Options.Count)actionable=0;
                }
                catch(InvalidOperationException ex){issue=ex;status="rejected";}
                review.Observe(request,issue,book.Scene(state.SceneId).Interventions.Count>0);
                var changed=before=="accepted" && (status!="accepted" || label!=row.GetProperty("label").GetString());
                requests.Add(new(row.GetProperty("i").GetInt32(),key.BookId,before,status,changed,actionable));
            }
            else
            {
                var old=row.GetProperty("old").Deserialize<string[]>()!;
                var pool=StoryEngine.Available(book.Book,state);
                int tested=0,offered=0;
                var suggested=StoryEngine.Suggest(book.Book,state);
                var additions=pool.Where(c=>!old.Contains(c.Id)).ToList();
                if(additions.Any(a=>original.Moments[^1].Menu?.Any(c=>c.Id==a.Id)!=true))
                {
                    if(ReaderPlans.For(book,original)?.MoreFollowUps!=true)
                        throw new InvalidDataException("A new action cannot be found from a saved menu.");
                    try { await Submit(ReaderPlans.ShowFollowUps); throw new InvalidDataException("Opening the list took a turn."); }
                    catch(ClarificationNeeded q)
                    {
                        if(q.Options.Count>4 || additions.Any(a=>!q.Options.Contains(a.Label)))
                            throw new InvalidDataException("A change cannot be discovered from its saved visit.");
                    }
                }
                foreach(var choice in additions)
                {
                    var branch=await Submit(choice.Label);
                    if(branch.State.Turns[^1].ActionId!=choice.Id || branch.State.Revision!=state.Revision+1)
                        throw new InvalidDataException("A new action cannot be used from its original visit.");
                    if(suggested.Any(c=>c.Id==choice.Id))offered++;
                    tested++;
                }
                visits.Add(new(state.BookId,row.GetProperty("pair").GetString()!,row.GetProperty("after").GetInt32(),
                    row.GetProperty("control").GetBoolean(),state.SceneId,book.Scene(state.SceneId).ViewpointId,old,
                    pool.Select(c=>c.Id).ToArray(),pool.Where(c=>c.FollowUp is not (FollowUpKind.Monitor or FollowUpKind.Store)).Select(c=>c.Id).ToArray(),tested,offered));
            }
            if(!parent.AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(original,Json)))
                throw new InvalidDataException("An attempt mutated its starting point.");
        }
        static bool Diff(string[] x,string[] y)=>!x.ToHashSet(StringComparer.Ordinal).SetEquals(y);
        var checkpoints=visits.GroupBy(t=>(t.Edition,t.Pair,t.After)).Select(g=>
        {
            var a=g.Single(c=>c.Control);
            var b=g.Single(c=>!c.Control);
            if(a.Scene!=b.Scene || a.Actor!=b.Actor)throw new InvalidDataException("Mismatched visits.");
            return new { g.Key.Edition,g.Key.Pair,turn=g.Key.After,before=Diff(a.Old,b.Old),
                after=Diff(a.Current,b.Current),withoutWeatherResponses=Diff(a.WithoutWeather,b.WithoutWeather),
                exercised=a.Tested+b.Tested,alsoSuggested=a.Offered+b.Offered };
        }).ToArray();
        var result=new
        {
            version=1,requests=requests.Count,prior=requests.CountBy(s=>s.Before).ToDictionary(),
            current=requests.CountBy(s=>s.After).ToDictionary(),lost=requests.Count(r=>r.Changed),
            extraDirect=requests.Where(r=>r.Before!="accepted" && r.After=="accepted").Select(r=>r.Number),
            extraClarifications=requests.Where(r=>r.Before=="rejected" && r.After=="clarify").Select(r=>r.Number),
            unusable=requests.Where(r=>r.After=="clarify" && r.Actionable==0).Select(r=>r.Number),
            editions=requests.GroupBy(r=>r.Edition).Select(g=>new{book=g.Key,counts=g.CountBy(r=>r.After).ToDictionary()}),
            findings=review.Findings(),matched=checkpoints.Length,
            earlierEligibility=checkpoints.Count(p=>p.before),newEligibility=checkpoints.Count(p=>p.after),
            nonWeatherEligibility=checkpoints.Count(p=>p.withoutWeatherResponses),checkpoints
        };
        var options=new JsonSerializerOptions(Json){WriteIndented=true};
        var bytes=JsonSerializer.SerializeToUtf8Bytes(result,options);
        await using var file=File.Open(output,FileMode.CreateNew);
        await file.WriteAsync(bytes);
        Console.WriteLine($"{result.requests} requests · {result.current.GetValueOrDefault("accepted")} direct · {result.current.GetValueOrDefault("clarify")} clarifications · {result.lost} lost");
        Console.WriteLine($"{result.matched} identical pairs · {result.earlierEligibility} distinct pools before · {result.newEligibility} after · {result.nonWeatherEligibility} beyond weather responses");
        if(result.lost!=0 || result.unusable.Any())throw new InvalidDataException("Review lost outcomes or unusable suggestions.");
    }
}
