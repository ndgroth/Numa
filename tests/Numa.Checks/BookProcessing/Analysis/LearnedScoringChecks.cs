using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class LearnedScoringChecks
{
    private static PublishedBook Workshop()
    {
        var book = IntentCorpus.Edition(false);
        book.Scenes[0].Actions[0] = new StoryAction
        {
            Id = "read-letter", Label = "Read the folded letter", Aliases = ["Read the note"], Passage = "I unfold the letter."
        };
        book.Validate();
        return new(book, new(), "workshop", new Dictionary<string, string>());
    }

    internal static async Task RunAsync(BookCatalog? catalog)
    {
        var book = catalog?.Edition("gold-rush", Program.GoldRushEdition) ?? Workshop();
        var state = book.StartReading(catalog == null ? null : "opening");
        if (catalog != null)
            foreach (var id in new[] { "open-gate", "take-room", "reach-thursday" })
                state = StoryEngine.Apply(book.Book, state, id);
        var start = PreviewNavigation.Open(book, state);
        var ranking = new ActionScoring(f => f[2], 0, 0);
        var fallback = new Fallback();
        var interpreter = new RankedActionInterpreter(ranking, fallback);
        var json = JsonSerializer.Serialize(start);
        try
        {
            await PreviewNavigation.AdvanceAsync(book, start, null, "raed the note", () => null, localInterpreter: interpreter);
            throw new Exception("The local score must require confirmation.");
        }
        catch (ClarificationNeeded suggestion)
        {
            Check.That(suggestion.Options.SequenceEqual(["Read the folded letter"]) && fallback.Calls == 0 &&
                JsonSerializer.Serialize(start) == json, "the scorer requests confirmation before changing the reading");
            var confirmed = await PreviewNavigation.AdvanceAsync(book, start, null, suggestion.Options.Single(),
                () => null, localInterpreter: interpreter);
            Check.That(confirmed.State.Revision == state.Revision + 1 && confirmed.State.Turns[^1].ActionId == "read-letter",
                "confirmation commits the eligible edition action");
        }
        Check.That(await interpreter.SuggestAsync("Open the box", "", ["Open the tan box", "Open the red box"]) is 0 &&
            fallback.Calls == 1, "an ambiguous ranking falls through to the configured interpreter");
        Check.That(await ranking.SuggestAsync("Ne pas ouvrir le coffret bleu", "", ["Ouvrir le coffret bleu"]) is null,
            "a negated request cannot become a ranked suggestion");

        var corpus = IntentCorpus.Edition(false);
        const string passage = "Alix said, “Here.” The sign read “Office.” She leaned in. “Can you hear me?”";
        corpus.Scenes[0] = new Scene
        {
            Id = "room", Title = "Workshop", Location = "Workshop", ViewpointName = "Alix", Passage = passage
        };
        var findings = SpeechReview.Scan(corpus).ToArray();
        var review = new SpeechReview(new ConfigurationBuilder().Build(), NullLogger<SpeechReview>.Instance);
        Check.That(findings.All(row => row.Quote != "“Here.”") && findings.Length == 2 &&
            review.Rank(findings)[0].Quote == "“Can you hear me?”" &&
            findings.All(row => passage.AsSpan(row.Offset, row.Quote.Length).SequenceEqual(row.Quote)),
            "speaker review prioritizes uncertain source spans and preserves their exact offsets");

        var file = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(file, """{"version":1,"task":"action-match","weights":[0],"bias":0,"minimumScore":0,"minimumLead":0}""");
            var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
                { ["Numa:Ai:LocalInterpretation:RankingModelPath"] = file }).Build();
            Check.That(new ActionRankingModel(config, NullLogger<ActionRankingModel>.Instance).Scorer is null,
                "an incompatible local file leaves the fallback available");
            await File.WriteAllTextAsync(file, """{"version":1,"task":"speech-review","weights":[0,-5,0,0,0],"bias":0,"minimumScore":0,"minimumLead":0}""");
            var speechConfig = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
                { ["Numa:Studio:SpeechReviewModelPath"] = file }).Build();
            var rankedReview = new SpeechReview(speechConfig, NullLogger<SpeechReview>.Instance);
            Check.That(rankedReview.UsesModel && rankedReview.Rank(findings)[0].Quote == "“Office.”" &&
                SpeechReview.Scan(corpus).Select(row => row.Quote).SequenceEqual(findings.Select(row => row.Quote)),
                "configured weights order the same source findings without editing their attribution");
        }
        finally { File.Delete(file); }
        Console.WriteLine("Passed local scoring, confirmation, abstention and speaker review checks.");
    }

    private sealed class Fallback : ILocalActionInterpreter
    {
        public bool Enabled => true;
        internal int Calls { get; private set; }
        public Task<int?> SuggestAsync(string request, string passage, IReadOnlyList<string> choices)
        {
            Calls++;
            return Task.FromResult<int?>(0);
        }
    }
}
