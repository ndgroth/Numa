using System.Text.Json;
using Numa.BookStudio;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class CharacterChallengeChecks
{
    private const string First = "Corin recognized the blue pennant as a distress signal.";
    private const string Other = "Alda saw a coded note under the mooring post.";
    private const string Correction = "Corin saw that the blue pennant had always meant quarantine.";
    private const string Change = "Corin saw that the blue pennant now meant quarantine under the new rules.";
    private const string Context = "Corin saw that the blue pennant meant quarantine only on the far bank.";
    private const string Withdrawal = "Corin saw the blue pennant meant quarantine and withdrew his claim of distress.";
    private const string Topic = "blue pennant";
    private const string Profile = "PRIVATE background from the cast register.";
    private const string Statement = "PRIVATE first interpretation of the signal.";
    private const string Alternative = "Corin may have confused the signals from the outset.";
    private const string Reason = "The later account explicitly corrects the earlier reading.";
    private const string NewRule = "The rule changed after the first crossing.";
    private const string SameRule = "A rule for the opposite bank leaves this signal intact.";

    private const int DistantChapter = 37;
    private enum Trial
    {
        Correction,Change,Context,Doubt,BadSupport,BadCounter,NoVerdict,Duplicate,InvalidAnchor,Distant,Retract,
        FalseAtTime,UnknownAtTime,ReversedProof
    }

    internal static async Task RunAsync()
    {
        var root = Directory.CreateTempSubdirectory("numa-challenges-");
        try
        {
            foreach (var trial in Enum.GetValues<Trial>())
            {
                var (draft,source) = SignalBook(trial);
                var folder = Path.Combine(root.FullName,trial.ToString());
                var provider = new Examiner(trial);
                var result = await CharacterStudies.EnrichAsync(draft,source,provider,folder,null,default);
                var study = Owner(result);
                var debate = study.Debate!;
                if (trial == Trial.Distant)
                {
                    Check.That(study is { ReadMoments:24, AvailableMoments:41, Findings.Count:1 } &&
                        debate.Challenges is [{ CounterChapter:DistantChapter, Decision:"withheld" }] &&
                        !CharacterStudies.Usable(study,0) && CharacterStudies.Problems(result,source).Count == 0,
                        "review searches beyond the sampled study and validates a distant, low-priority contradiction");
                    var reused = await CharacterStudies.EnrichAsync(draft,source,StudioModelCalls.CacheOnly,folder,null,default);
                    Check.That(Owner(reused).Debate!.Challenges.SequenceEqual(debate.Challenges),
                        "the complete history supports a cached objection outside the first study");
                    continue;
                }
                if (trial == Trial.Retract)
                {
                    Check.That(study.Findings is [var first,{ Perspective.Kind:"retracts" } later] &&
                        later.Earlier == first.Evidence && debate.Challenges is [{ Decision:"withheld" }] &&
                        !CharacterStudies.Usable(study,0) && !CharacterStudies.Usable(study,1) &&
                        !CharacterStudies.UsableFindings(study).Any() &&
                        CharacterStudies.Problems(result,source).Count == 0,
                        "withholding the sole earlier position also blocks a withdrawal dependent upon it");
                    var cast = result.Cast.ToDictionary(c => c.Id);
                    var actor = cast.Values.Single(c => c.Name == "Corin");
                    Check.That(EditionCompiler.PerspectiveBindings(result,[actor.Id],cast).Count == 0,
                        "a withdrawal cannot put the unsupported position back into a later scene");
                    continue;
                }
                bool submitted = trial is not (Trial.Duplicate or Trial.InvalidAnchor);
                Check.That(study is { Findings.Count:2, Debate.Considered:>0 } &&
                    study.Version == (submitted ? 5 : 4) && debate.Version == (submitted ? 2 : 1) &&
                    provider.Searches == 1 && CharacterStudies.Problems(result,source).Count == 0 &&
                    study.Findings[0] is { Statement:Statement, Perspective.Kind:"knows" } &&
                    CharacterStudies.Usable(study,1), "private review preserves the original claim and the independent later evidence");
                if (trial is Trial.Duplicate or Trial.InvalidAnchor)
                {
                    Check.That(debate.Challenges.Count == 0 && debate.Unverified > 0 && provider.Judgments == 0 &&
                        CharacterStudies.Usable(study,0), "unverifiable objections cannot veto an earlier approval");
                    continue;
                }

                bool retained = trial is Trial.Change or Trial.Context;
                var challenge = debate.Challenges.Single();
                var expected = trial switch
                {
                    Trial.Change => "changed", Trial.Context => "upheld", Trial.Doubt or Trial.UnknownAtTime => "uncertain",
                    Trial.Correction or Trial.FalseAtTime => "withheld", _ => "unresolved"
                };
                Check.That(provider.Judgments == 1 && challenge is { Finding:0, CounterChapter:3, Alternative:Alternative } &&
                    challenge.Counterexample == study.Findings[1].Evidence && challenge.Decision == expected &&
                    CharacterStudies.Usable(study,0) == retained,
                    $"the {trial} verdict controls only its disputed finding");
                var replay = await CharacterStudies.EnrichAsync(draft,source,StudioModelCalls.CacheOnly,folder,null,default);
                Check.That(Owner(replay).Debate!.Challenges.SequenceEqual(debate.Challenges),
                    "offline reuse preserves the full decision including any unresolved challenge");
                if (trial is Trial.Change or Trial.Correction or Trial.NoVerdict)
                    VerifyPackage(result,source,folder,retained);
                if (trial == Trial.Correction)
                {
                    RejectEdits(result,source);
                    CheckEditorialEffects(study);
                }
            }
            await ResumeAsync(root.FullName);
            await LegacyAsync(root.FullName);
            Console.WriteLine("Passed counterevidence, source-bound decisions, change over time, privacy, withdrawal and resume.");
        }
        finally { root.Delete(true); }
    }

    private static CharacterStudy Owner(StudioDraft draft) => draft.Cast.Single(p => p.Name == "Corin").Study!;

    private static void CheckEditorialEffects(CharacterStudy study)
    {
        // The same reviewed position can influence both a viewpoint rewrite
        // and a companion's answer. Exercise both downstream projections.
        var claim = study.Findings[0] with { Aspect="attitude",Basis="inference",Toward="listener",
            Perspective=null,Aim="protect" };
        var scene = new AdaptedScene(1,1,"observer","The bank","Bank",First,["listener"],[],[claim.Evidence],[],[]);
        var reverse = scene with { Viewpoint="listener",Present=["observer"],
            Participants=[new("observer",true,null,[claim.Evidence]) { CanConverse=true }] };
        var speaker = new CastProfile("observer","Corin",[],"","",Profile,[]);
        var baseline = new CharacterStudy(2,2,2,[claim]);
        foreach (var active in new[] { true,false })
        {
            var actor = speaker with { Study=active ? baseline : study with { Findings=[claim] } };
            var cast = new Dictionary<string,CastProfile> { [actor.Id]=actor };
            Check.That((CharacterStudies.AtFocus(actor,scene).Length == 1) == active &&
                (CharacterStudies.Policies(reverse,cast) is { Count:1 }) == active,
                "withheld attitudes cannot influence an opening or an improvised response");
        }
    }

    private static (StudioDraft Draft,ImportedBook Source) SignalBook(Trial trial)
    {
        string[] lines = trial == Trial.Distant
            ? Enumerable.Range(1,42).Select(i => i switch
            {
                1 => First, 2 => Other, DistantChapter => Correction, _ => $"Corin walked along pier number {i}."
            }).ToArray()
            : [First,Other,Later(trial)];
        var chapters = lines.Select((line,i) => new ImportedChapter(i+1,$"Signal {i+1}",
            [new($"p{i+1}",i+1,i+1,line)])).ToArray();
        var source = new ImportedBook("signal.md",new string('b',64),chapters.Length,chapters,[]);
        var draft = FullBookCompiler.CreateDraft(source,new("The signal","Author","",["Corin","Alda"]));
        var observations = chapters.Select(ch =>
        {
            var owner = ch.Number == 2 ? "Alda" : "Corin";
            var paragraph = ch.Paragraphs.Single();
            return new LiteraryObservation(ch.Number,new(paragraph.Id,paragraph.Text),"revelation","source",
                "An observation at the crossing.",[owner],owner,trial == Trial.Distant && ch.Number > 2 ? 1 : 3);
        }).ToArray();
        int windows = StudioSource.Windows(source).Count();
        return (draft with
        {
            Literary = new(1,source.Sha256,windows,windows,lines.Sum(s => (long)s.Length),observations),
            Cast = draft.Cast.Select(c => c with { PrivateProfile=Profile }).ToList()
        },source);
    }

    private static string Later(Trial trial) => trial switch
    {
        Trial.Context => Context,
        Trial.Change => Change,
        Trial.Retract => Withdrawal,
        _ => Correction
    };

    private static void VerifyPackage(StudioDraft draft,ImportedBook source,string folder,bool retained)
    {
        var path = Path.Combine(folder,"edition");
        var actor = draft.Cast.Single(p => p.Name == "Corin").Id;
        EditionCompiler.Write(path,"signal","1.0","The signal","Author",draft,source,[actor]);
        foreach (var file in new[] { "catalog.json","world.json","book.json" })
        {
            var text = File.ReadAllText(Path.Combine(path,file));
            Check.That(new[] { Profile,Statement,Alternative,Reason,NewRule,SameRule }.All(p => !text.Contains(p,StringComparison.Ordinal)),
                "private profiles, challenges and arguments stay out of public packages");
        }
        var reopened = PerspectiveEvaluation.ReadDraft(File.ReadAllBytes(Path.Combine(path,"authoring","adaptation.json")),source);
        Check.That(Owner(reopened).Debate!.Challenges.SequenceEqual(Owner(draft).Debate!.Challenges) &&
            CharacterStudies.Problems(reopened,source).Count == 0,
            "the private authoring record preserves both citations and the verdict after reopening");
        var book = new BookCatalog(path).Current("signal");
        var rows = book.Book.Scenes.SelectMany(s => s.Perspectives).ToArray();
        var opening = PreviewNavigation.Open(book,book.StartReading("as-"+actor));
        var notes = PerspectiveTimeline.For(book,opening);
        Check.That(rows.Length == (retained ? 2 : 1) && rows.Any(r => r.Quote == source.Chapters[^1].Paragraphs[0].Text &&
                r.EarlierSceneId == null && r.EarlierIndex == null) &&
            rows.Any(r => r.Quote == First) == retained && notes.Any(n => n.Text == First) == retained &&
            !JsonSerializer.Serialize(notes).Contains("quarantine",StringComparison.Ordinal),
            "an adjudication can withhold an unsupported label without adding future evidence to the opening");
    }

    private static void RejectEdits(StudioDraft draft,ImportedBook source)
    {
        var study = Owner(draft);
        var debate = study.Debate!;
        var challenge = debate.Challenges.Single();
        void Invalid(CharacterDebate changed)
        {
            var edited = draft with { Cast = draft.Cast.Select(c => c.Name != "Corin" ? c :
                c with { Study=study with { Debate=changed } }).ToList() };
            Check.That(CharacterStudies.Problems(edited,source).Count > 0,"reopened decisions must still match their cited evidence");
        }
        Invalid(debate with { Version=1 });
        Invalid(debate with { Challenges=[challenge,challenge] });
        Invalid(debate with { Challenges=[challenge with { Finding=17 }] });
        Invalid(debate with { Challenges=[challenge with { CounterChapter=1 }] });
        Invalid(debate with { Challenges=[challenge with { CounterChapter=2,Counterexample=new("p2",Other) }] });
        Invalid(debate with { Challenges=[challenge with { Decision="invented" }] });
        Invalid(debate with { Challenges=[challenge with { Decision="upheld" }] });
    }

    private static async Task ResumeAsync(string root)
    {
        var (draft,source) = SignalBook(Trial.Change);
        var folder = Path.Combine(root,"paused");
        using var stop = new CancellationTokenSource();
        var interrupted = new Examiner(Trial.Change,stop);
        await Check.ThrowsAsync<OperationCanceledException>(() =>
            CharacterStudies.EnrichAsync(draft,source,interrupted,folder,null,stop.Token),
            "cancellation during the final judgment is not an implicit decision");
        var resume = new Examiner(Trial.Change);
        var result = await CharacterStudies.EnrichAsync(draft,source,resume,folder,null,default);
        Check.That(interrupted is { Searches:1,Judgments:1 } && resume is { Calls:2,Judgments:1 } &&
            Owner(result).Debate?.Challenges.Single().Decision == "changed",
            "resuming reuses the supported challenge and completes the judgment and causal check");
    }

    private static async Task LegacyAsync(string root)
    {
        var (draft,source) = SignalBook(Trial.Change);
        var folder = Path.Combine(root,"legacy");
        using var stop = new CancellationTokenSource();
        var paused = new Examiner(Trial.Change,stop);
        await Check.ThrowsAsync<OperationCanceledException>(() =>
            CharacterStudies.EnrichAsync(draft,source,paused,folder,null,stop.Token),
            "capture the earlier contract's unchanged adjudication input");
        var cache = new StudioModelCalls(StudioModelCalls.CacheOnly,Path.Combine(folder,"studies-v2"));
        await cache.SaveCheckpointAsync("character adjudication",StoryTask.Reasoning,
            CharacterStudies.LegacyAdjudicationPrompt,paused.AdjudicationInput!,
            new { decisions=new[] { new { number=1, support="distress signal",counter="meant quarantine",
                reason=NewRule,factTrueThen=true,decision="changed" } } },default);
        var reuse = new Examiner(Trial.Change);
        var resumed = await CharacterStudies.EnrichAsync(draft,source,reuse,folder,null,default);
        var original = Owner(resumed);
        Check.That(reuse.Calls == 0 && original is { Version:4,Debate:{ Version:1,
            Challenges:[{ Decision:"changed",Causality:null }] } } &&
            !JsonSerializer.Serialize(original).Contains("Causality",StringComparison.Ordinal) &&
            CharacterStudies.Usable(original,0) && CharacterStudies.Problems(resumed,source).Count == 0,
            "a version 4 decision stays valid without adding causal claims or repeating a paid judgment");
        VerifyPackage(resumed,source,folder,true);
    }

    private sealed class Examiner(Trial trial,CancellationTokenSource? stop=null) : IStoryProvider
    {
        public bool Enabled => true;
        internal int Calls,Searches,Judgments;
        internal object? AdjudicationInput { get; private set; }

        public Task<JsonElement?> AskAsync(StoryTask task,string prompt,object input,int maxTokens,CancellationToken token=default)
        {
            Calls++;
            var data = JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
            if (prompt.Contains("NUMA_CHARACTER_OUTLOOK")) return Reply(new { rows=Array.Empty<object>() });
            if (prompt.Contains("NUMA_CHARACTER_STUDIES"))
            {
                var person = data.EnumerateArray().SingleOrDefault(p => p.GetProperty("name").GetString() == "Corin");
                if (person.ValueKind == JsonValueKind.Undefined) return Reply(new { findings=Array.Empty<object>() });
                var moments = person.GetProperty("moments").EnumerateArray().ToArray();
                if (trial == Trial.Distant)
                    Check.That(moments.All(m => m.GetProperty("chapter").GetInt32() != DistantChapter),
                        "the original study has no access to the distant contradiction");
                return Reply(new { findings=moments.Where(m => trial != Trial.Distant ||
                    m.GetProperty("chapter").GetInt32() == 1).Select(m =>
                {
                    bool later = m.GetProperty("chapter").GetInt32() != 1;
                    bool retract = later && trial == Trial.Retract;
                    return new
                    {
                        actor=person.GetProperty("actor").GetString(),source=m.GetProperty("source").GetInt32(),
                        basis="source",aspect=retract ? "change" : "knowledge",statement=Statement,
                        earlier=later && trial is Trial.Correction or Trial.Retract ? 1 : (int?)null,
                        perspective=new { kind=retract ? "retracts" : "knows",topic=Topic,
                            cue=retract ? "withdrew" : later ? "saw" : "recognized" }
                    };
                }) });
            }
            if (prompt.Contains("NUMA_CHARACTER_EVIDENCE_REVIEW"))
            {
                int[] selected = trial==Trial.Distant ? [1] : [1,2];
                return Reply(new { accepted=selected,uncertain=Array.Empty<int>(),perspectives=selected });
            }
            Check.That(task == StoryTask.Reasoning && data.GetProperty("viewpoint").GetString() == "Corin" &&
                !data.ToString().Contains(Profile) && !data.ToString().Contains(Statement) && !data.ToString().Contains(Other),
                "only evidence from the reviewed actor reaches the challenge and adjudication");
            if (prompt.Contains("NUMA_CHARACTER_CHALLENGE"))
            {
                Searches++;
                var target = data.GetProperty("findings").EnumerateArray().Single(f => f.GetProperty("quote").GetString() == First);
                var passages = data.GetProperty("passages");
                Check.That(passages.GetArrayLength() <= 20,"the search sends a bounded excerpt of a long history");
                var counter = passages.EnumerateArray().Single(p => p.GetProperty("quote").GetString() == Later(trial));
                var objection = new
                {
                    number=target.GetProperty("number").GetInt32(),source=counter.GetProperty("source").GetInt32(),
                    anchor=trial == Trial.InvalidAnchor ? "not in the text" : "meant quarantine",alternative=Alternative
                };
                return Reply(new { challenges=trial==Trial.Duplicate ? new[] { objection,objection } : new[] { objection } });
            }

            if (prompt.Contains("NUMA_CAUSAL_REVIEW"))
            {
                Check.That(!data.ToString().Contains(Alternative) && !data.ToString().Contains(Reason),
                    "the independent reconstruction never sees the argument or verdict");
                return Reply(new { assessments=new[] { new
                {
                    number=1, causality=new
                    {
                        observation="recognized the blue pennant",conclusion="a distress signal",condition="meant quarantine",
                        mechanism="other",timing=trial == Trial.Change ? "later" : "already",feasibility="possible",
                        effect=trial switch
                        {
                            Trial.Doubt or Trial.UnknownAtTime => "undermines", Trial.Context => "independent", _ => "contradicts"
                        }
                    }
                } } });
            }
            Check.That(prompt.Contains("NUMA_CHARACTER_ADJUDICATION"),"unexpected additional analysis stage");
            Judgments++;
            AdjudicationInput=input;
            stop?.Cancel();
            token.ThrowIfCancellationRequested();
            var dispute = data.GetProperty("disputes").EnumerateArray().Single();
            Check.That(dispute.GetProperty("quote").GetString() == First &&
                dispute.GetProperty("counterexample").GetString() == Later(trial) &&
                dispute.GetProperty("alternative").GetString() == Alternative,
                "the final reader is given both passages and the competing interpretation");
            if (trial == Trial.NoVerdict) return Task.FromResult<JsonElement?>(null);
            return Reply(new { decisions = new[] { new
            {
                number=dispute.GetProperty("number").GetInt32(),
                factTrueThen=trial == Trial.UnknownAtTime ? (bool?)null : trial is Trial.Change or Trial.Context or Trial.Doubt,
                decision=trial switch { Trial.Change or Trial.FalseAtTime => "changed",Trial.Doubt => "uncertain",
                    Trial.Context or Trial.UnknownAtTime => "upheld",_ => "withheld" },
                support=trial switch { Trial.BadSupport => "nonexistent",Trial.ReversedProof => "meant quarantine",_ => "distress signal" },
                counter=trial switch { Trial.BadCounter => "nonexistent",Trial.ReversedProof => "distress signal",_ => "meant quarantine" },
                reason=trial switch { Trial.Change => NewRule, Trial.Context => SameRule, _ => Reason }
            } } });
        }

        private static Task<JsonElement?> Reply(object result) =>
            Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(result,JsonSerializerOptions.Web));
    }
}
