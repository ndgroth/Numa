using Numa.Core;
using Numa.BookStudio;
using Numa.Web.Services;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Numa.Checks;

internal static partial class InfluenceStudyChecks
{
    private static async Task CheckRolesAsync(string root,ImportedBook source,StudioDraft draft,
        IReadOnlyDictionary<string,string> ids)
    {
        // Use the same reviewed findings with explicit source passages for both
        // roles, isolating binding and disclosure from scene-writing quality.
        var roles = draft.Scenes.Where(s => s.Viewpoint == FullBookCompiler.BaselineId).ToList();
        foreach (var (index,line) in Lines.Index())
        {
            var chapter = index+1;
            var citation = new StudioEvidence($"p{chapter}",line.Text);
            var peer = line.Observer == "Niko" ? "Mara" : "Niko";
            roles.Add(new(chapter*100+1,chapter,ids[line.Observer],$"Day {chapter}","The harbour",line.Text,
                [ids[peer]],[],[citation],[],[new($"Continue as {line.Observer}","The moment passes.","",null,null,"","")])
                { SourceContext=line.Text });
        }
        var reviewed = draft with { Scenes=roles };
        string[] actors = [ids["Mara"],ids["Niko"],ids["Tavi"]];
        var path = Path.Combine(root,"role-scenes");
        EditionCompiler.Write(path,"crossing","1.0","The crossing","Writer",reviewed,source,actors);
        var published = new BookCatalog(path).Current("crossing");
        var book = published.Book;
        var origin = book.Scenes.Single(s => s.Perspectives.Any(p => p.Kind == "pretends"));
        var suspicion = book.Scenes.Single(s => s.Perspectives.Any(p => p.Kind == "suspects-exposure"));
        var trust = book.Scenes.Single(s => s.Perspectives.Any(p => p.Kind == "trust-falls"));
        var exposure = suspicion.Perspectives.Single();
        Check.That(book.FormatVersion == BookEdition.InfluenceFormat &&
            origin.ViewpointId == ids["Mara"] && suspicion.ViewpointId == origin.ViewpointId &&
            exposure.EarlierSceneId == origin.Id && exposure.EarlierIndex == 0 && exposure.TowardId == ids["Niko"] &&
            trust.ViewpointId == ids["Niko"] && trust.Perspectives.Single().TowardId == ids["Mara"] &&
            book.Scenes.SelectMany(s => s.Perspectives).Count() == 3,
            "only the observer's own visible change in trust or suspicion travels to the role");

        SavedRun Open(string name) => PreviewNavigation.Open(published,published.StartReading("as-"+ids[name]));
        async Task<SavedRun> Next(SavedRun run)
        {
            var choice = StoryEngine.Available(book,run.State).Single(ReadingControls.Continue);
            return await PreviewNavigation.AdvanceAsync(published,run,choice.Id,null,() => null);
        }
        var first = Open("Mara");
        var second = await Next(first);
        var reloaded = JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(second))!;
        var unconfirmed = second with { State=second.State with
            { Turns=second.State.Turns.Select(t => t with { ObservedPerspectives=0 }).ToList() } };
        Check.That(PerspectiveTimeline.For(published,first) is [{Kind:"pretends"}] &&
            PerspectiveTimeline.For(published,reloaded) is [{ Kind:"suspects-exposure",Other:"Niko" },{Kind:"pretends"}] &&
            PerspectiveTimeline.For(published,unconfirmed).Count == 0,
            "the named speaker must witness the original attempt to carry its later exposure across a reload");
        var hearer = Open("Niko");
        Check.That(PerspectiveTimeline.For(published,hearer).Count == 0,"no private intent or future trust on receipt");
        while (hearer.State.SceneId != trust.Id && hearer.State.Revision < Lines.Length) hearer = await Next(hearer);
        Check.That(PerspectiveTimeline.For(published,hearer) is [{ Kind:"trust-falls",Other:"Mara" }] &&
            PerspectiveTimeline.For(published,Open("Tavi")).Count == 0,
            "the beneficiary cannot inherit either person's reactions");
        var changed = reviewed with { Scenes=roles.Select(s => s.Viewpoint == ids["Mara"] && s.Chapter == 1
            ? s with { Passage="Mara stood at the jetty." } : s).ToList() };
        Check.That(EditionCompiler.PerspectiveBindings(changed,actors,changed.Cast.ToDictionary(c => c.Id))
            .Values.SelectMany(v => v).All(p => !PerspectiveEvidence.Exposure(p.Kind)),
            "a revised opening cannot leave an orphaned exposure");
        var unresolved = reviewed with { Scenes=roles.Select(s => s.Chapter > 1 && s.Viewpoint != FullBookCompiler.BaselineId
            ? s with { Passage="The jetty fell silent." } : s).ToList() };
        var partial = Path.Combine(root,"opening-only");
        EditionCompiler.Write(partial,"crossing","1.0","The crossing","Writer",unresolved,source,actors);
        var openEnded = new BookCatalog(partial).Current("crossing").Book;
        Check.That(openEnded.FormatVersion == BookEdition.InfluenceFormat &&
            openEnded.Scenes.SelectMany(s => s.Perspectives).Single().Kind == "pretends",
            "an approved cover remains open to feedback when later quotations are absent from the role scenes");
        var world = File.ReadAllBytes(Path.Combine(path,"world.json"));
        void Reject(Action<JsonObject,JsonObject> edit)
        {
            var data = JsonNode.Parse(File.ReadAllBytes(Path.Combine(path,"book.json")))!.AsObject();
            var row = data["scenes"]!.AsArray().Single(s => s!["id"]!.GetValue<string>() == suspicion.Id)!
                ["perspectives"]![0]!.AsObject();
            edit(data,row);
            Check.Throws<BookValidationException>(() => StoryPackage.Load(JsonSerializer.SerializeToUtf8Bytes(data),world),
                "a substituted role, version or missing link must be rejected");
        }
        Reject((edition,_) => edition["formatVersion"] = BookEdition.PerspectiveFormat);
        Reject((_,row) => row["earlierSceneId"] = trust.Id);
        Reject((_,row) => { row.Remove("earlierIndex"); row.Remove("earlierSceneId"); });
    }

    private static readonly Line[] Archive =
    [
        new("Lena","Lena told Davi the east archive was closed, although she was lying.","","","lying"),
        new("Davi","Davi heard Lena say the east archive was closed.","response","heard","heard Lena"),
        new("Davi","Davi looked at Lena without saying a word about the east archive.","","",""),
        new("Bram","Bram walked past Davi and the east archive on his way home.","","",""),
        new("Davi","Davi saw people inside the east archive and rejected Lena's claim.","response","rejected","rejected"),
        new("Lena","Lena knew Davi had discovered her lie about the east archive.","awareness","knows","knew Davi"),
        new("Lena","Lena admitted to Davi that she had lied about the east archive.","adaptation","admits","admitted"),
        new("Davi","Davi trusted Lena more after her admission about the east archive.","trust","rose","trusted Lena more")
    ];

    // Test social interpretation alone, or include discovery from the raw
    // source. In discovery mode no draft or answer key goes to the model.
    internal static async Task LocalAsync(string model,bool holdout,bool discover,bool attributed)
    {
        var lines = holdout ? Archive : Lines;
        var topic = holdout ? "east archive" : Topic;
        var goal = holdout ? "the east archive was closed" : Goal;
        var (source,draft) = Crossing(lines);
        using var http = LiteraryAudit.LocalClient();
        var installed = await OllamaStoryEmbeddings.InstalledAsync(http,model);
        var local = new LiteraryAudit.LocalAnalysis(http,installed.Name);
        var root = Directory.CreateTempSubdirectory("numa-influence-audit-");
        try
        {
            var studied = discover ? await PerspectiveEvaluation.DiscoverAsync(source,local,root.FullName) :
                await CharacterStudies.EnrichAsync(draft,source,attributed ? new AttributedAudit(local) :
                    new SocialAudit(local,lines[0],topic),root.FullName,null,default);
            Check.That(CharacterStudies.Problems(studied,source).Count == 0,"valid social study");
            var review = studied.Literary!.Influence;
            var names = ManuscriptCast.UniqueNames(studied.Cast.Where(c => c.Id != FullBookCompiler.BaselineId).ToArray());
            string? Id(string person) => names.GetValueOrDefault(StudioSource.Key(person))?.Id;
            var episodes = review?.Episodes ?? [];
            var matches = episodes.Where(e => e.ActorId == Id(lines[0].Observer) &&
                e.RecipientId == Id(lines[1].Observer) && e.Attempt.Chapter == 1).ToArray();
            var episode = matches.Length == 1 ? matches[0] : null;
            if (attributed || discover)
            {
                if (attributed) Console.WriteLine("Supplied attributions with no general character reply.");
                foreach (var actor in studied.Cast)
                    foreach (var finding in CharacterStudies.UsableFindings(actor.Study))
                        Console.WriteLine($"Approved {actor.Name} · section {finding.Chapter} · {finding.Aspect} · " +
                            $"{finding.Perspective?.Kind} · {finding.Perspective?.Topic}");
            }
            if (discover)
            {
                var reading = studied.Literary;
                Console.WriteLine($"From text alone · {studied.Cast.Count(c => c.Id != FullBookCompiler.BaselineId)} people, " +
                    $"{reading.Observations.Count} observations, {reading.Observations.Count(o => o.Observer != null)} attributed, " +
                    $"attempts examined {review?.Considered ?? 0}, retained {episodes.Count}, matching the opening {matches.Length}.");
                foreach (var o in reading.Observations)
                    Console.WriteLine($"Section {o.Chapter} · {o.Observer ?? "unattributed"} · {o.Evidence.Quote}");
            }
            var steps = episode?.Steps ?? [];
            int found = 0, falsePositives = 0;
            foreach (var (i,line) in lines.Index().Skip(1))
            {
                var results = steps.Where(s => s.Citation.Chapter == i+1).ToArray();
                if (line.Kind.Length == 0 && results.Length != 0) falsePositives++;
                if (results.Any(s => s.Kind == line.Kind && s.Value == line.Value &&
                    s.ActorId == Id(line.Observer))) found++;
                var expected = line.Kind.Length == 0 ? "no conclusion" : $"{line.Observer} {line.Kind} {line.Value}";
                var observed = results.Select(s => $"{s.Kind} {s.Value}").DefaultIfEmpty("no conclusion");
                Console.WriteLine($"Chapter {i+1} expected {expected}. Found {string.Join(", ",observed)}.");
            }
            int positives = lines.Count(l => l.Kind.Length != 0);
            Console.WriteLine($"{installed.Name} · intended belief matched {episode?.IntendedBelief == goal} · " +
                $"{found}/{positives} steps recovered, {steps.Count-found} other results, {review?.Incomplete ?? 0} incomplete attempts." +
                (holdout ? $" {falsePositives}/2 negative controls produced a claim." : ""));
        }
        finally { root.Delete(true); }
    }

    private sealed class AttributedAudit(IStoryProvider local) : IStoryProvider
    {
        public bool Enabled => true;
        public Task<JsonElement?> AskAsync(StoryTask task,string prompt,object input,int maxTokens,CancellationToken token=default) =>
            local.AskAsync(task,prompt,input,maxTokens,token);
        public Task<JsonElement?> AskStructuredAsync(StoryTask task,string prompt,object input,JsonElement schema,
            int maxTokens,CancellationToken token=default) =>
            prompt.Contains("NUMA_CHARACTER_STUDIES") ? Task.FromResult<JsonElement?>(null) :
            local.AskStructuredAsync(task,prompt,input,schema,maxTokens,token);
    }

    private sealed class SocialAudit(IStoryProvider local,Line origin,string topic) : IStoryProvider
    {
        private readonly Editor primary = new(Review.Complete);
        public bool Enabled => true;
        public Task<JsonElement?> AskAsync(StoryTask task,string prompt,object input,int maxTokens,CancellationToken token=default)
        {
            if (!prompt.Contains("NUMA_CHARACTER_STUDIES")) return primary.AskAsync(task,prompt,input,maxTokens,token);
            var actor = JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web).EnumerateArray()
                .Single(c => c.GetProperty("name").GetString() == origin.Observer);
            var other = actor.GetProperty("moments")[0].GetProperty("others")[0].GetProperty("id").GetString();
            return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(new { findings=new[] { new
            {
                actor=actor.GetProperty("actor").GetString(),source=1,toward=other,aspect="deceive",basis="source",
                statement=Private,perspective=new { kind="pretends",topic,cue=origin.Cue }
            } } },JsonSerializerOptions.Web));
        }
        public async Task<JsonElement?> AskStructuredAsync(StoryTask task,string prompt,object input,JsonElement schema,
            int maxTokens,CancellationToken token=default)
        {
            if (!prompt.Contains("NUMA_INFLUENCE_")) return await AskAsync(task,prompt,input,maxTokens,token);
            return await local.AskStructuredAsync(task,prompt,input,schema,maxTokens,token);
        }
    }
}
