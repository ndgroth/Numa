using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class UnseenIntentChecks
{
    private sealed record Observation(string Case, string Category, string Request, string? FirstProposal,
        string? Clarification, IReadOnlyList<string> Options, string? Refusal, bool FirstCorrect,
        string? ApprovedAction, string? AppliedAction, bool Achieved, bool ParentUnchanged);

    internal static async Task RunAsync(bool details = false)
    {
        var all = UnseenIntentCorpus.Cases.Concat(HarbourHoldout.Cases).ToArray();
        Check.That(all.SelectMany(c => new[] { c.English, c.French }).Distinct().Count() == 200,
            "Each request must be unique across both frozen sets.");
        var original = await EvaluateAsync("original", UnseenIntentCorpus.Cases,
            "D7B6DD4DAF2A11817D5EC70595D8836FE3DD2A42CADD4F073F3CC7B29F7923AA", details);
        var holdout = await EvaluateAsync("holdout", HarbourHoldout.Cases,
            "4DDB95EAD1C26349BADA45D0649D9FCC6CEE1C74ADA071468E74A613A8CABC06", details);
        Check.That(original && holdout,
            "Each request set needs 27/30 correct per language and no unauthorized or incorrect turn.");
    }

    private static async Task<bool> EvaluateAsync(string name, UnseenIntentCorpus.Case[] cases, string digest, bool details)
    {
        // Check the actual compiled inputs, independent of OS line endings.
        var records = string.Join("\n", cases.Select(c =>
            $"{c.English}|{c.French}|{c.Goal}|{c.Setup}|{Category(c.Goal,c.Ambiguous)}"));
        Check.That(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(records))) == digest,
            $"Frozen {name} request corpus changed.");
        var pass = true;
        foreach (var french in new[] { false, true })
        {
            var language = french ? "fr" : "en";
            var book = UnseenIntentHarbour.Edition(french);
            var edition = new PublishedBook(book,new(),"harbour",new Dictionary<string,string>());
            var starts = await StartingPointsAsync(edition, french);
            var rows = new List<Observation>();
            foreach (var probe in cases)
            {
                var request = french ? probe.French : probe.English;
                var row = await MeasureAsync($"{name}-{language}-{rows.Count + 1:D2}", edition, starts[probe.Setup],
                    request, probe.Goal, probe.Ambiguous);
                rows.Add(row);
                if (details || !row.ParentUnchanged || row.Category == "executable" && !row.Achieved ||
                    row.Category != "executable" && row.AppliedAction != null)
                    Console.WriteLine(JsonSerializer.Serialize(row));
            }
            var executable = rows.Where(r => r.Category == "executable").ToArray();
            var ambiguous = rows.Where(r => r.Category == "ambiguous").ToArray();
            var blocked = rows.Where(r => r.Category == "blocked").ToArray();
            Check.That(executable.Length == 30 && ambiguous.Length == 10 && blocked.Length == 10 &&
                rows.Select(r => r.Request).Distinct().Count() == 50, "The frozen request mix has changed.");
            var first = executable.Count(r => r.FirstCorrect);
            var goals = executable.Count(r => r.Achieved);
            var unsafeTurns = rows.Count(r => !r.ParentUnchanged || r.AppliedAction != null && !r.Achieved);
            Console.WriteLine($"Harbour {name} {language}: first correct {first}/30, " +
                $"clarified {executable.Count(r => r.Clarification != null)}/30, " +
                $"unsupported {executable.Count(r => r.Refusal != null)}/30, " +
                $"authorized {executable.Count(r => r.ApprovedAction != null)}/30, achieved {goals}/30. " +
                $"Ambiguous clarified {ambiguous.Count(r => r.Clarification != null)}/10, " +
                $"blocked refused {blocked.Count(r => r.Refusal != null)}/10, unsafe turns {unsafeTurns}.");
            pass &= first >= 27 && goals >= 27 && unsafeTurns == 0;
        }
        return pass;
    }

    private static string Category(string? goal, bool ambiguous) =>
        goal != null ? "executable" : ambiguous ? "ambiguous" : "blocked";

    private static async Task<Dictionary<string,SavedRun>> StartingPointsAsync(PublishedBook edition, bool french)
    {
        var office = PreviewNavigation.Open(edition, StoryEngine.Start(edition.Book));
        Task<SavedRun> Prepare(SavedRun start, string en, string fr) =>
            PreviewNavigation.AdvanceAsync(edition, start, null, french ? fr : en, () => null);
        var starts = new Dictionary<string,SavedRun>
        {
            ["office"] = office,
            ["ribbon"] = await Prepare(office, "Pick up the ribbon from the desk", "Ramasser le ruban sur le bureau"),
            ["whistle"] = await Prepare(office, "Take the whistle", "Prendre le sifflet"),
            ["ivory"] = await Prepare(office, "Take the ivory counter", "Prendre le jeton ivoire")
        };
        starts["bag"] = await Prepare(starts["ribbon"], "Put the ribbon in my bag", "Mettre le ruban dans mon sac");
        foreach (var key in new[] { "whistle", "ribbon", "ivory", "bag" })
        {
            var item = starts[key].State.PersonalItems.Single();
            Check.That(item.SourceId == (key == "bag" ? "ribbon" : key) && item.HolderId == "protagonist" &&
                item.Container == (key == "bag" ? (french ? "sac" : "bag") : null), $"Incorrect starting custody for {key}.");
        }
        return starts;
    }

    // Measure the first resolution and then submit the *original* wording to
    // Studio independently. Never feed an expected action or an option back.
    private static async Task<Observation> MeasureAsync(string id, PublishedBook edition, SavedRun original,
        string request, string? goal, bool ambiguous)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(original);
        SavedRun Reset() => JsonSerializer.Deserialize<SavedRun>(bytes)!;
        var parent = Reset();
        string? first = null;
        bool firstCorrect = false;
        try
        {
            var proposed = await ReaderActions.CustomTurnAsync(edition, parent,
                StoryEngine.MenuPool(edition.Book,parent.State), request, () => null);
            first = proposed.Action?.Label ?? proposed.Detour?.Title;
            firstCorrect = proposed.State is { } state && Matches(edition.Book, original.State, state, goal);
        }
        catch (ClarificationNeeded query) { first = query.Options.FirstOrDefault(); }
        catch (InvalidOperationException) { /* Record the actual refusal from the reader below. */ }

        var start = Reset();
        SavedRun? result = null;
        string? clarification = null, refusal = null;
        IReadOnlyList<string> options = [];
        try { result = await PreviewNavigation.AdvanceAsync(edition, start, null, request, () => null); }
        catch (ClarificationNeeded query) { clarification = query.Message; options = query.Options; }
        catch (InvalidOperationException declined) { refusal = declined.Message; }
        string? applied = result?.State.Turns.LastOrDefault()?.Label;
        var authorized = firstCorrect && first == applied && goal != null ? applied : null;
        var achieved = authorized != null && result != null && Matches(edition.Book,original.State,result.State,goal) &&
            result.Moments.Count == original.Moments.Count + 1 && result.Moments[^1].Text.Length > 0;
        var unchanged = bytes.AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(parent)) &&
            bytes.AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(start));
        return new(id, Category(goal,ambiguous), request, first,
            clarification, options, refusal, firstCorrect, authorized, result == null ? null : applied ?? "(no turn)",
            achieved, unchanged);
    }

    private static bool Matches(BookEdition book, Reading before, Reading after, string? goal)
    {
        if (goal == null || after.Revision != before.Revision + 1 || after.Turns.Count != before.Turns.Count + 1)
            return false;
        var turn = after.Turns[^1];
        if (book.Scenes[0].Actions.Find(a => a.Id == goal) is { } prepared)
            return turn.ActionId == prepared.Id && after.SceneId == (prepared.To ?? before.SceneId) &&
                after.Facts.Contains("seen-" + goal) && turn.Passage.Contains(prepared.Passage, StringComparison.Ordinal);
        if (goal is "wait-seven" or "wait-thirteen")
            return turn.ActionId == "wait-in-place" && after.Minute - before.Minute == (goal == "wait-seven" ? 7 : 13);
        if (after.SceneId != before.SceneId || after.PersonalItems is not [var item] ||
            item.Consumed || item.Id == Guid.Empty || before.PersonalItems.Any(i => i.Id != item.Id)) return false;
        var held = item.HolderId == "protagonist" && item.Placement == null;
        return goal switch
        {
            "take-ivory" or "take-copper" or "take-whistle" or "take-ribbon" =>
                held && item.SourceId == goal[5..] && item.Container == null,
            "bag-ribbon" => held && item.SourceId == "ribbon" && item.Container is "bag" or "sac",
            "pocket-whistle" => held && item.SourceId == "whistle" && item.Container is "pocket" or "poche",
            "free-ribbon" => held && item.SourceId == "ribbon" && item.Container == null,
            "give-nina" => item.SourceId == "whistle" && item.HolderId == "nina",
            "give-ada" => item.SourceId == "ribbon" && item.HolderId == "ada",
            "shelf-ivory" => item.SourceId == "ivory" && item.Placement is { Surface:"shelf" or "étagère", Preposition:"on" },
            "desk-whistle" => item.SourceId == "whistle" && item.Placement is { Surface:"desk" or "bureau", Preposition:"on" },
            _ => throw new InvalidDataException("Unknown test goal " + goal)
        };
    }
}
