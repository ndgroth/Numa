using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class CausalAssessmentChecks
{
    private const string Reading = "Neri read the harbour clock and knew it was noon.";
    private const string Observation = "read the harbour clock";
    private const string Conclusion = "it was noon";
    private const string Private = "PRIVATE inference about the reliability of the signal.";
    private const string Profile = "PRIVATE note from a cast profile.";
    private sealed record Case(string Name,string First,string Later,string Kind,string Topic,string Cue,
        string Observed,string Inferred,string Condition,string Mechanism,string Timing,string Feasibility,
        string Effect,string Expected,string? Actual=null);

    // The same display can be wrong, still reliable at the time, or impossible to date.
    // An overly confident final editor cannot override the evidence in the first case.
    private static readonly Case[] Cases =
    [
        new("stopped",Reading,"Neri learned the harbour clock had stopped before she arrived at midnight.",
            "knows","harbour clock","knew",Observation,Conclusion,"had stopped before she arrived",
            "instrument","already","possible","contradicts","withheld","she arrived at midnight"),
        new("later",Reading,"Neri saw the harbour clock fail that evening, hours after her arrival at noon.",
            "knows","harbour clock","knew",Observation,Conclusion,"fail that evening",
            "instrument","later","possible","undermines","retained"),
        new("undated",Reading,"Neri saw that the harbour clock had stopped at an unknown time.",
            "knows","harbour clock","knew",Observation,Conclusion,"had stopped at an unknown time",
            "instrument","unknown","unknown","undermines","uncertain"),
        new("chance",Reading,"Neri learned the harbour clock had been stuck on noon since the previous evening.",
            "knows","harbour clock","knew",Observation,Conclusion,"had been stuck on noon",
            "instrument","already","possible","undermines","uncertain"),
        new("disguise","Neri saw the copper mask and recognized the visitor as the reeve.",
            "Neri discovered an impostor had worn the copper mask throughout the visit.",
            "knows","copper mask","recognized","saw the copper mask","the visitor as the reeve",
            "an impostor had worn the copper mask","identity","already","possible","contradicts","withheld"),
        new("passage","Neri saw a ridge stamp and knew the rider crossed the pass at dawn.",
            "Neri learned that the sole road across the pass had been buried all week.",
            "knows","ridge stamp","knew","saw a ridge stamp","the rider crossed the pass at dawn",
            "sole road across the pass had been buried","access","already","impossible","undermines","withheld"),
        new("document","Neri read the transit permit and knew the cargo had cleared customs.",
            "Neri discovered the transit permit had been forged and the cargo was still impounded.",
            "knows","transit permit","knew","read the transit permit","the cargo had cleared customs",
            "transit permit had been forged","document","already","possible","contradicts","withheld"),
        new("suspicion","Neri saw a scorch mark and suspected the stable had burned.",
            "Neri found that the stable had been dismantled before the blaze.",
            "suspects","stable","suspected","saw a scorch mark","the stable had burned",
            "dismantled before the blaze","access","already","impossible","contradicts","retained"),
        new("report","Taro said the night ferry had left at dawn and Neri heard every word.",
            "Neri saw the night ferry had spent the entire day in dry dock.",
            "heard","night ferry","heard","heard every word","the night ferry had left at dawn",
            "spent the entire day in dry dock","testimony","already","impossible","contradicts","retained")
    ];

    internal static async Task RunAsync()
    {
        CheckEffectiveTime();
        var root = Directory.CreateTempSubdirectory("numa-causal-review-");
        try
        {
            foreach (var item in Cases)
            {
                var (source,draft) = Book(item);
                var folder = Path.Combine(root.FullName,item.Name);
                var editor = new Editor(item);
                var reviewed = await CharacterStudies.EnrichAsync(draft,source,editor,folder,null,default);
                var owner = reviewed.Cast.Single(p => p.Name == "Neri");
                var study = owner.Study!;
                var decision = study.Debate!.Challenges.Single();
                Check.That(editor is { Decisions:1, Assessments:1 } && study is { Version:5,Debate.Version:2 } &&
                    CharacterStudies.Problems(reviewed,source).Count == 0 &&
                    decision.Causality is { } cause && cause.Observation == item.Observed &&
                    cause.Conclusion == item.Inferred && cause.Condition == item.Condition &&
                    cause.Mechanism == item.Mechanism && cause.Timing == item.Timing &&
                    cause.Feasibility == item.Feasibility && cause.Effect == item.Effect && cause.Actual == item.Actual,
                    $"the {item.Name} review retains distinct grounded observation, inference and condition");
                bool active = item.Expected == "retained";
                bool? fact = item.Kind != "knows" || item.Expected == "uncertain" ? null : active;
                Check.That(CharacterStudies.Usable(study,0) == active &&
                    decision.FactTrueThen == fact &&
                    (active ? decision.Decision is "upheld" or "changed" : decision.Decision == item.Expected),
                    $"the {item.Name} judgment tests knowledge separately from the reported or suspected event");
                var offline = await CharacterStudies.EnrichAsync(draft,source,StudioModelCalls.CacheOnly,folder,null,default);
                Check.That(offline.Cast.Single(c => c.Id == owner.Id).Study!.Debate!.Challenges.Single() == decision,
                    "the same causal decision survives offline resumption");
                if (item.Name == "stopped")
                {
                    await InvalidEvidenceAsync(root.FullName,source,draft,reviewed,owner,decision);
                    await CheckSeparatePassAsync(root.FullName,source,draft,item);
                }
                if (item.Name is "stopped" or "later" or "report" or "suspicion")
                    CheckEdition(folder,item,reviewed,source,owner.Id,active);
            }
            Console.WriteLine("Passed causal review of failed instruments, timing, access, documents, identity and false reports.");
        }
        finally { root.Delete(true); }
    }

    private static void CheckEffectiveTime()
    {
        var access = new CausalAssessment("read the register","a vacant room","guest inside the room",
            "access","already","possible","contradicts");
        static (string,bool?) Decide(CausalAssessment evidence) =>
            CausalAssessment.Resolve("knows","upheld",true,evidence);
        Check.That(Decide(access) == ("upheld",true) &&
            Decide(access with { Mechanism="testimony" }) == ("upheld",true) &&
            Decide(access with { Mechanism="intent" }) == ("upheld",true) &&
            Decide(access with { Actual="occupied throughout the night" }) == ("withheld",false) &&
            Decide(access with { Feasibility="impossible" }) == ("withheld",false),
            "occupancy, motive or testimony alone cannot backdate a conflict, while a proven state or barrier can");
        var obstruction = access with { Feasibility="impossible" };
        Check.That(Decide(obstruction with { Timing="later" }) == ("upheld",true) &&
            Decide(obstruction with { Timing="unknown" }) == ("uncertain",null) &&
            Decide(obstruction with { Effect="independent" }) == ("upheld",true) &&
            CausalAssessment.Resolve("knows","withheld",false,access with { Effect="undermines" }) == ("withheld",false) &&
            CausalAssessment.Resolve("knows","uncertain",null,access) == ("uncertain",null),
            "only a relevant constraint already in force can disprove a conclusion and uncertainty cannot restore it");
    }

    private static (ImportedBook,StudioDraft) Book(Case item)
    {
        var chapters = new[] { item.First,item.Later }.Select((line,i) => new ImportedChapter(i+1,$"Day {i+1}",
            [new($"p{i+1}",i+1,i+1,line)])).ToArray();
        var source = new ImportedBook("arrival.md",ManuscriptCast.Hash(chapters),2,chapters,[]);
        List<string> names = item.Kind == "heard" ? ["Neri","Taro"] : ["Neri"];
        var draft = FullBookCompiler.CreateDraft(source,new("The arrival","Author","",names));
        var observations = chapters.Select(ch => new LiteraryObservation(ch.Number,
            new(ch.Paragraphs[0].Id,ch.Paragraphs[0].Text),
            ch.Number == 1 && item.Kind == "suspects" ? "belief" : "revelation","source","At the harbour.",
            ch.Number == 1 ? names : ["Neri"],"Neri",ch.Number == 1 ? 3 : 1)).ToArray();
        int windows = StudioSource.Windows(source).Count();
        return (source,draft with
        {
            Literary = new(1,source.Sha256,windows,windows,item.First.Length+item.Later.Length,observations),
            Cast = draft.Cast.Select(p => p with { PrivateProfile=Profile }).ToList()
        });
    }

    private static async Task InvalidEvidenceAsync(string root,ImportedBook source,StudioDraft draft,
        StudioDraft reviewed,CastProfile owner,CharacterChallenge decision)
    {
        Case[] faults =
        [
            Cases[0] with { Observed="stopped before she arrived" },
            Cases[0] with { Inferred="the sun was shining" },
            Cases[0] with { Inferred=Observation },
            Cases[0] with { Condition="it was noon" },
            Cases[0] with { Actual="it was noon" },
            Cases[0] with { Timing="whenever" },
            Cases[0] with { Mechanism="automatic" },
            Cases[0] with { Effect="proves" },
            Cases[0] with { Feasibility="certain" },
            Cases[0] with { Mechanism="" }
        ];
        foreach (var (index,fault) in faults.Index())
        {
            var changed = await CharacterStudies.EnrichAsync(draft,source,new Editor(fault),
                Path.Combine(root,$"fault-{index}"),null,default);
            var study = changed.Cast.Single(p => p.Id == owner.Id).Study!;
            Check.That(!CharacterStudies.Usable(study,0) &&
                study.Debate is { Unverified:1,Challenges:[{ Decision:"unresolved",Causality:null }] } &&
                CharacterStudies.Problems(changed,source).Count == 0,
                $"unsupported causal evidence cannot clear a challenge ({index})");
        }
        var original = owner.Study!;
        var edited = decision with { Causality=decision.Causality! with { Timing="later" } };
        var altered = original with { Debate=original.Debate! with { Challenges=[edited] } };
        var reopened = reviewed with { Cast=reviewed.Cast.Select(c => c.Id == owner.Id ? c with { Study=altered } : c).ToList() };
        Check.That(CharacterStudies.Problems(reopened,source).Count > 0,
            "an edited condition cannot silently reverse the chronology of a saved review");
    }

    private static async Task CheckSeparatePassAsync(string root,ImportedBook source,StudioDraft draft,Case item)
    {
        var folder = Path.Combine(root,"interrupted");
        using var pause = new CancellationTokenSource();
        var stopped = new Editor(item,Mode.Keys,pause);
        await Check.ThrowsAsync<OperationCanceledException>(() =>
            CharacterStudies.EnrichAsync(draft,source,stopped,folder,null,pause.Token),
            "cancelling the causal check leaves the earlier judgment ready for reuse");
        var resumed = new Editor(item,Mode.Keys);
        var result = await CharacterStudies.EnrichAsync(draft,source,resumed,folder,null,default);
        var challenge = result.Cast.Single(c => c.Name == "Neri").Study!.Debate!.Challenges.Single();
        Check.That(stopped is { Decisions:1,Assessments:1 } && resumed is { Calls:1,Decisions:0,Assessments:1 } &&
            challenge is { Decision:"withheld", Causality: { } cause } &&
            cause.Observation == resumed.ObservationPhrase && cause.Condition == resumed.ConditionPhrase &&
            cause.Conclusion == resumed.ConclusionPhrase && cause.Actual == resumed.ActualPhrase &&
            CharacterStudies.Problems(result,source).Count == 0,
            "only the interrupted assessment runs again and its keys rebind to the exact original and opposing words");
        var cached = await CharacterStudies.EnrichAsync(draft,source,StudioModelCalls.CacheOnly,folder,null,default);
        Check.That(cached.Cast.Single(c => c.Name == "Neri").Study!.Debate!.Challenges.Single() == challenge,
            "replaying a keyed assessment never substitutes labels for the original quotations");

        foreach (var mode in new[] { Mode.WrongSide,Mode.InvalidJudgment })
        {
            var reviewer = new Editor(item,mode);
            var fault = await CharacterStudies.EnrichAsync(draft,source,reviewer,Path.Combine(root,mode.ToString()),null,default);
            var study = fault.Cast.Single(c => c.Name == "Neri").Study!;
            Check.That(reviewer.Decisions == 1 && reviewer.Assessments == (mode == Mode.WrongSide ? 1 : 0) &&
                !CharacterStudies.Usable(study,0) && study.Debate is { Unverified:1,Challenges:[{ Decision:"unresolved" }] },
                "a key from the wrong passage cannot establish a condition and an invalid judgment needs no further request");
        }
    }

    private static void CheckEdition(string folder,Case item,StudioDraft draft,ImportedBook source,string actor,bool active)
    {
        var path = Path.Combine(folder,"edition");
        EditionCompiler.Write(path,"arrival","1.0","The arrival","Author",draft,source,[actor]);
        var reopened = PerspectiveEvaluation.ReadDraft(File.ReadAllBytes(Path.Combine(path,"authoring","adaptation.json")),source);
        Check.That(CharacterStudies.Problems(reopened,source).Count == 0 &&
            reopened.Cast.Single(p => p.Id == actor).Study?.Debate?.Challenges.Single().Causality?.Condition == item.Condition,
            "the private adaptation preserves the evidence supporting a causal decision");
        foreach (var file in new[] { "catalog.json","world.json","book.json" })
        {
            var text = File.ReadAllText(Path.Combine(path,file));
            Check.That(!text.Contains(Private) && !text.Contains(Profile) &&
                !text.Contains("\"causality\"",StringComparison.OrdinalIgnoreCase),
                "private causal analysis remains outside public data");
        }
        var book = new BookCatalog(path).Current("arrival");
        var opening = PreviewNavigation.Open(book,book.StartReading("as-"+actor));
        var notes = PerspectiveTimeline.For(book,opening);
        Check.That((active ? notes is [var note] && note.Kind == item.Kind : notes.Count == 0) &&
            !JsonSerializer.Serialize(notes).Contains(item.Condition,StringComparison.Ordinal),
            $"the {item.Name} opening does not disclose later evidence or convert testimony to knowledge");
    }

    private enum Mode { Literal,Keys,WrongSide,InvalidJudgment }

    private sealed class Editor(Case item,Mode mode=Mode.Literal,CancellationTokenSource? pause=null) : IStoryProvider
    {
        public bool Enabled => true;
        public int Calls { get; private set; }
        public int Decisions { get; private set; }
        public int Assessments { get; private set; }
        public string? ObservationPhrase { get; private set; }
        public string? ConclusionPhrase { get; private set; }
        public string? ConditionPhrase { get; private set; }
        public string? ActualPhrase { get; private set; }
        public Task<JsonElement?> AskStructuredAsync(StoryTask task,string prompt,object input,JsonElement schema,
            int maxTokens,CancellationToken token=default)
        {
            if (prompt.Contains("NUMA_CAUSAL_REVIEW"))
            {
                var contract = schema.GetRawText();
                string[] fields = ["assessments","causality","observation","conclusion","condition","actual","mechanism","timing","feasibility",
                    "effect","instrument","undermines","impossible","already"];
                Check.That(fields.All(name => contract.Contains($"\"{name}\"",StringComparison.Ordinal)),
                    "the provider receives the complete typed causal assessment contract");
            }
            return AskAsync(task,prompt,input,maxTokens,token);
        }

        public Task<JsonElement?> AskAsync(StoryTask task,string prompt,object input,int maxTokens,CancellationToken token=default)
        {
            Calls++;
            var request = JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
            Check.That(!request.ToString().Contains(Profile),"the model cannot read a private cast profile");
            if (prompt.Contains("NUMA_CHARACTER_OUTLOOK")) return Reply(new { rows=Array.Empty<object>() });
            if (prompt.Contains("NUMA_CHARACTER_STUDIES"))
            {
                var people = request.EnumerateArray().ToArray();
                string Id(string name) => people.Single(p => p.GetProperty("name").GetString() == name).GetProperty("actor").GetString()!;
                return Reply(new { findings=new[] { new
                {
                    actor=Id("Neri"),source=1,basis="source",statement=Private,
                    aspect=item.Kind switch { "suspects" => "belief","heard" => "disclosure",_ => "knowledge" },
                    toward=item.Kind == "heard" ? Id("Taro") : null,
                    perspective=new { item.Kind,item.Topic,item.Cue }
                } } });
            }
            if (prompt.Contains("NUMA_CHARACTER_EVIDENCE_REVIEW"))
                return Reply(new { accepted=new[] {1},uncertain=Array.Empty<int>(),perspectives=new[] {1} });
            if (prompt.Contains("NUMA_CHARACTER_CHALLENGE"))
            {
                var opposing = request.GetProperty("passages").EnumerateArray().Single(p => p.GetProperty("chapter").GetInt32() == 2);
                return Reply(new { challenges=new[] { new
                {
                    number=1,source=opposing.GetProperty("source").GetInt32(),anchor=Cases.Single(c => c.Name == item.Name).Condition,
                    alternative="Check whether the condition could already have affected the observation."
                } } });
            }
            if (prompt.Contains("NUMA_CHARACTER_ADJUDICATION"))
            {
                Decisions++;
                var valid = Cases.Single(c => c.Name == item.Name);
                return Reply(new { decisions=new[] { new
                {
                    number=mode == Mode.InvalidJudgment ? 42 : 1,support=valid.Observed,counter=valid.Condition,reason=Private,
                    factTrueThen=item.Kind == "knows" ? true : (bool?)null,decision="upheld"
                } } });
            }
            Check.That(prompt.Contains("NUMA_CAUSAL_REVIEW") && request.GetProperty("viewpoint").GetString() == "Neri",
                "the independent causal check receives this observer's evidence");
            Assessments++;
            pause?.Cancel();
            token.ThrowIfCancellationRequested();
            var dispute = request.GetProperty("disputes").EnumerateArray().Single();
            Check.That(!request.ToString().Contains(Private) && !dispute.TryGetProperty("decision",out _) &&
                !dispute.TryGetProperty("factTrueThen",out _) && !dispute.TryGetProperty("alternative",out _) &&
                dispute.GetProperty("number").GetInt32() == 1 && dispute.GetProperty("kind").GetString() == item.Kind &&
                dispute.GetProperty("quote").GetString() == item.First && dispute.GetProperty("counterexample").GetString() == item.Later,
                "the causal check sees the two sources without the prior editor's conclusion or private explanation");
            var observation = item.Observed;
            var conclusion = item.Inferred;
            var condition = item.Condition;
            var actual = item.Actual;
            if (mode is Mode.Keys or Mode.WrongSide)
            {
                var original = dispute.GetProperty("originalPhrases").EnumerateObject().ToArray();
                var later = dispute.GetProperty("opposingPhrases").EnumerateObject().ToArray();
                var reading = Select(original,item.Observed);
                var inference = Select(original,item.Inferred,reading.Name);
                var opposing = Select(later,item.Condition);
                var truth = Select(later,"midnight",opposing.Name);
                ObservationPhrase = reading.Value.GetString() ?? throw new InvalidDataException("Missing observation.");
                ConclusionPhrase = inference.Value.GetString() ?? throw new InvalidDataException("Missing conclusion.");
                ConditionPhrase = opposing.Value.GetString() ?? throw new InvalidDataException("Missing condition.");
                ActualPhrase = truth.Value.GetString() ?? throw new InvalidDataException("Missing actual time.");
                observation = reading.Name;
                conclusion = inference.Name;
                condition = mode == Mode.WrongSide ? reading.Name : opposing.Name;
                actual = truth.Name;

                static JsonProperty Select(JsonProperty[] choices,string phrase,string? except=null) =>
                    choices.Where(p => p.Name != except && p.Value.GetString()?.Contains(phrase,StringComparison.Ordinal) == true)
                        .OrderBy(p => p.Value.GetString()!.Length).First();
            }
            return Reply(new { assessments=new[] { new
            {
                number=1,causality=item.Mechanism == "" ? null : new { observation,conclusion,condition,
                    actual,item.Mechanism,item.Timing,item.Feasibility,item.Effect }
            } } });
        }
        private static Task<JsonElement?> Reply(object result) =>
            Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(result,JsonSerializerOptions.Web));
    }
}
