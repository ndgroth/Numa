using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class EnsembleChecks
{
    internal static async Task RunAsync(BookCatalog catalog)
    {
        var edition = catalog.Current(Program.NikaId);
        var book = edition.Book;
        var scenario = PovChoices.PickerScenario(book);
        var start = edition.StartReading(scenario);
        var scene = edition.Scene(start.SceneId);
        var roles = PovChoices.ForOpening(book, scene).ToArray();
        var portraits = book.PortraitsFor(scene,start).Select(p => p.File).ToHashSet();
        if (book.FindScene("charts") is null)
        {
            // Complete-source editions distinguish route IDs from profile IDs.
            var profiles = roles.Where(r => r.Person.Id != FullBookCompiler.BaselineId).ToArray();
            // Authored viewpoints can supplement the imported cast. They use the
            // reader's public introduction when no catalogue override was supplied.
            var listed = edition.Metadata.CharacterProfiles!;
            var playable = profiles.Select(r => r.Person.Id).ToHashSet();
            Check.That(playable.Count > 0 && listed.Count > 0 && playable.IsSupersetOf(listed.Keys) &&
                profiles.All(r => (edition.Metadata.BaselineCastChapters?.ContainsKey(r.Person.Id) == false ||
                    listed.ContainsKey(r.Person.Id)) &&
                    edition.Introduction(r.Person) is { Role.Length: > 0 and <= 110, Description.Length: > 0 and <= 1200 }),
                "imported viewpoints retain their catalogue entries and every opening has a usable public introduction");
            foreach (var (person, choice) in roles)
            {
                var picked = StoryEngine.Apply(book, start, choice.Id);
                var direct = edition.StartReading("as-" + person.Id);
                var photo = PovChoices.OpeningPortrait(book, person, choice);
                Check.That(picked.SceneId == direct.SceneId && picked.Facts.ToHashSet().SetEquals(direct.Facts) &&
                    edition.Scene(picked.SceneId).ViewpointId == person.Id &&
                    (photo == null || portraits.Contains(photo) && edition.Assets.ContainsKey(photo)),
                    $"direct and picker openings agree for {person.Name} with valid portrait references");
            }
            Console.WriteLine($"Passed all {roles.Length} complete-edition openings and public cast introductions.");
            return;
        }
        Check.That(roles.Count(role => role.Person.Id != "source-narrator") == 90 && edition.Metadata.CharacterProfiles?.Count == roles.Length,
            "all indexed roles have a public introduction");
        var visited = new HashSet<string>();
        var count = edition.Metadata.ChapterLabels!.Count;
        Check.That(count is 89 or 92 or 93 && edition.Coverage("protagonist").Count == count &&
            edition.Coverage("graham-pike").Count == 6 && edition.Coverage("karla-reich").Scenes == 28 &&
            edition.Coverage("nina-da-lima").Count == 6 && edition.Coverage("adriana-keane").Count == (count > 89 ? 15 : 14),
            "opening coverage counts the selected route including interludes, excluding other scenarios");
        var callbacks = new HashSet<string>();
        foreach (var (person, choice) in roles)
        {
            var photo = PovChoices.OpeningPortrait(book, person, choice);
            var coverage = edition.Coverage(person.Id);
            Check.That(coverage.TotalChapters == count && coverage.Count > 0 &&
                (person.Id == "source-narrator" || photo != null && portraits.Contains(photo) && edition.Assets.ContainsKey(photo)) &&
                edition.Metadata.CharacterProfiles!.ContainsKey(person.Id), $"profile and coverage for {person.Name}");
            var entry = StoryEngine.Apply(book, start, choice.Id);
            var direct = edition.StartReading("as-" + person.Id);
            Check.That(entry.SceneId == direct.SceneId && entry.Facts.ToHashSet().SetEquals(direct.Facts),
                $"the picker and direct entry agree for {person.Name}");
            if (person.Id is "protagonist" or "source-narrator") continue;
            foreach (var alternate in new[] { false, true })
            {
                var state = entry;
                for (int step = 0; step < 80; step++)
                {
                    var current = edition.Scene(state.SceneId);
                    Check.That(current.ViewpointId == person.Id, $"viewpoint remains {person.Name}");
                    if (current.Ending) break;
                    visited.Add(current.Id);
                    var actions = StoryEngine.Available(book, state);
                    Check.That(actions.Count >= 2 && actions.Count <= 4, $"playable choices at {current.Id}");
                    var consequence = actions.FirstOrDefault(a => a.Id.EndsWith("-recall", StringComparison.Ordinal));
                    if (consequence != null) callbacks.Add(consequence.Id);
                    var next = consequence ?? actions[alternate ? 1 : 0];
                    state = StoryEngine.Apply(book, state, next.Id);
                }
                Check.That(edition.Scene(state.SceneId).Ending, $"reachable ending for {person.Name}");
            }
        }
        Check.That(visited.Count >= 220 && callbacks.Count >= 7, "solo branches and later consequences");
        Check.That(edition.Metadata.ChapterLabels!.SequenceEqual(Enumerable.Range(1,count).Select(n => n.ToString())),
            "chapter labels are consecutive");
        var starts = book.Scenarios.Where(s => s.Id.StartsWith("visit-", StringComparison.Ordinal)).ToArray();
        var numbered = new[] {45,49,52,58,60,61,62,63,67,68,76,77,78,79,84};
        var inserts = book.Scenes.Where(s => s.ViewpointId == "source-narrator" &&
            s.Id.StartsWith("manuscript-",StringComparison.Ordinal) && char.IsAsciiDigit(s.Id["manuscript-".Length]) &&
            char.IsAsciiLetter(s.Id[^1]))
            .ToDictionary(s => s.Id["manuscript-".Length..]);
        Check.That(starts.Select(s => s.Id).ToHashSet().SetEquals(
            numbered.Select(n => $"visit-{n}").Concat(inserts.Keys.Select(label => "visit-" + label))),
            "all new chapters and optional interludes have direct entry points");
        foreach (var startPoint in starts)
        {
            var label = startPoint.Id["visit-".Length..];
            var entry = edition.StartReading(startPoint.Id);
            if (inserts.TryGetValue(label,out var insert))
            {
                var optional = edition.Scene(entry.SceneId);
                var alternatives = StoryEngine.Available(book,entry);
                var rejoin = edition.Scene($"baseline-{int.Parse(label[..^1])+1}").Chapter;
                Check.That(optional.Chapter == insert.Chapter && optional.Title == insert.Title &&
                    optional.Image == insert.Image && (insert.Image == null || edition.Assets.ContainsKey(insert.Image)) &&
                    alternatives.Count >= 2 && alternatives.All(a =>
                        edition.Scene(StoryEngine.Apply(book,entry,a.Id).SceneId).Chapter is var chapter &&
                            chapter > insert.Chapter && chapter <= rejoin),
                    $"both choices in {label} return to the next numbered chapter");
                continue;
            }
            var ordinal = edition.Scene(entry.SceneId).Chapter;
            Check.That(edition.Metadata.ChapterLabel(ordinal) == ordinal.ToString() &&
                ordinal == edition.Scene("manuscript-" + label).Chapter, "printed chapter " + label);
            foreach (var a in StoryEngine.Available(book,entry))
            {
                var after = StoryEngine.Apply(book,entry,a.Id);
                var art = edition.Scene(entry.SceneId).Image ?? edition.Scene(after.SceneId).Image;
                Check.That(art == $"chapter-{ordinal}.jpg" && edition.Assets.ContainsKey(art),
                    $"the chapter photo is available in the correct scene for {label}");
                var choices = StoryEngine.Available(book,after);
                var nextChapter = edition.Scene($"baseline-{int.Parse(label)+1}").Chapter;
                bool Advances(Reading state) => edition.Scene(state.SceneId).Chapter is var next &&
                    next > ordinal && next <= nextChapter;
                Check.That(choices.Count >= 2 && choices.All(c =>
                {
                    var next = StoryEngine.Apply(book, after, c.Id);
                    return Advances(next) || StoryEngine.Available(book, next).Any(followup =>
                        Advances(StoryEngine.Apply(book, next, followup.Id)));
                }), "routes continue after " + label);
            }
        }
        using var http = new HttpClient(new ProviderStub());
        var (writer, menus) = ProviderStub.Services(http, false);
        var reader = new ReaderLibrary(catalog, new MemoryStore(), new TestIdentity("reader-a", registered:true), writer, menus);
        var view = await reader.StartAsync(book.Id, scenario);
        Check.That(view.Personas.Count == roles.Length && view.Personas.Where(p => p.ActionId != "follow-source-narrator").All(p => p.PortraitUrl != null),
            "reader picker");
        view = await reader.ChoosePersonaAsync(view.Id, view.Revision, "follow-graham-pike");
        Check.That(view.Personas.Count == 0 && view.ViewpointName == "Graham Pike" && view.Choices.Count > 0,
            "the reader enters Graham’s independent route");
        var paired = edition.Metadata.ReadTogether!;
        Check.That(paired.Sections.Length >= 18 && paired.Sections.Count(s => s.Ending) >= 3, "the longer paired story");
        Console.WriteLine($"Passed {roles.Length} profiles, {visited.Count} solo scenes and {callbacks.Count} delayed decisions.");
    }
}
