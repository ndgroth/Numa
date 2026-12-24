using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class PerspectiveRewriteChecks
{
    private const string First = "Ada looked at the enamel clock";
    private const string Second = "above the bench";
    private const string Opening = First + " " + Second + ".";
    private const string Source = Opening + " One of the numerals was chipped.";
    private const string Note = "PRIVATE editorial assessment";

    internal static async Task RunAsync()
    {
        var source = new ImportedBook("workroom.md","workroom",1,
            [new(1,"The workroom",[new("opening",1,1,Source)])],[]);
        var draft = FullBookCompiler.CreateDraft(source,new("The workroom","Author","1911",["Ada"]));
        var actor = draft.Cast.Single(p => p.Name == "Ada").Id;
        AdaptedScene Role(StudioDraft book) => book.Scenes.Single(s => s.Viewpoint == actor);
        LiteraryObservation Observation(string text) => new(1,new("opening",text),"clue","source",Note,["Ada"],"Ada",3);
        draft = draft with
        {
            Voice = null, Cast = draft.Cast.Select(c => c with { PrivateProfile=Note }).ToList(),
            Literary = new(1,source.Sha256,1,1,Source.Length,
                [Observation(First),Observation(Second),Observation("One of the numerals was chipped")])
        };
        var folder = Directory.CreateTempSubdirectory("numa-perspective-rewrite-");
        try
        {
            const string changed = "Ada glanced up at a clock.";
            var old = await FullRoleEnrichment.EnrichAsync(draft,new Writer(changed),folder.FullName);
            Check.That(Role(old).RoleEnriched && Role(old).Passage == changed,
                "ordinary scene rewrites still work without an approved passage");
            var writer = new Writer(Source);
            var studied = await FullCastProfiles.EnrichAsync(draft,writer,folder.FullName,source:source);
            var rewritten = await FullRoleEnrichment.EnrichAsync(studied,writer,folder.FullName);
            Check.That(Role(studied).Passage == Opening && writer.Preserved && Role(rewritten).RoleEnriched &&
                Role(rewritten).Passage == Source, "the new evidence invalidates only the affected rewrite checkpoint");
            var resumed = await FullRoleEnrichment.EnrichAsync(studied,StudioModelCalls.CacheOnly,folder.FullName);
            Check.That(Role(resumed).Passage == Source,"approved source words survive offline checkpoint reuse");
            var path = Path.Combine(folder.FullName,"edition");
            EditionCompiler.Write(path,"workroom","1.0","Workroom","Author",resumed,source,[actor]);
            var published = StoryPackage.Load(path).Book;
            Check.That(published.Scenes.SelectMany(s => s.Perspectives).Select(p => p.Quote).SequenceEqual([First,Second]),
                "only citations already visible and anchored on the generated character route survive publication");
            string[] unsafeEdits = [changed, Opening + " " + Opening, Second + ". " + First + "."];
            foreach (var (index,passage) in unsafeEdits.Index())
            {
                var invalid = await FullRoleEnrichment.EnrichAsync(studied,new Writer(passage),
                    Path.Combine(folder.FullName,index.ToString()),maxAttempts:1);
                Check.That(!Role(invalid).RoleEnriched && Role(invalid).Passage == Opening,
                    "dropping, duplicating or reordering protected phrases leaves the original passage intact");
            }
            var dense = studied with { Scenes = studied.Scenes.Select(s => s.Viewpoint == actor
                ? s with { Passage=Source, Evidence=[new("opening",Source)] } : s).ToList() };
            var unused = new Writer(changed);
            var retained = await FullRoleEnrichment.EnrichAsync(dense,unused,folder.FullName);
            Check.That(unused.Calls == 0 && Role(retained) == Role(dense),
                "three approved quotations keep the original scene without asking the model to reproduce it");
        }
        finally { folder.Delete(true); }
    }

    private sealed class Writer(string passage) : IStoryProvider
    {
        public bool Enabled => true;
        public int Calls { get; private set; }
        public bool Preserved { get; private set; }

        public Task<JsonElement?> AskAsync(StoryTask task,string prompt,object input,int maxTokens,CancellationToken token=default)
        {
            Calls++;
            static Task<JsonElement?> Reply(object value) =>
                Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(value,JsonSerializerOptions.Web));
            var data = JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
            if (prompt.Contains("NUMA_CHARACTER_STUDIES"))
                return Reply(new { findings = new[] { "enamel clock","bench","numerals" }.Select((topic,index) => new
                {
                    actor=data[0].GetProperty("actor").GetString(), source=index+1, aspect="knowledge", basis="source",
                    statement=Note, perspective=new { kind="knows",topic,
                        cue=data[0].GetProperty("moments")[index].GetProperty("quote").GetString() }
                }) });
            if (prompt.Contains("NUMA_CHARACTER_EVIDENCE_REVIEW"))
                return Reply(new { accepted=new[] { 1,2,3 }, uncertain=Array.Empty<int>(), perspectives=new[] { 1,2,3 } });
            Check.That(!data.ToString().Contains(Note) && !data.ToString().Contains("\"knows\"") &&
                !data.ToString().Contains("\"perspective\""),"no private study or classification goes to the route writers");
            if (prompt.Contains("NUMA_ROLE_CHOICE_REVIEW")) return Reply(new { approved=Array.Empty<string>() });
            var scene = data.GetProperty("scenes")[0];
            int id = scene.GetProperty("id").GetInt32();
            if (task != StoryTask.Prose) return Reply(new { approved=new[] { id } });
            Preserved = scene.GetProperty("keep").EnumerateArray().Select(e => e.GetString()).SequenceEqual([First,Second]);
            return Reply(new { scenes=new[] { new { id,title="The clock",passage,anchor="focus",trait="",choices=new[]
            {
                new { label="Listen for the tick",outcome="The ticking was faint." },
                new { label="Look at the hands",outcome="The hands moved." }
            } } } });
        }
    }
}
