using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class PassageRepairChecks
{
    private const string Original = "Sol took the red launch.";
    private const string Revised = "Sol stayed at the pier instead of boarding the launch.";
    private const string Quote = "“Wait for the tide.”";
    private const string Anchor = "The brass bell rang.";
    private const string Hidden = "The keeper sold the compass.";

    internal static PublishedBook Edition(bool linked)
    {
        var book = ProfileMemoryChecks.Room();
        book.Facts.Add(new() { Id = "secret", Kind = "knowledge", Label = Hidden, KnownTo = ["liv"] });
        var home = book.Scenes[0];
        home.Actions.Add(new() { Id = "carry", Label = "Continue as Sol", Passage = "The moment passes.", To = "deck" });
        var opening = Original + "\n\n" + Quote + "\n\n" + Anchor;
        var prefix = "A distant light.\n\nSol looks up.\n\n";
        Scene Arrival(string text, bool chapter) => new()
        {
            Id = chapter ? "section" : "deck", Chapter = 3, Location = "Deck", Title = "Signal",
            ViewpointId = chapter ? "source-narrator" : "sol", ViewpointName = chapter ? "The complete book" : "Sol",
            Passage = text, SourceEntryOffset = !chapter && linked ? prefix.Length : null,
            Speech = [new(text.IndexOf(Quote, StringComparison.Ordinal), Quote.Length, "liv")],
            Speakers = [new("liv", "Liv", "liv.png")],
            Image = chapter || !linked ? "pier.png" : null,
            Insets = [new("bell.png", new string('A',64), Anchor, "A brass bell", "right")],
            PassageSounds = [new(text.IndexOf(Anchor, StringComparison.Ordinal), Anchor.Length, "bell")],
            Actions = chapter
                ? [new() { Id = "enter-deck", Label = "Read as Sol", Passage = "Sol arrives.", To = "deck" }]
                : [new() { Id = "rest", Label = "Wait a minute", Passage = "Sol waits.", Minutes = 1 }]
        };
        book.Scenes.Add(Arrival(opening, false));
        if (linked)
        {
            home.Actions.Add(new() { Id = "full", Label = "Read the signal", Passage = "The signal comes into view.", To = "section" });
            book.Scenes.Add(Arrival(prefix + opening + "\n\nThe keeper watched from shore.", true));
        }
        book.Validate();
        return new(book, new(), new string('B',64), new Dictionary<string,string>());
    }

    internal static async Task RunAsync()
    {
        foreach (var linked in new[] { false, true })
        {
            var book = Edition(linked);
            var start = PreviewNavigation.Open(book, book.StartReading(null));
            var save = await PreviewNavigation.AdvanceAsync(book, start, "carry", null, () => null);
            var original = save.Moments[^1];
            var scene = book.Scene(original.SceneId);
            var edit = new PassageEdit(0, Original.Length, Revised);
            Check.That(!PassageRepairs.Eligible(book,start) && PassageRepairs.Eligible(book,save) &&
                (original.Narration != null) == linked, "Only an intact transition can receive a continuity edit.");
            var repaired = PassageRepairs.Apply(book, save, [edit]) ?? throw new InvalidOperationException("Valid edit rejected.");
            var current = repaired.Moments[^1];
            Check.That(current.Text == original.Text.Replace(Original, Revised, StringComparison.Ordinal) &&
                original.Text.Contains(Original, StringComparison.Ordinal) && scene.Passage.StartsWith(Original,StringComparison.Ordinal) &&
                ReferenceEquals(save.State,repaired.State) && current.HasSameSavedMenu(original) &&
                PassageLayout.VisibleText(book,repaired) == Revised + "\n\n" + Quote + "\n\n" + Anchor &&
                !PassageRepairs.Eligible(book,repaired), "An edit changed story state or exposed linked chapter text.");
            var restored = JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(repaired))!;
            var blocks = PassageLayout.Current(book.Book,restored);
            var line = blocks.Single(b => b.Speaker == "Liv");
            var inset = PassageLayout.Insets(book, restored).Single();
            var at = current.Text.IndexOf(Anchor, StringComparison.Ordinal);
            Check.That(line.TextStart == current.Text.IndexOf(Quote,StringComparison.Ordinal) && line.Text == Quote &&
                inset.End == at + Anchor.Length && PassageLayout.CurrentIllustration(book,restored) == "pier.png" &&
                SoundFrame.FromReading(book,restored).SourceWindow?.Range(
                    PassageLayout.Parts(book.Book,restored,1).Scene.PassageSounds!.Single()) == (at,at+Anchor.Length),
                "The revised passage lost its speech, image, inset or sound anchor.");
            var advanced = await PreviewNavigation.AdvanceAsync(book,restored,"rest",null,() => null);
            var history = JournalWindow.From(new(advanced, 2, DateTimeOffset.UtcNow), 1, 1);
            Check.That(PassageLayout.At(book.Book,history,1).SequenceEqual(blocks) &&
                ReaderLibrary.Export(advanced).Contains(Revised,StringComparison.Ordinal),
                "Journal projection or export reverted a repaired passage.");
            Check.That(PassageRepairs.Apply(book,save,[edit,edit]) == null &&
                PassageRepairs.Apply(book,save,[edit with { Start = int.MaxValue }]) == null &&
                PassageRepairs.Apply(book,save,[edit with { Replacement = Hidden }]) == null &&
                PassageRepairs.Apply(book,save,[new(Original.Length + 3, 4, "Stop")]) == null &&
                PassageRepairs.Apply(book,save,[new(scene.Passage.Length - Anchor.Length, Anchor.Length, "Silence.")]) == null &&
                PassageRepairs.RolePassage(scene,current with { Text = "unrelated" }) == null &&
                PassageRepairs.Project(book.Book,scene,current,2) == null, "An unsafe or stale correction survived validation.");
        }
        if (Directory.Exists(Path.Combine(Program.FindBooks(), Program.NikaId))) await PublishedAsync();
    }

    private static async Task PublishedAsync()
    {
        var book = new BookCatalog(Program.LatestBookPath(Program.NikaId)).Current(Program.NikaId);
        var opening = book.Impact.Openings.Where(o => o.Person.Id != "source-narrator")
            .OrderByDescending(o => book.Coverage(o.Person.Id).Scenes).First();
        var save = PreviewNavigation.Open(book,book.StartReading(null));
        save = await PreviewNavigation.AdvanceAsync(book,save,opening.Action.Id,null,() => null);
        for (int step = 0; step < 8; step++)
        {
            var next = StoryEngine.Available(book.Book,save.State).FirstOrDefault(ReadingControls.Continue);
            if (next == null) break;
            save = await PreviewNavigation.AdvanceAsync(book,save,next.Id,null,() => null);
            if (save.Moments[^1].Narration == null || !PassageRepairs.Eligible(book,save)) continue;
            var role = book.Scene(save.State.SceneId);
            // A synthetic spacing change exercises the real projection without
            // rewriting a sentence, saving a copy, or invoking a provider.
            foreach (var (offset,line) in ReasoningQuestions.Sentences(role.Passage).Take(12))
            {
                var space = line.IndexOf(' ');
                if (space <= 0 || PassageRepairs.Apply(book,save,[new(offset,line.Length,line.Insert(space," "))])
                    is not { } revised) continue;
                var before = PassageLayout.Current(book.Book,save);
                var after = PassageLayout.Current(book.Book,revised);
                Check.That(PassageLayout.VisibleText(book,revised) == role.Passage.Insert(offset+space," ") &&
                    before.Where(b => b.Speaker != null).Select(b => (b.Speaker,b.Text))
                        .SequenceEqual(after.Where(b => b.Speaker != null).Select(b => (b.Speaker,b.Text))) &&
                    PassageLayout.CurrentIllustration(book,save) == PassageLayout.CurrentIllustration(book,revised) &&
                    PassageLayout.Insets(book,save).Select(i => i.File).SequenceEqual(PassageLayout.Insets(book,revised).Select(i => i.File)),
                    "The published role leaked chapter text or lost its media after projection.");
                return;
            }
        }
        throw new InvalidOperationException("No eligible linked role passage exercised in the current edition.");
    }
}
