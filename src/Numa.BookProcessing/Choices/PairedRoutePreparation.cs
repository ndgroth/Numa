using Numa.Core;
using Numa.Web.Services;

namespace Numa.BookStudio;

public sealed record PairedRouteProposal(PairedStory Story, StudioEvidence Evidence, bool Approved = false);

internal static class PairedRoutePreparation
{
    private sealed record Encounter(string[] Roles, int Chapter, SourceParagraph Paragraph, int Strength);
    private sealed record Reply(string Title, RolePassage[] Views, string[][] Endings, int[][] Next, SharedRule[]? Rules = null);

    private const string Directions = """
        Write a short two-player adaptation of this one source encounter. Give each named character a separate
        viewpoint and two concrete actions they can take. The choices must express their different interests or ways
        of taking part. Each player must be able to affect the shared outcome. Respect what each character can do,
        knows and can observe at this moment. Preserve the setting, chronology, voice and private disclosures.
        Derive consequences from the combination of choices. Show each consequence from both viewpoints.
        An invented consequence is an optional divergence from this encounter. Do not copy future information into
        the scene, use players as narrators with access to private thoughts, or write actionable instructions for harm.
        If the excerpt cannot support both roles acting in the same encounter, return a title of "" and empty arrays.
        Return {"title":"...","views":[{"pages":["one short opening passage"],"choices":["first","second"]},
        {"pages":["one short opening passage"],"choices":["first","second"]}],
        "endings":[["first player's ending","second player's ending"], ["...","..."]],"next":[[0,1],[1,0]]}.
        There are two to four distinct endings. The zero-based matrix rows are the first player's choices and
        the columns are the second player's choices. Use each ending and use exactly one page per viewpoint.
        """;

    private const string GroupDirections = """
        Write a three-reader adaptation of this one source encounter. Use only the named participants and keep their
        supplied order. Give each a distinct perspective and two feasible intentions. Keep knowledge private to the
        characters who can observe it. Preserve the source chronology, voice, relationships and physical constraints.
        Write two to four outcomes with one short page for each role. Show the consequence of each outcome to each
        role. Treat variations as optional divergences. Never write instructions for real-world harm. If the source
        gives one of these characters nothing meaningful to decide, return an empty title and empty arrays.
        Return {"title":"...","views":[{"pages":["..."],"choices":["...","..."]},"..."],
        "endings":[["one page per role"],["one page per role"]],"next":[],"rules":[
        {"choices":[{"seat":0,"choice":0},{"seat":1,"choice":1}],"to":1},{"to":2}]}.
        Use exactly three views and three pages per ending array, one per role. Seats and choices are zero-based.
        Rules are checked from first to last. Rule destinations start at 1 for the first ending. The last rule must
        be unconditional. Each role needs a choice that changes the outcome. Use only choices and destinations in
        the rules and leave next empty. Cover each ending; use specific rules for conflicts and a fallback otherwise.
        """;

    internal static async Task<StudioDraft> PrepareAsync(StudioDraft draft, ImportedBook source, IStoryProvider provider,
        string cache, CancellationToken token)
    {
        if (!draft.IncludesCompleteSource) return draft;
        var cast = draft.Cast.ToDictionary(person => person.Id, StringComparer.Ordinal);
        var book = new BookEdition { Characters = cast.Values.Select(person => new StoryCharacter { Id = person.Id, Name = person.Name }).ToList() };
        var paragraphs = source.Chapters.SelectMany(chapter => chapter.Paragraphs).ToDictionary(p => p.Id, StringComparer.Ordinal);
        var existing = draft.PairedRoutes.Select(route => RoleKey(route.Story.Roles)).ToHashSet(StringComparer.Ordinal);
        var candidates = draft.Scenes.Where(scene => scene.Viewpoint != FullBookCompiler.BaselineId && scene.Choices.Count > 0)
            .SelectMany(scene => scene.Evidence.Select(evidence => (Scene: scene, evidence.ParagraphId)))
            .GroupBy(item => item.ParagraphId, StringComparer.Ordinal)
            .SelectMany(group => FindEncounters(group.Select(item => item.Scene), paragraphs.GetValueOrDefault(group.Key)))
            .GroupBy(scene => RoleKey(scene.Roles), StringComparer.Ordinal).Where(pair => !existing.Contains(pair.Key))
            .Select(pair => (Best: pair.OrderByDescending(scene => scene.Strength).ThenBy(scene => scene.Chapter).First(),
                Chapters: pair.Select(scene => scene.Chapter).Distinct().Count()))
            .OrderByDescending(pair => pair.Best.Strength).ThenByDescending(pair => pair.Chapters).ThenBy(pair => pair.Best.Chapter)
            .Select(pair => pair.Best).ToArray();
        var encounters = candidates.Where(encounter => encounter.Roles.Length == 3).Take(2)
            .Concat(candidates.Where(encounter => encounter.Roles.Length == 2))
            .Take(Math.Max(0, 8 - draft.PairedRoutes.Count)).ToArray();
        if (encounters.Length == 0) return draft;

        var calls = new StudioModelCalls(provider, Directory.CreateDirectory(cache).FullName);
        var proposals = new List<PairedRouteProposal>(draft.PairedRoutes);
        foreach (var encounter in encounters)
        {
            token.ThrowIfCancellationRequested();
            var roles = encounter.Roles;
            var group = roles.Length == 3;
            var quote = encounter.Paragraph.Text[..Math.Min(encounter.Paragraph.Text.Length, 2000)];
            var input = new { draft.Setting.Period, draft.Voice, chapter = encounter.Chapter,
                participants = roles.Select(id => cast[id].Name), excerpt = quote };
            PairedStory Build(Reply value) => new(group ? 2 : 1, value.Title, $"Adapted from Chapter {encounter.Chapter}.", roles,
                [new(value.Title, value.Views, value.Next) { Rules = value.Rules }, .. value.Endings.Select(ending => new SharedSection("The outcome",
                    ending.Select(page => new RolePassage([page], [])).ToArray(), []))]);

            try
            {
                var reply = await calls.ReadAsync<Reply>(group ? "group encounter" : "paired encounter", StoryTask.Prose,
                    group ? GroupDirections : Directions, input, value =>
                {
                    if (value.Title.Length == 0 && value.Views.Length == 0 && value.Endings.Length == 0 && value.Next.Length == 0) return;
                    if (value.Title.Length is < 1 or > 120 || value.Views.Length != roles.Length ||
                        value.Views.Any(view => view is not { Pages.Length: 1, Choices.Length: 2 }) ||
                        value.Endings is not { Length: >= 2 and <= 4 } || value.Endings.Any(ending => ending?.Length != roles.Length) ||
                        (group && (value.Rules is not { Length: > 1 } || value.Rules.Any(rule => rule is null ||
                            rule.Requires is not null || rule.Forbids is not null || rule.Add is not null || rule.Remove is not null))))
                        throw new InvalidDataException("Provide a view and two choices per role, and two to four endings.");
                    ValidateStory(Build(value), book);
                }, token, maxTokens: group ? 3000 : 2000);
                if (reply.Title.Length > 0) proposals.Add(new(Build(reply), new(encounter.Paragraph.Id, quote)));
            }
            catch (InvalidDataException)
            {
                // A failed proposal must not prevent the original book from compiling.
            }
        }
        return draft with { PairedRoutes = proposals };
    }

    private static IEnumerable<Encounter> FindEncounters(IEnumerable<AdaptedScene> moments, SourceParagraph? paragraph)
    {
        if (paragraph is null) yield break;
        var scenes = moments.DistinctBy(scene => scene.Viewpoint).OrderBy(scene => scene.Viewpoint, StringComparer.Ordinal).Take(12).ToArray();
        for (var first = 0; first < scenes.Length; first++)
        for (var second = first + 1; second < scenes.Length; second++)
        {
            var a = scenes[first];
            var b = scenes[second];
            var strength = Connection(a, b);
            if (strength == 0) continue;
            yield return new([a.Viewpoint, b.Viewpoint], a.Chapter, paragraph, strength);
            foreach (var c in scenes.Skip(second + 1))
            {
                var left = Connection(a, c);
                var right = Connection(b, c);
                if (left > 0 && right > 0) yield return new([a.Viewpoint, b.Viewpoint, c.Viewpoint], a.Chapter, paragraph,
                    Math.Min(strength, Math.Min(left, right)));
            }
        }
    }

    private static int Connection(AdaptedScene scene, AdaptedScene other)
    {
        var firstSeesSecond = scene.Present.Contains(other.Viewpoint);
        var secondSeesFirst = other.Present.Contains(scene.Viewpoint);
        if (scene.Chapter != other.Chapter || !(firstSeesSecond || secondSeesFirst)) return 0;
        var strength = firstSeesSecond && secondSeesFirst ? 2 : 1;
        if (scene.EncounterId is not null && scene.EncounterId == other.EncounterId) strength += 2;
        if (scene.Choices.Any(HasConsequence) && other.Choices.Any(HasConsequence)) strength += 2;
        return strength;
    }

    private static bool HasConsequence(SceneChoice choice) => choice.RelationshipTo is not null || choice.Exchange is not null ||
        choice.EmotionalReaction is not null || choice.SituationChanges is { Count: > 0 } || choice.ArcChanges.Count > 0 ||
        !string.IsNullOrWhiteSpace(choice.CallbackOutcome);

    private static string RoleKey(IEnumerable<string> roles) => string.Join('\n', roles.Order(StringComparer.Ordinal));

    internal static void ValidateStory(PairedStory story, BookEdition book)
    {
        try { story.Validate(book); }
        catch (BookValidationException ex) { throw new InvalidDataException(ex.Message, ex); }
        if (story.Version == 1 && !story.HasJointDecision)
            throw new InvalidDataException("Both roles must be able to affect a shared decision.");
    }
}
