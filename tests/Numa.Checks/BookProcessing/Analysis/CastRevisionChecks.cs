using Numa.BookStudio;
using Numa.Web.Services;
using System.Text.Json;

namespace Numa.Checks;

internal static class CastRevisionChecks
{
    internal static async Task RunAsync(BookCatalog catalog)
    {
        var book = catalog.Current(Program.NikaId);
        var seed = CastSeed.From(book);
        var publicIds = book.Book.Characters.Where(c => c.Id != FullBookCompiler.BaselineId)
            .Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
        Check.That(publicIds.Count > 0 && seed.Cast.Count == publicIds.Count && publicIds.SetEquals(seed.Cast.Select(c => c.Id)) &&
            seed.Cast.Any(c => c.IntroductionReviewed) && seed.Cast.All(c =>
                c.IntroductionReviewed == (book.Metadata.CharacterProfiles?.ContainsKey(c.Id) == true) &&
                c.PrivateProfile.Length == 0 && c.Motivation.Length == 0),
            "a published cast seeds every public role and its review status without importing private dossiers");
        var temp = Directory.CreateTempSubdirectory("cast-revision-");
        try
        {
            var provider = new CastProvider();
            var source = Manuscript("Liv smiled on the quay.", "Ada counted the tickets.", "Ivo nodded.");
            var first = await Prepare(source, null);
            var ada = first.Cast.Single(c => c.Name == "Ada");
            var liv = first.Cast.Single(c => c.Name == "Liv");
            Check.That(ada.PickerRole == "Ticket clerk" && ada.CastObservations.Single().ParagraphId == "p2" &&
                first.Scenes.Any(s => s.Viewpoint == ada.Id && s.Chapter == 2), "cited action outside the local verb list");
            var previous = CastSeed.From(first);
            var revised = Manuscript("Liv smiled on the quay.", "Ada piloted the ferry.", "Vera waved from the bank.");
            var second = await Prepare(revised, previous);
            var now = second.Cast.Single(c => c.Name == "Ada");
            Check.That(now.Id == ada.Id && now.PickerRole == "Ferry pilot" && now.PrivateProfile == "PRIVATE pilot" &&
                now.CastObservations.Single().Quote.Contains("piloted") && provider.SawEarlierRole,
                "a changed passage refines the same person from new evidence");
            Check.That(second.CastReview is { Reused: 1 } report && report.Missing.Contains("Ivo") &&
                report.Added.Contains("Vera") && report.Changed.Contains("Ada") && report.Retained.Contains("Liv") &&
                second.Cast.All(c => c.Name != "Ivo") && provider.Passes == 5 && provider.Dossiers.Count(name => name == "Liv") == 1,
                "a revision rereads changed passages and retires unsupported actors without rewriting unchanged ones");
            var locked = previous.Cast.FindIndex(c => c.Id == ada.Id);
            previous.Cast[locked] = ada with { PickerRole = "Harbour staff", PublicDescription = "Ada works on the quay.", IntroductionReviewed = true };
            var third = await Prepare(revised,previous);
            Check.That(third.Cast.Single(c => c.Id == ada.Id) is { PickerRole: "Harbour staff", PrivateProfile: "PRIVATE pilot",
                SuggestedIntroduction.Role: "Ferry pilot" },
                "reviewed wording survives a new private assessment");
            var directory = Path.Combine(temp.FullName, "edition");
            EditionCompiler.Write(directory,"river","1.1.0","River","Author",second,revised,[liv.Id]);
            var edition = new BookCatalog(directory).Current("river");
            Check.That(edition.Metadata.CharacterProfiles?[ada.Id].Role == "Ferry pilot" &&
                !File.ReadAllText(Path.Combine(directory,"catalog.json")).Contains("PRIVATE") &&
                !File.ReadAllText(Path.Combine(directory,"book.json")).Contains("PRIVATE") &&
                edition.Coverage(ada.Id).Count == 1, "public picker and chart are compiled without private dossier content");
            var invalid = await Prepare(Manuscript("Liv smiled.", "Una vanished into mist.", "Liv nodded."),null);
            Check.That(invalid.CastReview?.LocalOnly == 1 && invalid.Cast.All(c => c.Name != "Invented"),
                "invented evidence is rejected, with local attribution preserved");
            var shifted = await Prepare(Manuscript("Vera waved from the bank.", "Liv smiled on the quay.", "Ada piloted the ferry."),CastSeed.From(second));
            Check.That(shifted.CastReview?.Reused == 3 && shifted.Cast.Single(c => c.Name == "Liv").CastObservations.Single().ParagraphId == "p2",
                "moved passages rebind to current citations");
            var linked = await Prepare(Manuscript("Max looked at the clock.", "The envelope was addressed to Max Morrow."),seed);
            var max = seed.Cast.Single(c => c.Name == "Max" || c.Aliases.Contains("Max"));
            Check.That(linked.Cast.Any(c => c.Id == max.Id && c.IntroductionReviewed &&
                c.PublicDescription == max.PublicDescription && c.PickerRole == max.PickerRole),
                "revised text with both names retains the published identity and introduction for the short form");
            Console.WriteLine("Passed cast discovery, revision, review locks, invalid evidence, moved text and public export.");

            async Task<StudioDraft> Prepare(ImportedBook input,CastSeed? before)
            {
                var scan = await ManuscriptCast.ReadAsync(input,before,provider,temp.FullName);
                var draft = FullBookCompiler.CreateDraft(input,new("River","Author","Ferry landing",[]),analysis:scan);
                return await FullCastProfiles.EnrichAsync(scan.Reconcile(draft,input),provider,temp.FullName,source:input,seed:before);
            }
        }
        finally { temp.Delete(true); }
    }

    private static ImportedBook Manuscript(params string[] text) => new("river.pdf",new string('a',64),text.Length,
        text.Select((line,i) => new ImportedChapter(i+1,"Crossing "+(i+1),[new("p"+(i+1),i+1,i+1,line)])).ToArray(),[]);

    private sealed class CastProvider : IStoryProvider
    {
        public bool Enabled => true;
        public int Passes { get; private set; }
        public bool SawEarlierRole { get; private set; }
        public System.Collections.Concurrent.ConcurrentBag<string> Dossiers { get; } = [];
        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,CancellationToken cancellationToken=default)
        {
            Check.That(task == StoryTask.Reasoning, "cast work uses the configured reasoning model");
            var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
            var payload = JsonSerializer.SerializeToElement(input,options);
            Check.That(!payload.ToString().Contains("PRIVATE"), "private dossiers stay out of subsequent requests");
            if (instruction.Contains("NUMA_CAST_PASS"))
            {
                Passes++;
                var text = payload.GetProperty("paragraphs")[0].GetProperty("text").GetString()!;
                var name = text.StartsWith("Una") ? "Invented" : text.Split(' ')[0];
                var role = text.Contains("counted") ? "Ticket clerk" : text.Contains("piloted") ? "Ferry pilot" : "Passenger";
                return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(new
                    { people = new[]{new { name, paragraph=1, quote=text, role, description=name+" works at the harbour." }} }));
            }
            var dossiers = payload.GetProperty("people").EnumerateArray().Select(p =>
            {
                var name = p.GetProperty("name").GetString()!;
                Dossiers.Add(name);
                if (p.GetProperty("previousRole").GetString() == "Ticket clerk") SawEarlierRole = true;
                var profile = p.GetProperty("observations").ToString().Contains("piloted") ? "PRIVATE pilot" : "PRIVATE passenger";
                return new { id=p.GetProperty("id").GetString(),motivation="Wait.",profile,phases=Array.Empty<object>() };
            });
            return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(new { people = dossiers }));
        }
    }
}
