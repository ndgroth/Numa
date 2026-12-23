using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class DecisionEvidenceChecks
{
    internal static async Task RunAsync()
    {
        const string starting = "The vault hummed behind a web of filaments.";
        var origins = new Scene { Id = "rim", Title = "Rim", Location = "Rim", Passage = starting,
            Actions = [
                new() { Id = "probe", Label = "Trace the third filament", Passage = "The third filament pulses.",
                    Add = ["base", "pulse", "unseen"], To = "vault" },
                new() { Id = "pass", Label = "Enter directly", Passage = "Inside.", Add = ["base", "unseen"], To = "vault" }
            ] };
        var vault = new Scene { Id = "vault", Title = "Vault", Location = "Vault", Passage = "Seven paths open.",
            Actions = [
                new() { Id = "exit", Label = "Leave the vault", Passage = "Outside.", To = "end" },
                ..Enumerable.Range(1, 5).Select(i => new StoryAction
                    { Id = $"side-{i}", Label = $"Follow path {i}", Passage = "A curve.", Requires = ["base"] }),
                new() { Id = "unrelated", Label = "Turn around", Passage = "Behind.", Requires = ["unseen"] },
                new() { Id = "answer", Label = "Match the pulse", Passage = "The pulse fades.",
                    Requires = ["pulse"], Remove = ["pulse"] }
            ] };
        var book = new BookEdition
        {
            Id = "filaments", Edition = "1.0", Title = "Filaments", Author = "Author", Description = starting,
            Cover = "cover.png", StartScene = origins.Id,
            Facts = [
                new() { Id = "base", Kind = "event", Label = "Arrival" },
                new() { Id = "pulse", Kind = "knowledge", Label = "The third filament pulses.", ReaderVisible = true },
                new() { Id = "unseen", Kind = "knowledge", Label = "A later revelation.", ReaderVisible = true, KnownTo = ["other"] }
            ],
            Scenes = [origins, vault, new() { Id = "end", Title = "Beyond", Location = "Rim",
                Passage = "The humming stops.", Ending = true }]
        };
        var initial = StoryEngine.Start(book);
        var found = StoryEngine.Apply(book, initial, "probe");
        var skipped = StoryEngine.Apply(book, initial, "pass");
        var menu = StoryEngine.Suggest(book, found).Select(a => a.Id).ToArray();
        Check.That(menu.Length == 4 && menu.Contains("exit") && menu.Contains("answer") && !menu.Contains("unrelated") &&
            StoryEngine.Available(book, found).Any(a => a.Id == "unrelated"),
            "visible evidence earns priority on a crowded menu without displacing the route onward");
        var loaded = JsonSerializer.Deserialize<Reading>(JsonSerializer.SerializeToUtf8Bytes(found))!;
        var after = StoryEngine.Apply(book, loaded, "answer");
        Check.That(menu.SequenceEqual(StoryEngine.Suggest(book, loaded).Select(a => a.Id)) &&
            StoryEngine.ResolveCustom(book, found, "Match the pulse") == "answer" &&
            new[] { skipped, after }.All(r => StoryEngine.ResolveCustom(book, r, "Match the pulse") == null),
            "typed and suggested actions agree after reload, use and a different choice");
        var edition = new PublishedBook(book, new WorldGuide(), "checks", new Dictionary<string, string>());
        var preview = await PreviewNavigation.AdvanceAsync(edition, PreviewNavigation.Open(edition, initial),
            "probe", null, () => null);
        Check.That(menu.SequenceEqual(preview.Moments[^1].Menu!.Select(a => a.Id)) &&
            menu.SequenceEqual(StoryEngine.Suggest(book, preview.State).Select(a => a.Id)),
            "Studio and the engine agree on the visible decision before and after the audit");
        Console.WriteLine("Passed changing menu priorities, eligibility, branch isolation, reload and Studio parity.");
    }
}
