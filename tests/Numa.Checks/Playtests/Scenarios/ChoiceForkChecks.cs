using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

// Walk a route in chapter order, trying each decision on its own copy of the exact turn.
// The first route also supplies the optional viewpoint entries for the selected chapters.
internal static class ChoiceForkChecks
{
    internal static async Task<int> RunAsync(string[] args)
    {
        if (args.Length is not (6 or 7) || args.Length == 7 && args[6] != "--published" ||
            !int.TryParse(args[2], out var last) || last < 1 ||
            !Path.GetExtension(args[5]).Equals(".json", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("--choice-forks edition-folder last-chapter role-ids viewpoint-chapters report.json [--published]. Use comma-separated values or - for the default opening or no viewpoint chapters.");
        var routes = args[3].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var viewpoints = args[4] == "-" ? new HashSet<int>() : args[4].Split(',').Select(int.Parse).ToHashSet();
        var catalog = new BookCatalog(args[1]);
        var book = catalog.Latest.Single();
        if (last > book.TotalChapters || routes.Length == 0 || viewpoints.Any(c => c < 1 || c > last))
            throw new ArgumentException("Choose at least one route and chapters within the edition.");
        if (args.Length == 7) await VerifyPublicationAsync(book, args[1]);

        const string owner = "choice-fork-check";
        var store = new MemoryStore();
        var identity = await store.BookOwnerAsync(owner, book.Book.Id);
        using var provider = new ProviderStub();
        using var http = new HttpClient(provider);
        var (writer, menus) = ProviderStub.Services(http, false);
        var reader = new ReaderLibrary(catalog, store, identity, writer, menus);
        var visits = new List<object>();
        var results = new List<object>();
        var roles = new List<object>();
        var errors = new List<string>();
        foreach (var role in routes)
        {
            var run = await reader.StartAsync(book.Book.Id, role == "-" ? null : PovChoices.PickerScenario(book.Book));
            if (role != "-")
            {
                var opening = (await store.GetAsync(owner, run.Id)).Save.State;
                var entry = PovChoices.ForOpening(book.Book, book.Scene(opening.SceneId)).Single(p => p.Person.Id == role);
                Check.That(run.Personas.Any(person => person.ActionId == entry.Action.Id), $"Opening offers {role}");
                run = await reader.ChoosePersonaAsync(run.Id, run.Revision, entry.Action.Id, run.SubmissionId);
            }
            // A character may not participate in every chapter. Require every
            // authored appearance, including chapters a broken link might skip.
            var chapters = role == "-" ? Enumerable.Range(1, last).ToArray() : book.Book.Scenes
                .Where(s => s.ViewpointId == role && !s.Ending && s.Chapter >= 1 && s.Chapter <= last)
                .Select(s => s.Chapter).Distinct().Order().ToArray();
            Check.That(chapters.Length > 0 && chapters[^1] == last, $"No opening for {role} in requested chapter {last}");
            for (var index = 0; index < chapters.Length; index++)
            {
                var n = chapters[index];
                int? nextChapter = index + 1 < chapters.Length ? chapters[index + 1] : null;
                Check.That(run.Chapter == n && (role == "-" || run.ViewpointId == role), $"Expected {role} in chapter {n}, reached {run.ViewpointId} in {run.Chapter}");
                var scene = book.Scene((await store.GetAsync(owner, run.Id)).Save.State.SceneId);
                var next = run.ContinueReading;
                var final = Math.Max(0, run.SourceSegments.Count - 1);
                var inspectRoles = role == routes[0] && viewpoints.Contains(n);
                for (var i = 0; i <= final; i++)
                {
                    var segment = run.SourceSegments.ElementAtOrDefault(i);
                    var cut = segment?.AfterParagraph;
                    var choices = cut == null ? run.Choices : segment!.Choices;
                    Check.That(choices.Count <= StoryEngine.MaximumSuggestions, $"Too many options in chapter {n}, part {i}");
                    foreach (var choice in choices)
                    {
                        try
                        {
                            var after = await TryAsync(reader, run, choice.Id, i, cut, persona: false);
                            var text = after.History[^1].Text;
                            results.Add(new
                            {
                                role, n, i, choice.Label, choice.Id, run.Minute, to = after.Chapter,
                                after = after.Minute, after.Location, locationBefore = run.Location,
                                ending = after.Ended, first = text.Split("\n\n", 2)[0], actions = Labels(after)
                            });
                            if (cut == null && after.Chapter == nextChapter && after.ViewpointId == run.ViewpointId)
                                next ??= choice;
                        }
                        catch (Exception ex)
                        {
                            errors.Add($"{role} {n}/{i} {choice.Id}: {ex.Message}");
                        }
                    }
                    if (!inspectRoles) continue;
                    var entries = cut == null
                        ? run.SectionPersonas.Select(p => new ChoiceCard(p.ActionId, p.Name)) : segment!.Viewpoints;
                    foreach (var entry in entries)
                    {
                        try
                        {
                            var other = await TryAsync(reader, run, entry.Id, i, cut, persona: true);
                            Check.That(other.Chapter == n && other.ViewpointId != run.ViewpointId, "Unexpected viewpoint destination");
                            var text = other.History[^1].Text;
                            roles.Add(new { n, i, Name = entry.Label, entry.Id, other.ViewpointId, other.Location, words = Words(text), text, actions = Labels(other) });
                        }
                        catch (Exception ex)
                        {
                            errors.Add($"{role} {n}/{i} {entry.Id}: {ex.Message}");
                        }
                    }
                }
                var prose = run.History[^1].Text;
                visits.Add(new
                {
                    role, run.Chapter, scene.Id, run.Minute, run.Location, words = Words(prose), art = run.Insets.Count,
                    link = next?.Label, actionId = next?.Id, parts = run.SourceSegments.Count, choices = Labels(run), text = prose,
                    speech = run.Passage.Where(block => block.Speaker != null).Select(block => new { block.Text, block.Speaker, block.Portrait })
                });
                if (n == last) break;
                if (next == null)
                {
                    errors.Add($"No consecutive route from {role} chapter {n}.");
                    break;
                }
                run = await reader.ChooseAsync(run.Id, run.Revision, next.Id, run.SubmissionId, final);
            }
            Console.WriteLine($"{role} reached chapter {run.Chapter}. {results.Count} decisions and {roles.Count} viewpoints tested so far.");
        }
        if (provider.Calls != 0) errors.Add("An authored route attempted generation.");
        var report = new { book.Book.Id, book.Book.Edition, book.Digest, visits, results, roles, failures = errors.Count, errors, provider.Calls };
        await File.WriteAllTextAsync(args[5], JsonSerializer.Serialize(report));
        foreach (var error in errors) Console.Error.WriteLine(error);
        return errors.Count == 0 ? 0 : 1;
    }

    private static int Words(string text) => text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
    private static string[] Labels(ReadingView view) => view.Choices.Select(c => c.Label).ToArray();

    private static async Task<ReadingView> TryAsync(ReaderLibrary reader, ReadingView run, string id, int part, int? cut, bool persona)
    {
        var fork = await reader.ForkAsync(run.Id, run.History.Count - 1);
        try
        {
            var after = cut is int offset
                ? await reader.InterveneAsync(fork.Id, fork.Revision, offset, id, fork.SubmissionId, part)
                : persona ? await reader.ChoosePersonaAsync(fork.Id, fork.Revision, id, fork.SubmissionId, part)
                    : await reader.ChooseAsync(fork.Id, fork.Revision, id, fork.SubmissionId, part);
            var opened = await reader.OpenAsync(after.Id);
            Check.That(after.Revision == fork.Revision + 1 && opened.Revision == after.Revision &&
                opened.History[^1].Text == after.History[^1].Text && opened.ViewpointId == after.ViewpointId &&
                opened.Minute == after.Minute && opened.Chapter == after.Chapter && opened.Location == after.Location &&
                opened.Choices.SequenceEqual(after.Choices) && opened.ContinueReading == after.ContinueReading &&
                opened.RejoinBook == after.RejoinBook, "Turn failed to persist or changed on reopen");
            return opened;
        }
        finally { await reader.DeleteAsync(fork.Id); }
    }

    // Use the reader's verified package digest plus the metadata that sits outside that digest.
    // Avoid migrations and writes to the live reader's store during a check.
    private static async Task VerifyPublicationAsync(PublishedBook book, string folder)
    {
        var config = new ConfigurationBuilder().AddEnvironmentVariables().Build();
        await using var db = new NpgsqlConnection(NumaLocalConnection.Resolve(config, Environment.CurrentDirectory));
        await db.OpenAsync();
        await using var query = new NpgsqlCommand("""
            SELECT edition, digest, sha256(metadata_bytes) FROM numa_reader.book_editions
            WHERE book_id = $1 ORDER BY string_to_array(edition,'.')::integer[] DESC LIMIT 1
            """, db);
        query.Parameters.AddWithValue(book.Book.Id);
        await using var row = await query.ExecuteReaderAsync();
        var metadata = Path.Combine(folder, "catalog.json");
        var hash = SHA256.HashData(File.Exists(metadata) ? File.ReadAllBytes(metadata) : "{}"u8.ToArray());
        Check.That(await row.ReadAsync() && row.GetString(0) == book.Book.Edition && row.GetString(1) == book.Digest &&
            row.GetFieldValue<byte[]>(2).SequenceEqual(hash), "The current publication differs from the checked edition");
    }
}
