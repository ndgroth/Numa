using Numa.Core;

namespace Numa.Web.Services;

public sealed record ProfileInspection(int Chapter, int Minute, string Viewpoint,
    IReadOnlyList<ProfileExchange> Exchanges, IReadOnlyList<ProfileEffect> Effects,
    IReadOnlyList<ProfileSuggestion> Suggestions, IReadOnlyDictionary<string, string> Names,
    IReadOnlyList<ProfileAssessment> Assessments)
{
    internal string Name(string id) => Names.GetValueOrDefault(id) ?? "Unnamed character";
    internal static string EvidenceKind(string kind) => kind switch
    {
        "decision" => "Private decision",
        "witnessed" => "Witnessed action",
        "heard" => "Heard action",
        "dialogue" => "Heard words",
        _ => "Observation"
    };
}

public sealed record ProfileExchange(int Revision, int Chapter, string Actor, string Target,
    string Outcome, string? Line, ProfileReaction? Reaction)
{
    internal IReadOnlyList<string> Causes { get; init; } = [];
}
public sealed record ProfileSuggestion(string Label, ChoicePreference Preference);

internal sealed partial class CharacterProfileService
{
    // The local developer check and ownership check are required on every
    // open. Never project these details into a public ReadingView.
    internal async Task<ProfileInspection> InspectAsync(Guid id, int revision, CancellationToken token)
    {
        var owner = await access.OwnerAsync(token);
        var row = await store.GetAsync(owner, id, last, token);
        if (revision != row.Revision)
            throw new InvalidOperationException("The reading changed. Reopen this profile.");
        var edition = (await profiles.OpenAsync(catalog.For(row.Save), token)).Edition;
        token.ThrowIfCancellationRequested();
        var state = row.Save.State;
        var scene = edition.Scene(state.SceneId);
        var book = edition.Book;
        var names = Cast.For(edition, row.Save).Names;
        var exchanges = new List<ProfileExchange>();
        foreach (var entry in state.SocialHistory.TakeLast(4096).Reverse())
        {
            if (entry.Kind != "exchange" || entry.Revision <= 0 || entry.Revision > state.Revision ||
                entry.Revision > state.Turns.Count || entry.Minute > state.Minute ||
                book.FindScene(entry.SceneId) is not { } origin || origin.HistoryScope != scene.HistoryScope ||
                state.Turns[entry.Revision - 1] is not { } turn || turn.Revision != entry.Revision ||
                (entry.Response == "initiative" ? turn.SceneId : turn.FromSceneId) != origin.Id ||
                origin.ViewpointId != entry.SubjectId) continue;
            var line = entry.Detail is { Length: > 240 } text ? text[..240] + "…" : entry.Detail;
            exchanges.Add(new(entry.Revision, origin.Chapter, entry.ActorId, entry.SubjectId,
                Outcome(entry), line, entry.ProfileReaction)
            {
                Causes = EarlierEvents(entry)
            });
            if (exchanges.Count == 5) break;
        }
        IReadOnlyList<string> EarlierEvents(SocialChange entry)
        {
            if (entry.ProfileReaction is not { } response) return [];
            var references = (response.Causes ?? []).Take(4).Concat(response.EpisodeRevision is int r ? [r] : [])
                .Where(i => i > 0 && i < entry.Revision).Distinct().Take(4);
            var results = new List<string>();
            foreach (int i in references)
            {
                var old = state.Turns[i - 1];
                if (old.Revision != i || book.FindScene(old.FromSceneId) is not { } location ||
                    location.HistoryScope != scene.HistoryScope) continue;
                var reason = ProfileTimeline.TurningPoints(book, state, entry.ActorId, entry.SubjectId)
                    .FirstOrDefault(p => p.Revision == i)?.Reason ??
                    ProfileTimeline.Episodes(book, state, entry.ActorId, entry.SubjectId)
                        .FirstOrDefault(p => p.Revision == i)?.Event;
                results.Add($"Ch. {location.Chapter} · Turn {i}" + (reason == null ? "" : $" · {reason}"));
            }
            return results;
        }

        var menu = row.Save.Moments[^1].Menu?.Take(StoryEngine.MaximumSuggestions).ToArray() ?? [];
        var weights = ProfileTimeline.ExplainChoices(book, state, menu.Select(card => card.Id).ToArray());
        var suggestions = menu.Where(c => weights.ContainsKey(c.Id))
            .Select(c => new ProfileSuggestion(c.Label, weights[c.Id])).ToArray();
        last = row;
        return new(scene.Chapter, ProfileTimeline.Elapsed(book, state),
            names.GetValueOrDefault(scene.ViewpointId) ?? "Original narration", exchanges,
            ProfileTimeline.RecentEffects(book, state), suggestions, names, ProfileTimeline.RecentAssessments(book, state));
    }

    private static string Outcome(SocialChange entry) => entry.Response switch
    {
        "refused" or "decline" or "Guarded" => "Refusal",
        "inviting" or "Open" => "Invitation to continue",
        "clarifying" or "clarify" or "Ask" => "Follow-up question",
        "challenge" => "Challenge",
        "deferred" or "defer" => "Deferral",
        "silent" or "reviewed-silence" => "Silence",
        "signal" or "reviewed-signal" => "Signal",
        "initiative" => "Spoke first",
        _ => "Response"
    };
}
