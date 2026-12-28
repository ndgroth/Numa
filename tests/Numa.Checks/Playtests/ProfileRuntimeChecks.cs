using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

// The live edition is read once. Playtest histories and provider-free
// questions stay in memory and never touch a real reader's journal.
internal static class ProfileRuntimeChecks
{
    internal static async Task RunAsync(string title, string path, bool journeys)
    {
        var root = Path.GetFullPath("src/Numa.Web");
        var config = new ConfigurationBuilder().SetBasePath(root)
            .AddJsonFile("appsettings.Development.json").AddEnvironmentVariables().Build();
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(10));
        var token = timeout.Token;
        await using var database = new PostgresReadingStore(NumaLocalConnection.Resolve(config, Environment.CurrentDirectory));
        var catalog = new BookCatalog();
        catalog.Replace(await database.LoadTitleAsync(title, token:token), token);
        var original = catalog.Current(title);
        var source = new LinkedProfileAuthors(database, config, new LinkedProfileAuthorChecks.Host(root));
        var profiles = new ProfileEditions(database, source, source);
        var editor = await profiles.OpenAsync(original, token);
        if (editor.ContactWarning != null) Console.WriteLine(editor.ContactWarning);
        var edition = await profiles.ForReadingAsync(original, token);
        var book = edition.Book;
        int contacts = book.Scenes.Sum(s => book.FindScene(s.Id)!.People.Count(p => p.CanConverse));
        Console.WriteLine($"{title} {book.Edition} · {editor.Cast.People.Count} identities · {contacts} conversation slots");
        if (journeys)
        {
            if (Environment.GetEnvironmentVariable("NUMA_PROFILE_CALIBRATION") == "1")
                await ProfileCalibration.RunAsync(edition, config, Path.ChangeExtension(path, ".calibration.json"), token);
            if (Environment.GetEnvironmentVariable("NUMA_CONDUCT_TRIALS") == "1")
                await ProfileConductTrials.RunAsync(edition, config, token);
            await ProfileJourneyChecks.RunAsync(edition, path, token);
            return;
        }
        var sites = EncounterCoverage.Audit(book, token);
        var inventory = Environment.GetEnvironmentVariable("NUMA_VOICE_AUDIT") == "1"
            ? new VoiceEvidenceChecks(book) : null;
        var entries = new List<object>();
        var missing = new List<string>();
        var names = editor.Cast.People.ToDictionary(p => p.Id, p => p.Name);
        var runner = new ReaderTurn(() => null, (e, s, _) => Task.FromResult(MenuComposer.Local(e, s)), (_, _, _) => null);
        var trials = Environment.GetEnvironmentVariable("NUMA_STRATEGY_TRIALS") == "1"
            ? new ProfileJourneyChecks.StrategyTrials(edition, runner, 64) : null;
        int delivered = 0, replies = 0, eligible = 0, bound = 0, mapped = 0, added = 0;
        var chapters = new HashSet<int>();
        foreach (var site in sites)
        {
            token.ThrowIfCancellationRequested();
            var scene = edition.Scene(site.SceneId);
            if (!scene.People.Any(p => p.CanConverse)) continue;
            chapters.Add(scene.Chapter);
            SavedRun? run = null;
            try
            {
                var branch = await Web.Services.ChapterReading.ReplayAsync(edition, scene.Chapter, scene.ViewpointId, token, site.SceneId);
                if (branch.State.SceneId == scene.Id) run = branch;
            }
            catch (InvalidOperationException ex) when (!ex.Message.StartsWith("Check failed", StringComparison.Ordinal))
            {
                // A chapter can have more than one live decision for the
                // same person. Try the ordinary action browser as well.
                run = await ViaRoleAsync(edition, runner, scene, token);
            }
            var here = run == null ? null : scene.At(run.State);
            var partners = here == null ? [] : CharacterDialogue.Partners(here).Select(p => p.Id).ToArray();
            foreach (var p in scene.People.Where(p => p.CanConverse))
            {
                string? Source(string id) => names.GetValueOrDefault(editor.Cast.IdFor(id, scene.Chapter));
                var first = Source(scene.ViewpointId);
                var other = Source(p.Id);
                bool resolved = first != null && other != null;
                if (resolved) mapped++;
                bool previous = original.Scene(site.SceneId).People.Any(person => person.Id == p.Id && person.CanConverse);
                if (previous && resolved) bound++;
                if (!previous) added++;
                bool heard = false, spoken = false;
                string status = run == null ? "route unavailable" : "no shared language or channel";
                if (here != null && run != null && partners.Contains(p.Id))
                {
                    eligible++;
                    var address = here.People.Single(person => person.Id == p.Id);
                    inventory?.Record(here, run.State, address);
                    var mode = CharacterDialogue.Modes(here, p.Id).First(m => !m.Signal);
                    var submission = new TurnSubmission(default, run.State.Revision, null, false,
                        CharacterReality.ContactId(here, address), null) { DialogueMode = mode.Id };
                    if (trials != null && !address.LocalAddress && !address.Masked)
                        await trials.Probe(run, CharacterReality.ContactId(here, address), mode.Id, token);
                    try
                    {
                        var answer = await runner.AdvanceAsync(edition, run, submission,
                            StoryEnvironment.French(book) ? "Que voulez-vous dire ?" : "What do you mean?");
                        var now = answer.State;
                        bool Heard(string from, string to) => now.CharacterMemories.Any(m => m.Revision == now.Revision &&
                            m.SubjectId == from && m.CharacterId == to && m.Kind == "heard-from");
                        heard = Heard(scene.ViewpointId, p.Id);
                        spoken = heard && Heard(p.Id, scene.ViewpointId);
                        if (heard) delivered++;
                        if (spoken) replies++;
                        status = spoken ? "exchange" : heard ? "heard only" : "not received";
                        Check.That(answer.Moments[^1].Menu?.Count <= 4 && now.Revision == run.State.Revision + 1,
                            "One submission commits a single turn and at most four choices.");
                    }
                    catch (InvalidOperationException ex) when (!ex.Message.StartsWith("Check failed")) { status = "blocked"; }
                }
                if (!resolved) missing.Add(site.SceneId);
                entries.Add(new { site.Chapter, site.SceneId, viewpoint = first, contact = other, previous,
                    localAddress = p.LocalAddress, heard, spoken, status });
            }
        }
        if (inventory != null) await inventory.Save(path, token);
        if (trials != null) await trials.Report(Path.ChangeExtension(path, ".strategies.json"), token);
        var report = new { version = 1, title, book.Edition, edition.Digest, audited = sites.Count,
            chapters = chapters.Count, contacts, added, mapped, originalMapped = bound, eligible, delivered, replies, missing, entries };
        await File.WriteAllBytesAsync(path, JsonSerializer.SerializeToUtf8Bytes(report,
            new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true }), token);
        Console.WriteLine($"{sites.Count} scenes · {chapters.Count} chapters · {added} added · {mapped} linked · " +
            $"{bound} original linked · {eligible} eligible · {delivered} heard · {replies} replies.");
    }

    private static async Task<SavedRun?> ViaRoleAsync(PublishedBook edition, ReaderTurn runner, Scene target,
        CancellationToken token)
    {
        var book = edition.Book;
        var role = book.Scenes.Where(s => s.ViewpointId == target.ViewpointId &&
            s.HistoryScope == target.HistoryScope && s.Chapter <= target.Chapter).ToArray();
        var previous = role.SelectMany(s => s.Actions.Where(a => a.To != null)
            .Select(a => (From: s.Id, To: a.To!))).ToLookup(link => link.To);
        var distance = new Dictionary<string, int> { [target.Id] = 0 };
        var queue = new Queue<string>([target.Id]);
        while (queue.TryDequeue(out var here))
            foreach (var edge in previous[here])
                if (distance.TryAdd(edge.From, distance[here] + 1)) queue.Enqueue(edge.From);
        int remaining = 512;
        int closest = int.MaxValue;
        string checkpoint = "no matching opening";
        bool rejected = false;
        foreach (var start in book.Scenarios.Where(s => distance.ContainsKey(s.Scene))
            .OrderBy(s => distance[s.Scene]).Take(4))
        {
            var opening = edition.StartReading(start.Id);
            var path = new Stack<(SavedRun Run, TurnSubmission? Move)>();
            path.Push((ReaderTurn.Open(edition, opening, MenuComposer.Local(edition, opening)), null));
            while (remaining-- > 0 && path.TryPop(out var branch))
            {
                token.ThrowIfCancellationRequested();
                var run = branch.Run;
                if (branch.Move != null)
                {
                    try { run = await runner.AdvanceAsync(edition, run, branch.Move, null); }
                    catch (InvalidOperationException ex) when (!ex.Message.StartsWith("Check failed", StringComparison.Ordinal))
                    {
                        if (distance[run.State.SceneId] == closest) rejected = true;
                        continue;
                    }
                }
                var state = run.State;
                if (state.SceneId == target.Id) return run;
                if (!distance.ContainsKey(state.SceneId) || state.Revision >= 512) continue;
                var scene = edition.Scene(state.SceneId).At(state);
                var pool = StoryEngine.Available(book, state);
                var offered = MenuComposer.Decisions(book, state, run.Moments[^1].Menu ?? [], pool);
                var more = ReaderSubjects.AdditionalChoices(book, scene, state, pool, offered);
                if (distance[state.SceneId] < closest)
                {
                    closest = distance[state.SceneId];
                    rejected = false;
                    checkpoint = $"Ch. {scene.Chapter}, remaining distance {closest}, {pool.Count} eligible, " +
                        $"{offered.Count} offered, {more.Count} related";
                }
                var choices = pool.Where(a => distance.ContainsKey(a.To ?? scene.Id) &&
                        !state.Turns.Any(t => t.FromSceneId == scene.Id && t.ActionId == a.Id))
                    .OrderBy(a => distance[a.To ?? scene.Id]).Take(8).Reverse();
                foreach (var action in choices)
                {
                    var extra = more.FirstOrDefault(c => c.Id == action.Id)?.Label;
                    if (extra == null && !offered.Any(c => c.Id == action.Id) && !ReadingControls.PassageLink(action)) continue;
                    path.Push((run, new(default, state.Revision, action.Id, false, null, null) { RelatedLabel = extra }));
                }
            }
        }
        Console.WriteLine($"Unreached contact in Ch. {target.Chapter} · {checkpoint} · " +
            (remaining <= 0 ? "search limit" : "no remaining route") + (rejected ? " · reader rejected a turn" : ""));
        return null;
    }
}
