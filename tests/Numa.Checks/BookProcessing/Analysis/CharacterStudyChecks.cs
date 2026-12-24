using System.Text.Json;
using Numa.BookStudio;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class CharacterStudyChecks
{
    internal static async Task RunAsync()
    {
        const string opening = "Ada looked at Liv across the quay.";
        const string doubt = "Liv thought the seals belonged to the guild.";
        const string answer = "Ada told Liv whose seals they were.";
        var source = new ImportedBook("ferry.md",new string('b',64),3,[
            new(1,"The quay",[new("opening",1,1,opening)]),
            new(2,"A guess",[new("guess",2,2,doubt)]),
            new(3,"The name",[new("reply",3,3,answer)])],[]);
        var initial = FullBookCompiler.CreateDraft(source,new("The ferry","Author","1911",["Ada","Liv"]));
        var ada = initial.Cast.Single(c => c.Name == "Ada").Id;
        var liv = initial.Cast.Single(c => c.Name == "Liv").Id;
        var reading = new LiteraryReading(1,source.Sha256,3,3,opening.Length+doubt.Length+answer.Length,[
            new(3,new("reply",answer),"revelation","source","The sender identified the seals.",["Ada","Liv"],"Liv",3),
            new(1,new("opening",opening),"motive","source","An encounter on the quay.",["Ada","Liv"],"Ada",2),
            new(2,new("guess",doubt),"belief","source","A supposition.",["Liv"],"Liv",2),
            new(2,new("guess","the seals"),"choice","proposal","Ask for proof.",["Liv"],"Liv",2)]);
        var draft = initial with
        {
            Voice = null, Literary = reading,
            Cast = initial.Cast.Select(c => c with { PrivateProfile = "PRIVATE approved profile" }).ToList()
        };
        var directory = Directory.CreateTempSubdirectory("numa-character-study-");
        try
        {
            var provider = new Reviewer(ada,liv);
            var studied = await FullCastProfiles.EnrichAsync(draft,provider,directory.FullName,source:source);
            var sender = studied.Cast.Single(c => c.Id == ada);
            var recipient = studied.Cast.Single(c => c.Id == liv);
            var findings = sender.Study!.Findings;
            Check.That(provider.Calls == 2 && sender.PrivateProfile == "PRIVATE approved profile" &&
                findings.Single(f => f.Aspect == "attitude") is { Basis: "hypothesis", Chapter: 1 } &&
                findings.Single(f => f.Aspect == "disclosure").Toward == liv &&
                findings.All(f => f.Aspect != "fear") &&
                recipient.Study is { ReadMoments: 3 } && recipient.Study.Findings.Single(f => f.Aspect == "attitude").Toward == ada &&
                recipient.Study.Findings.Single(f => f.Aspect == "knowledge") is
                    { Chapter: 3, ActorObserved: true, Earlier.ParagraphId: "guess" } &&
                CharacterStudies.Problems(studied,source).Count == 0,
                "private directed judgments, later disclosure and independent criticism keep their evidence");
            var cached = await FullCastProfiles.EnrichAsync(draft,StudioModelCalls.CacheOnly,directory.FullName,source:source);
            Check.That(cached.Cast.Single(c => c.Id == ada).Study!.Findings.SequenceEqual(findings),
                "offline dossier reuse includes the independent review");
            var basis = findings.Single(f => f.Aspect == "boundary");
            bool Rejected(CharacterFinding finding) => CharacterStudies.Problems(studied with
            {
                Cast = studied.Cast.Select(c => c.Id != ada ? c :
                    c with { Study = sender.Study with { Findings = [finding] } }).ToList()
            },source).Count > 0;
            Check.That(Rejected(basis with { Toward = ada }) && Rejected(basis with { Chapter = 3 }) &&
                Rejected(basis with { Earlier = new("reply",answer) }) && Rejected(basis with { ActorObserved = false }) &&
                Rejected(basis with { Evidence = new("opening","Unwritten.") }) &&
                Rejected(findings.Single(f => f.Aspect == "disclosure") with { Aspect = "knowledge" }),
                "reopened drafts reject reversed time, missing evidence, unsupported knowledge and invalid targets");
            var prepared = await FullRoleEnrichment.EnrichAsync(studied,provider,directory.FullName,concurrency:1);
            Check.That(provider.SawFocus, "the route writer and reviewer receive a pressure at the exact actor focus");
            var edition = Path.Combine(directory.FullName,"edition");
            EditionCompiler.Write(edition,"quay","1.0","The ferry","Author",prepared,source,[ada,liv]);
            Check.That(!File.ReadAllText(Path.Combine(edition,"book.json")).Contains("PRIVATE") &&
                !File.ReadAllText(Path.Combine(edition,"catalog.json")).Contains("PRIVATE"),
                "character judgments stay in the private adaptation");
            var without = await FullCastProfiles.EnrichAsync(studied with { Literary = null },
                StudioModelCalls.CacheOnly,directory.FullName,source:source);
            Check.That(without.Cast.All(c => c.Study == null), "an earlier study cannot carry across an unreviewed source");
            var rejected = await FullCastProfiles.EnrichAsync(draft,new Reviewer(ada,liv,invalid:true),
                Path.Combine(directory.FullName,"invalid"),source:source);
            Check.That(rejected.Cast.All(c => c.Study == null), "an invalid approval cannot expose an unreviewed study");
            await LongTimelineAsync(directory.FullName);
        }
        finally { directory.Delete(true); }
    }

    private static async Task LongTimelineAsync(string cache)
    {
        var source = new ImportedBook("seals.md",new string('e',64),36,
            Enumerable.Range(1,36).Select(i => new ImportedChapter(i,$"Page {i}",
                [new($"mark-{i}",i,i,$"Ada looked at seal number {i}.")])).ToArray(),[]);
        var observations = source.Chapters.Select(ch => new LiteraryObservation(ch.Number,
            new(ch.Paragraphs[0].Id,ch.Paragraphs[0].Text),"event","source","Ada examines one seal.",["Ada"],"Ada",1)).ToArray();
        var draft = FullBookCompiler.CreateDraft(source,new("The seals","Author","1911",["Ada"])) with
        {
            Literary = new(1,source.Sha256,36,36,observations.Sum(o => o.Evidence.Quote.Length),observations)
            {
                Reviews = [new("change","arc","PRIVATE rationale",observations[27].Evidence,observations[30].Evidence,
                    "change","PRIVATE proposed comparison")]
            }
        };
        var provider = new TimelineReviewer();
        var enriched = await FullCastProfiles.EnrichAsync(draft,provider,cache,source:source);
        var study = enriched.Cast.Single(c => c.Name == "Ada").Study;
        Check.That(provider.ProfileSeen && study is { AvailableMoments: 36, ReadMoments: 24 } &&
            study.Findings.Single() is { Chapter: 31, Earlier.ParagraphId: "mark-28" } &&
            CharacterStudies.Problems(enriched,source).Count == 0,
            "distant review endpoints survive both bounded dossiers between ordinary sample positions");
    }

    private sealed class TimelineReviewer : IStoryProvider
    {
        public bool Enabled => true;
        internal bool ProfileSeen;
        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,CancellationToken token=default)
        {
            var data = JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
            Check.That(!data.ToString().Contains("PRIVATE"), "only the evidence behind a review advances to character preparation");
            if (instruction.Contains("NUMA_CHARACTER_EVIDENCE_REVIEW"))
                return Reply(new { accepted = new[] {1}, uncertain = Array.Empty<int>() });
            if (instruction.Contains("NUMA_CHARACTER_STUDIES"))
            {
                var actor = data[0];
                int Number(int chapter) => actor.GetProperty("moments").EnumerateArray()
                    .Single(m => m.GetProperty("chapter").GetInt32() == chapter).GetProperty("source").GetInt32();
                return Reply(new { findings = new[] { new { actor = actor.GetProperty("actor").GetString(),
                    source = Number(31),earlier = Number(28),aspect = "change",basis = "source",statement = "A different seal." } } });
            }
            var person = data.GetProperty("people")[0];
            var chapters = person.GetProperty("observations").EnumerateArray().Select(o => o.GetProperty("chapter").GetInt32()).ToHashSet();
            ProfileSeen = chapters.Contains(28) && chapters.Contains(31) && chapters.Count <= 12;
            return Reply(new { people = new[] { new { id = person.GetProperty("id").GetString(), motivation = "", profile = "",
                phases = Array.Empty<object>() } } });
        }
    }

    private sealed class Reviewer(string ada,string liv,bool invalid=false) : IStoryProvider
    {
        public bool Enabled => true;
        internal int Calls;
        internal bool SawFocus;

        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,CancellationToken token=default)
        {
            Calls++;
            var data = JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
            if (instruction.Contains("NUMA_CHARACTER_STUDIES"))
            {
                Check.That(data.EnumerateArray().Single(p => p.GetProperty("actor").GetString() == ada)
                    .GetProperty("moments").GetArrayLength() == 2 && !data.ToString().Contains("PRIVATE"),
                    "the analyst receives only local manuscript evidence");
                return Reply(new { findings = new object[]
                {
                    new { actor = ada,source = 1,aspect = "boundary",basis = "inference",statement = "PRIVATE limit" },
                    new { actor = ada,source = 1,aspect = "attitude",toward = liv,basis = "inference",statement = "PRIVATE uncertain" },
                    new { actor = liv,source = 1,aspect = "attitude",toward = ada,basis = "inference",statement = "PRIVATE trust" },
                    new { actor = ada,source = 2,aspect = "disclosure",toward = liv,basis = "source",statement = "PRIVATE admission" },
                    new { actor = liv,source = 3,aspect = "knowledge",earlier = 2,basis = "source",statement = "PRIVATE confirmation" },
                    new { actor = ada,source = 1,aspect = "fear",basis = "inference",statement = "PRIVATE unsupported" }
                } });
            }
            if (instruction.Contains("NUMA_CHARACTER_EVIDENCE_REVIEW"))
                return Reply(new { accepted = new[] {1,3,4,5}, uncertain = new[] {invalid ? 4 : 2} });
            Check.That(!data.ToString().Contains("PRIVATE"), "private labels stay out of role prompts");
            var scenes = data.GetProperty("scenes").EnumerateArray().ToArray();
            foreach (var scene in scenes)
            {
                var pressures = scene.GetProperty("pressures");
                if (pressures.GetArrayLength() == 0) continue;
                Check.That(pressures.GetArrayLength() == 1 && scene.GetProperty("actorId").GetString() == ada &&
                    scene.GetProperty("paragraphId").GetString() == "opening" &&
                    pressures[0].GetProperty("aspect").GetString() == "boundary",
                    "only the relevant actor and scene carry a supported prompt angle");
                SawFocus = true;
            }
            var ids = scenes.Select(s => s.GetProperty("id").GetInt32()).ToArray();
            return task == StoryTask.Prose
                ? Reply(new { scenes = ids.Select(id => new { id,quiet = true,choices = Array.Empty<object>() }) })
                : Reply(new { approved = ids });
        }

    }

    private static Task<JsonElement?> Reply(object value) =>
        Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(value));
}
