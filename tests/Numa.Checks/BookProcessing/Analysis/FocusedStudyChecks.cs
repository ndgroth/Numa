using System.Text.Json;
using Numa.BookStudio;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class FocusedStudyChecks
{
    private const string Private = "PRIVATE editorial speculation";
    private sealed record Line(string Text,string Topic,string Kind,string Cue,
        string Other = "",string Actor = "Ora",string Basis = "source");

    // The opening already has an approved, an uncertain and a rejected
    // projection. A second reading must leave those decisions alone.
    private static readonly Line[] Workshop =
    [
        new("Ora recognized the frost crack in the cup.","frost crack","knows","recognized"),
        new("Ora suspected the glaze was brittle.","glaze","suspects","suspected"),
        new("Ora believed the apron had been stolen.","apron","believes","believed"),
        new("Ora believed the kiln seal had failed.","kiln seal","believes","believed"),
        new("Ora planned to replace the fireguard.","fireguard","intends","planned"),
        new("Ora told Bren about the ivory comb.","ivory comb","tells","told","Bren"),
        new("Ora suspected the rain barrel was leaking.","rain barrel","suspects","suspected"),
        new("Ora kept the brass key from Bren.","brass key","withholds","kept","Bren"),
        new("Ora heard Bren deny the clock had stopped.","clock","heard","heard","Bren"),
        new("Ora withdrew her belief about the kiln seal.","kiln seal","retracts","withdrew"),
        new("Ora recognized the green shard.","green shard","knows","recognized"),
        new("Bren doubted Ora's warning about the attic.","attic","suspects","doubted","Ora","Bren"),
        new("Ora touched the guild stamp.","guild stamp","knows","touched",Basis:"inference")
    ];

    internal static async Task RunAsync()
    {
        var root = Directory.CreateTempSubdirectory("numa-focused-study-");
        try
        {
            var (draft,source) = Book(Workshop);
            var ora = draft.Cast.Single(c => c.Name == "Ora").Id;
            var bren = draft.Cast.Single(c => c.Name == "Bren").Id;
            async Task<CharacterFinding[]> Read(IStoryProvider provider,Decision mode,CancellationToken token=default)
            {
                var result = await CharacterStudies.EnrichAsync(draft,source,provider,
                    Path.Combine(root.FullName,mode.ToString()),null,token);
                Check.That(CharacterStudies.Problems(result,source).Count == 0 &&
                    result.Cast.Single(c => c.Id == bren).Study?.Findings.Count is null or 0,
                    "focused findings validate against the original text and stay with the observer");
                return result.Cast.Single(c => c.Id == ora).Study!.Findings.ToArray();
            }

            var reviewer = new Reviewer(ora,Decision.Approve);
            var approved = await Read(reviewer,Decision.Approve);
            Check.That(reviewer is { Rereads:1, Checks:1 } &&
                approved.Select(f => f.Chapter).SequenceEqual([1,2,4,8,10,11]) &&
                approved[0] is { Statement:Private, Perspective.Kind:"knows" } &&
                approved[1] is { Basis:"hypothesis", Perspective:null } &&
                approved[2].Perspective?.Kind == "believes" &&
                approved[3] is { Perspective.Kind:"withholds", Toward:var listener } && listener == bren &&
                approved[4].Perspective?.Kind == "retracts" && approved[4].Earlier == approved[2].Evidence &&
                approved[5].Perspective?.Kind == "knows",
                "only approved gaps are filled and a withdrawal cites the observer's earlier belief");
            Check.That((await Read(StudioModelCalls.CacheOnly,Decision.Approve)).SequenceEqual(approved),
                "offline resumption reproduces both reviews with the same evidence");

            var ungrounded = await Read(new Reviewer(ora,Decision.NoPrior),Decision.NoPrior);
            Check.That(ungrounded.All(f => f.Chapter is not (4 or 10)) && ungrounded.Any(f => f.Chapter == 11),
                "rejecting the supporting belief also removes a withdrawal that depends on it");
            foreach (var mode in new[] { Decision.Refuse,Decision.Invalid,Decision.NoReply })
            {
                var declined = new Reviewer(ora,mode);
                var retained = await Read(declined,mode);
                Check.That(retained.SequenceEqual(approved.Take(2)) && declined.Rereads == 1 &&
                    declined.Checks == (mode == Decision.NoReply ? 0 : 1),
                    "a refused, malformed or absent response leaves the original study intact");
                Check.That((await Read(declined,mode)).SequenceEqual(retained) && declined.Rereads == 1 &&
                    declined.Checks == (mode == Decision.NoReply ? 0 : 1),
                    "resuming a declined review does not repeat either request");
            }
            using var stop = new CancellationTokenSource();
            var paused = new Reviewer(ora,Decision.Pause,stop);
            await Check.ThrowsAsync<OperationCanceledException>(() => Read(paused,Decision.Pause,stop.Token),
                "cancellation during independent review propagates to the import");
            var resumed = new Reviewer(ora,Decision.Approve);
            Check.That((await Read(resumed,Decision.Pause)).SequenceEqual(approved) &&
                resumed is { Rereads:0, Checks:1 },"only the interrupted independent review is requested again");

            await CheckBoundsAsync(root.FullName);
            await CheckExchangeAsync(root.FullName);
            await CheckReciprocalAsync(root.FullName);
            Console.WriteLine("Passed focused rereading, privacy, independent review, withdrawals, bounded requests and resume.");
        }
        finally { root.Delete(true); }
    }

    private static (StudioDraft Draft,ImportedBook Source) Book(Line[] lines)
    {
        var chapters = lines.Select((row,i) => new ImportedChapter(i+1,$"Day {i+1}",
            [new($"p{i+1}",i+1,i+1,row.Text)])).ToArray();
        var source = new ImportedBook("workshop.md",new string('d',64),chapters.Length,chapters,[]);
        var actors = lines.Select(l => l.Actor).Distinct().ToList();
        var draft = FullBookCompiler.CreateDraft(source,new("The workshop","Author","",actors));
        var observations = lines.Select((row,i) => new LiteraryObservation(i+1,new($"p{i+1}",row.Text),
            row.Kind is "believes" or "suspects" ? "belief" : "revelation",row.Basis,Private,
            row.Other.Length == 0 ? [row.Actor] : [row.Actor,row.Other],row.Actor,3)).ToArray();
        return (draft with
        {
            Cast = draft.Cast.Select(c => c with { PrivateProfile=Private }).ToList(),
            Literary = new(1,source.Sha256,1,1,lines.Sum(l => l.Text.Length),observations)
        },source);
    }

    private static async Task CheckBoundsAsync(string root)
    {
        string[] names = ["Ria","Mina","Ivo","Zora","Remy","Elio","Dara"];
        foreach (int count in new[] { 2,10 })
        {
            var lines = names.SelectMany(actor => Enumerable.Range(1,count).Select(n =>
                new Line($"{actor} recognized stamp number {n}.","stamp","knows","recognized",Actor:actor))).ToArray();
            var (draft,source) = Book(lines);
            var reader = new Bounds();
            var result = await CharacterStudies.EnrichAsync(draft,source,reader,
                Path.Combine(root,"budget-"+count),null,default);
            Check.That(reader.Actors.Count == (count == 2 ? 0 : 6) &&
                result.Cast.All(c => c.Study?.Findings.Count is null or 0),
                "empty studies leave sparse viewpoints alone and bound rereading across the whole book");
        }
    }

    private static async Task CheckExchangeAsync(string root)
    {
        Line[] exchange =
        [
            new("Ora heard Bren describe the cobalt ticket.","the cobalt ticket","heard","heard","Bren"),
            new("Ora suspected the cobalt ticket was forged.","the cobalt ticket","suspects","suspected"),
            new("Bren opened the window and saw the river.","river","knows","saw",Actor:"Bren")
        ];
        var (draft,source) = Book(exchange);
        var cache = Path.Combine(root,"two-passages");
        var provider = new Exchange();
        var studied = await CharacterStudies.EnrichAsync(draft,source,provider,cache,null,default);
        var findings = studied.Cast.Single(c => c.Name == "Ora").Study!.Findings;
        Check.That(provider is { Attempts:2, Reads:1, Reviews:1 } &&
            findings is [{ Perspective.Kind:"heard" },{ Perspective.Kind:"suspects",Perspective.Topic:"the cobalt ticket" }] &&
            findings[1].Perspective!.Cue == exchange[1].Text &&
            CharacterStudies.Problems(studied,source).Count == 0,
            "a short exchange supports a reviewed report and a separate suspicion after a malformed general reply");
        var resumed = await CharacterStudies.EnrichAsync(draft,source,StudioModelCalls.CacheOnly,cache,null,default);
        var empty = new Exchange(empty:true);
        var missing = Path.Combine(root,"missing-general-reply");
        var recovered = await CharacterStudies.EnrichAsync(draft,source,empty,missing,null,default);
        var repeated = await CharacterStudies.EnrichAsync(draft,source,empty,missing,null,default);
        Check.That(empty is { Attempts:2, Reads:1, Reviews:1 } &&
            recovered.Cast.Single(c => c.Name == "Ora").Study!.Findings.SequenceEqual(findings) &&
            repeated.Cast.Single(c => c.Name == "Ora").Study!.Findings.SequenceEqual(findings),
            "an exhausted general reply still allows the focused, independently reviewed reading exactly once");
        Check.That(resumed.Cast.Single(c => c.Name == "Ora").Study!.Findings.SequenceEqual(findings),
            "a rejected general proposal does not prevent offline reuse of the independently checked exchange");

        var unrelated = Book([exchange[0],exchange[1] with { Text="Ora suspected the parcel was empty." },exchange[2]]);
        var separate = new Exchange();
        await CharacterStudies.EnrichAsync(unrelated.Draft,unrelated.Source,separate,Path.Combine(root,"unrelated"),null,default);
        Check.That(separate.Reads == 0,"a name or a single shared article cannot trigger a two-passage reread");
    }

    private static async Task CheckReciprocalAsync(string root)
    {
        Line[] exchange =
        [
            new("Ora told Bren the copper writ was valid.","copper writ","tells","told","Bren"),
            new("Bren heard Ora describe the copper writ.","copper writ","heard","heard","Ora","Bren"),
            new("Ora showed Bren the copper writ.","copper writ","tells","showed","Bren"),
            new("Bren asked Ora about the copper writ.","copper writ","heard","asked","Ora","Bren")
        ];
        async Task<MissingStudy> RunAsync(string key,Line[] rows)
        {
            var (draft,source) = Book(rows);
            var provider = new MissingStudy();
            var directory = Path.Combine(root,key);
            await CharacterStudies.EnrichAsync(draft,source,provider,directory,null,default);
            await CharacterStudies.EnrichAsync(draft,source,provider,directory,null,default);
            return provider;
        }
        Check.That(await RunAsync("back-and-forth",exchange) is { Attempts:1,Rereads:2 },
            "a missing general response switches to focused views after a reciprocal exchange");
        Check.That(await RunAsync("one-way",[exchange[0],exchange[2],exchange[1],exchange[3]]) is { Attempts:2,Rereads:2 },
            "a one-way report retains its normal general retry");
    }

    private sealed class MissingStudy : IStoryProvider
    {
        public bool Enabled => true;
        internal int Attempts,Rereads;
        public Task<JsonElement?> AskAsync(StoryTask task,string prompt,object input,int maxTokens,CancellationToken token=default)
        {
            if (prompt.Contains("NUMA_CHARACTER_STUDIES"))
            {
                Attempts++;
                return Task.FromResult<JsonElement?>(null);
            }
            Check.That(prompt.Contains("NUMA_PERSPECTIVE_REREAD"),"reread only the missed observations");
            Rereads++;
            return Reply(new { rows=Array.Empty<object>() });
        }
    }

    private sealed class Exchange(bool empty=false) : IStoryProvider
    {
        public bool Enabled => true;
        internal int Attempts, Reads, Reviews;
        public Task<JsonElement?> AskAsync(StoryTask task,string prompt,object input,int maxTokens,CancellationToken token=default)
        {
            if (prompt.Contains("NUMA_CHARACTER_STUDIES"))
            {
                Attempts++;
                if (empty) return Task.FromResult<JsonElement?>(null);
                return Reply(new { findings=new[] { new { unknown=1 } } });
            }
            var data = JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
            if (prompt.Contains("NUMA_PERSPECTIVE_REREAD"))
            {
                Reads++;
                var passages = data.GetProperty("passages");
                Check.That(passages.GetArrayLength() == 2 && passages.EnumerateArray().All(
                    row => row.GetProperty("topics")[0].GetString() == "the cobalt ticket"),
                    "both passages suggest the same exact phrase");
                return Reply(new { rows=new object[] {
                    new { line=1,kind="heard",other="Bren",topic="the cobalt ticket",cue="heard" },
                    new { line=2,kind="suspects",topic=passages[1].GetProperty("text").GetString(),cue="" } } });
            }
            if (prompt.Contains("NUMA_CHARACTER_CHALLENGE")) return Reply(new { challenges=Array.Empty<object>() });
            Reviews++;
            Check.That(prompt.Contains("NUMA_PERSPECTIVE_CHECK") &&
                data.GetProperty("findings").EnumerateArray().All(r => r.GetProperty("topic").GetString() == "the cobalt ticket"),
                "the independent reviewer sees the exact proposed subject");
            return Reply(new { accepted=new[] { 1,2 } });
        }
    }

    private sealed class Bounds : IStoryProvider
    {
        internal HashSet<string> Actors { get; } = [];
        public bool Enabled => true;
        public Task<JsonElement?> AskAsync(StoryTask task,string prompt,object input,int maxTokens,CancellationToken token=default)
        {
            if (prompt.Contains("NUMA_CHARACTER_OUTLOOK")) return Reply(new { rows=Array.Empty<object>() });
            if (prompt.Contains("NUMA_CHARACTER_STUDIES")) return Reply(new { findings=Array.Empty<object>() });
            var request = JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
            var actor = request.GetProperty("viewpoint").GetString()!;
            var passages = request.GetProperty("passages").EnumerateArray().ToArray();
            Check.That(prompt.Contains("NUMA_PERSPECTIVE_REREAD") && Actors.Add(actor) &&
                passages.Length is >= 1 and <= 8 && passages.All(p =>
                    p.GetProperty("text").GetString()!.StartsWith(actor+" ",StringComparison.Ordinal)),
                "rereads use a bounded selection from one character at a time");
            Check.That(passages.First().GetProperty("text").GetString()==actor+" recognized stamp number 1." &&
                passages.Last().GetProperty("text").GetString()==actor+" recognized stamp number 10.",
                "when ten appearances compete for eight slots both unreviewed ends of the timeline receive attention");
            return Reply(new { rows=Array.Empty<object>() });
        }
    }

    private enum Decision { Approve, NoPrior, Refuse, Invalid, NoReply, Pause }

    private sealed class Reviewer(string actor,Decision decision,CancellationTokenSource? stop=null) : IStoryProvider
    {
        public bool Enabled => true;
        internal int Rereads { get; private set; }
        internal int Checks { get; private set; }

        public Task<JsonElement?> AskAsync(StoryTask task,string prompt,object input,int maxTokens,CancellationToken token=default)
        {
            if (prompt.Contains("NUMA_CHARACTER_STUDIES"))
                return Reply(new { findings=Workshop.Take(3).Select((row,i) => new
                {
                    actor,source=i+1,aspect=i == 0 ? "knowledge" : "belief",basis="source",statement=Private,
                    perspective=new { row.Kind,row.Topic,row.Cue }
                }) });
            if (prompt.Contains("NUMA_CHARACTER_EVIDENCE_REVIEW"))
                return Reply(new { accepted=new[] { 1 },uncertain=new[] { 2 },perspectives=new[] { 1 } });
            if (prompt.Contains("NUMA_CHARACTER_OUTLOOK")) return Reply(new { rows=Array.Empty<object>() });
            if (prompt.Contains("NUMA_INFLUENCE_STUDY"))
                return Reply(new { intendedBelief=(string?)null,steps=Array.Empty<object>() });

            var request = JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
            Check.That(task == StoryTask.Reasoning && request.GetProperty("viewpoint").GetString() == "Ora" &&
                !request.ToString().Contains(Private,StringComparison.Ordinal) &&
                !request.ToString().Contains(actor,StringComparison.Ordinal),
                "only the observer and source evidence reach the focused passes");
            if (prompt.Contains("NUMA_PERSPECTIVE_REREAD"))
            {
                Rereads++;
                if (decision == Decision.NoReply) return Task.FromResult<JsonElement?>(null);
                var passages = request.GetProperty("passages").EnumerateArray().ToArray();
                var numbers = passages.ToDictionary(p => Chapter(p,"text"),p => p.GetProperty("line").GetInt32());
                Check.That(numbers.Keys.Order().SequenceEqual(Enumerable.Range(4,8)),
                    "rejected, uncertain, prior approvals, inferences and bystander passages stay out of the follow-up");
                var rows = new List<object>();
                foreach (var (chapter,line) in numbers)
                {
                    // In one pass replace the unsupported cue with a duplicated answer instead.
                    if (chapter == (decision == Decision.NoPrior ? 5 : 7)) continue;
                    var p = Workshop[chapter-1];
                    var row = new { line,p.Kind,p.Topic,cue=chapter == 5 ? "recognized" : p.Cue,
                        other=chapter == 6 ? "Linn" : p.Other };
                    rows.Add(row);
                    if (chapter == 7) rows.Add(row);
                }
                rows.Reverse();
                return Reply(new { rows });
            }
            if (prompt.Contains("NUMA_CHARACTER_CHALLENGE")) return Reply(new { challenges=Array.Empty<object>() });
            Check.That(prompt.Contains("NUMA_PERSPECTIVE_CHECK"),"unexpected study request");
            Checks++;
            if (decision == Decision.Pause)
            {
                stop!.Cancel();
                token.ThrowIfCancellationRequested();
            }
            var candidates = request.GetProperty("findings").EnumerateArray()
                .ToDictionary(p => Chapter(p,"quote"),p => p.GetProperty("line").GetInt32());
            Check.That(candidates.Keys.Order().SequenceEqual([4,8,9,10,11]) &&
                candidates.All(p => p.Value == p.Key-3),
                "a wrong cue, wrong addressee and duplicate line are filtered before review");
            int[] accepted = decision switch
            {
                Decision.Refuse => [],
                Decision.Invalid => [999],
                Decision.NoPrior => [candidates[10],candidates[11]],
                _ => [candidates[4],candidates[8],candidates[10],candidates[11]]
            };
            return Reply(new { accepted });
        }

        private static int Chapter(JsonElement row,string key) =>
            Array.FindIndex(Workshop,w => w.Text == row.GetProperty(key).GetString())+1;
    }

    private static Task<JsonElement?> Reply(object data) =>
        Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(data,JsonSerializerOptions.Web));
}
