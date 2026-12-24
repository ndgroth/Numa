using Numa.BookStudio;
using Numa.Web.Services;
using System.Text.Json;

namespace Numa.Checks;

internal static class LiteraryRecoveryChecks
{
    internal static async Task RunAsync()
    {
        var temp = Directory.CreateTempSubdirectory("numa-literary-recovery-");
        try
        {
            var lines = new[] { "Dara found the tally.", "Each boat carried a stamp.", "Dara checked its date." };
            var source = new ImportedBook("Stamps.md","first",3,lines.Select((line,i)=>
                new ImportedChapter(i+1,"Crossing",[new($"source-{i}",i,i,line)])).ToArray(),[]);
            var observations = source.Chapters.Select(c=>new LiteraryObservation(c.Number,
                new(c.Paragraphs[0].Id,c.Paragraphs[0].Text),"clue","source","A date.",[],null,1)).ToArray();
            var reading = new LiteraryReading(1,source.Sha256,3,3,lines.Sum(l=>l.Length),observations);
            var raw = JsonSerializer.SerializeToElement(new
            {
                people=Array.Empty<object>(),
                observations=new object[]
                {
                    new { paragraph="lost" },
                    new LiteraryAnalysis.Note(1,lines[0],"clue","source","A mark.",["Dara"],"Dara",2)
                }
            },JsonSerializerOptions.Web).Deserialize<LiteraryAnalysis.WindowReport>(StudioModelCalls.Options)!;
            Check.That(raw.Observations is [null,not null] &&
                LiteraryAnalysis.Bind(StudioSource.Windows(source).First(),raw.Observations).Single().Evidence==observations[0].Evidence,
                "one malformed observation cannot lose the next cited moment in a passage");
            var judge = new MixedEditor();
            var cache = temp.FullName;
            var study = await CloseReading.AssessAsync(source,reading,judge,cache,null,null,default);
            var assessment = study.Assessment!;
            Check.That(assessment is { PartialPasses:1, RejectedFindings:>0, Unverified:0, Findings.Count:2 } &&
                assessment.Findings.Single(f=>f.Aspect=="history").Basis=="hypothesis" &&
                assessment.Findings.Single(f=>f.Aspect=="theme").Evidence==observations[2].Evidence &&
                study.Observations[1].Importance==1 && judge.Calls==4,
                "disputed or malformed ideas cannot displace approved evidence or raise its priority");
            var result = await LiteraryAnalysis.AnalyzeAsync(source,study,judge,cache,null,default);
            var review = result.Reading.Reviews.Single();
            Check.That(result.Reading is { PartialGroups:1, RejectedLinks:>0, UnverifiedGroups:0 } &&
                result.Threads.Single().Connection==null && review.Decision=="arc" && review.Earlier==observations[0].Evidence &&
                review.Later==observations[2].Evidence && judge.Calls==6 && LiteraryAnalysis.Problems(result.Reading,source).Count==0,
                "a valid pair survives bad rows, conflicting judgments and a guessed positional approval without extra requests");
            var cached = await CloseReading.AssessAsync(source,reading,StudioModelCalls.CacheOnly,cache,null,null,default);
            var offline = await LiteraryAnalysis.AnalyzeAsync(source,cached,StudioModelCalls.CacheOnly,cache,null,default);
            Check.That(cached.Assessment!.Findings.SequenceEqual(assessment.Findings) &&
                cached.Assessment.RejectedFindings==assessment.RejectedFindings &&
                offline.Reading.Reviews.SequenceEqual(result.Reading.Reviews) &&
                offline.Reading.RejectedLinks==result.Reading.RejectedLinks,
                "a validated mixed-result checkpoint retains the same evidence and rejection totals offline");
            Check.That(LiteraryAnalysis.Problems(result.Reading with
                { Reviews=[review,review with { ThreadId="contrary",Relation="contradiction" }] },source).Count>0 &&
                LiteraryAnalysis.Problems(result.Reading with { Reviews=[review with { Relation="unresolved" }] },source).Count>0 &&
                LiteraryAnalysis.Problems(result.Reading with { Observations=observations.Select(o=>o with { Basis="hypothesis" }).ToArray() },source).Count>0,
                "reopened drafts reject contradictory accepted pairs, unresolved judgements and promoted hypotheses");
            var fabricated = reading with { Observations=[observations[0] with { Evidence=new("source-0","missing quote") }] };
            await Check.ThrowsAsync<InvalidDataException>(()=>CloseReading.AssessAsync(source,fabricated,judge,cache,null,null,default),
                "a stale quotation cannot enter critique or reuse a verified judgment");
            Check.That(judge.Calls==6,"invalid evidence stops before provider work");
            var wrongPair = await LiteraryAnalysis.AnalyzeAsync(source,reading,new WrongRepair(),
                Path.Combine(cache,"wrong-repair"),null,default);
            Check.That(wrongPair.Threads.Count==0 && wrongPair.Reading.UnverifiedGroups==1,
                "a repair cannot promote a different pair");
            Console.WriteLine("Passed partial literary recovery, conflicts, uncertain findings and independent review checkpoints.");
        }
        finally { temp.Delete(true); }
    }

    private static object Link(int from,int to) => new
    {
        from,to,relation="confirmation",interpretation="An earlier observation becomes useful.",
        title="The stamp",kind="record",start="A mark appears.",end="A date is checked."
    };

    private static Task<JsonElement?> Reply(object value) =>
        Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(value,JsonSerializerOptions.Web));

    private sealed class MixedEditor : IStoryProvider
    {
        public bool Enabled => true;
        internal int Calls;
        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,CancellationToken token=default)
        {
            Calls++;
            var data=JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
            if (instruction.Contains("NUMA_CLOSE_READING"))
            {
                object Finding(string aspect,int evidence) => new { aspect,basis="inference",interpretation="A working reading.",
                    technique="gesture",importance=3,evidence,earlier=1 };
                return data.GetProperty("aspects").EnumerateArray().Any(a=>a.GetString()=="theme")
                    ? Reply(new { findings=new object[] { new { evidence="invented" },Finding("voice",2),Finding("theme",3) } })
                    : Reply(new { findings=new[] { Finding("history",2) } });
            }
            if (instruction.Contains("NUMA_CLOSE_CRITIC"))
            {
                var findings = data.GetProperty("findings");
                if (findings.GetArrayLength()==1) return Reply(new { retain=new[]{1}, uncertain=Array.Empty<int>() });
                int Key(string aspect) => findings.EnumerateArray()
                    .Single(f=>f.GetProperty("proposal").GetProperty("aspect").GetString()==aspect).GetProperty("finding").GetInt32();
                Check.That(instruction.Contains(Key("theme").ToString()) && instruction.Contains(Key("voice").ToString()) &&
                    !instruction.Contains("\"retain\":[1]"),"critic receives actual evidence keys instead of an unrelated numeric example");
                return Reply(new { retain=new[]{Key("theme"),Key("voice"),1}, uncertain=new[]{Key("voice")} });
            }
            if (instruction.Contains("NUMA_LITERARY_CONNECTIONS"))
                return Reply(new { links=new object[] { Link(2,1), Link(1,2), new { from=3,to="invented" }, Link(1,3) } });
            Check.That(instruction.Contains("NUMA_LITERARY_CRITIQUE"), "only independently checked pairs survive");
            var links = data.GetProperty("links");
            Check.That(links.GetArrayLength()==2,"only proposed links with valid citations reach the reviewer");
            int Number(int to) => links.EnumerateArray().Single(p=>p.GetProperty("proposal").GetProperty("to").GetInt32()==to)
                .GetProperty("link").GetInt32();
            Check.That(instruction.Contains(Number(3).ToString()) && instruction.Contains(Number(2).ToString()) &&
                !instruction.Contains("\"link\":1,"),"every proposed evidence link is explicitly addressable");
            object Verdict(int link,string decision) => new { link,decision,reason="Check the tally." };
            return Reply(new { verdicts=new[] {Verdict(Number(3),"arc"),Verdict(Number(2),"accept"),
                Verdict(Number(2),"withhold"),Verdict(1,"accept")},missed=new { from="bad" } });
        }
    }

    private sealed class WrongRepair : IStoryProvider
    {
        public bool Enabled => true;
        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,CancellationToken token=default)
        {
            var data=JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
            if (instruction.Contains("NUMA_LITERARY_CRITIQUE"))
                return Reply(new { verdicts=Array.Empty<object>(),missed=new { from=1,to=3,reason="Look for the date." } });
            return Reply(new { links=data.GetProperty("correction").ValueKind==JsonValueKind.Null ?
                Array.Empty<object>() : new[] {Link(1,2)} });
        }
    }
}
