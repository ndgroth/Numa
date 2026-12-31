using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Numa.Core;

namespace Numa.Intelligence;

// Claim numbers are the edition's stable location-first indexes. A receipt
// contains no manuscript, future outcome or model-authored replacement.
internal sealed record WovenPatch(int ClaimIndex, int Start, int AppliedRevision);

internal sealed record WovenScene(int Version, Guid ReadingId, string BookId, string Edition, string SceneId,
    string ViewpointId, string? HistoryScope, int Chapter, int Revision, string SourceHash,
    int? ArrivalIndex, IReadOnlyList<WovenPatch> Patches, string ResultHash)
{
    [JsonIgnore] public string Passage { get; init; } = "";
    // Keep environmental adaptation separate so a transient change of
    // weather cannot become a permanent edit to the underlying claims.
    [JsonIgnore] internal string? WorkingText { get; init; }
}

internal static class ChapterWeaving
{
    private const int Version = 1;

    internal static WovenScene? Update(Scene scene, Reading state, WovenScene? previous)
    {
        if (!Supported(scene,state)) return null;
        var sourceHash = SourceHash(scene);
        if (previous != null && !Bound(scene,state,previous,sourceHash)) return null;
        var arrival = SceneContinuity.ArrivalIndex(scene,state);
        var active = SceneContinuity.ChangedClaims(scene,state) ?? [];
        if (arrival == null && active.Count == 0) return null;

        var claims = Claims(scene,arrival);
        var patches = new List<WovenPatch>(active.Count);
        foreach (var index in active)
        {
            if (claims[index] is not { } claim) return null;
            var retained = previous?.Patches.FirstOrDefault(p => p.ClaimIndex == index);
            patches.Add(retained == null ? new(index,claim.Start,state.Revision) :
                retained.Start == claim.Start ? retained : retained with { Start = claim.Start });
        }

        // A different authored arrival can move, reorder or omit whole
        // clauses. Core binds their exact anchors to that opening at load.
        var opening = previous == null || previous.ArrivalIndex != arrival
            ? SceneContinuity.SavedOpening(scene,arrival,active)
            : Revise(scene,previous,patches,claims);
        if (opening == null) return null;
        var passage = StoryEnvironment.Adapt(scene,opening,state.Environment).Passage;
        return new(Version,state.Id,state.BookId,state.Edition,scene.Id,scene.ViewpointId,scene.HistoryScope,
            scene.Chapter,state.Revision,sourceHash,arrival,patches.AsReadOnly(),Hash(passage))
            { Passage = passage, WorkingText = opening.Passage };
    }

    // A newer reading revision can still use this draft, but only if every
    // current condition selects exactly the same arrival and set of clauses.
    internal static string? Read(Scene scene, Reading state, WovenScene woven)
    {
        if (!Supported(scene,state) || !Bound(scene,state,woven,SourceHash(scene)) ||
            SceneContinuity.ArrivalIndex(scene,state) != woven.ArrivalIndex) return null;
        var active = SceneContinuity.ChangedClaims(scene,state) ?? [];
        if (!active.SequenceEqual(woven.Patches.Select(p => p.ClaimIndex))) return null;
        var opening = SceneContinuity.SavedOpening(scene,woven.ArrivalIndex,active);
        var passage = StoryEnvironment.Adapt(scene,opening,state.Environment).Passage;
        return Hash(passage) == woven.ResultHash && (woven.Passage.Length == 0 || woven.Passage == passage) ? passage : null;
    }

    private static ResolvedOpening? Revise(Scene scene, WovenScene previous,
        IReadOnlyList<WovenPatch> next, IReadOnlyList<PassageClaim?> claims)
    {
        var source = SceneContinuity.SavedOpening(scene,previous.ArrivalIndex);
        var old = previous.Patches.Select(p => p.ClaimIndex).ToHashSet();
        var wanted = next.Select(p => p.ClaimIndex).ToHashSet();
        // A persisted draft is a recipe, not a second copy of the scene.
        // Hydrate only the previous recipe before applying the difference.
        var prior = previous.WorkingText == null
            ? SceneContinuity.SavedOpening(scene,previous.ArrivalIndex,old.ToArray())
            : new ResolvedOpening(previous.WorkingText,source.Speech,old.Select(i => claims[i]!).ToArray());
        if (!Matches(source.Passage,prior)) return null;
        var changed = new HashSet<int>(old);
        changed.SymmetricExceptWith(wanted);
        var text = prior.Passage;
        if (changed.Count > 0)
        {
            var result = new StringBuilder(text);
            // Descending positions refer to the unchanged prior draft, even
            // when an earlier replacement changes the length of a later span.
            foreach (var index in changed.OrderByDescending(i => claims[i]!.Start))
            {
                var claim = claims[index]!;
                int start = prior.Position(claim.Start);
                bool remove = old.Contains(index);
                var before = remove ? claim.Alternative : claim.Quote;
                var after = remove ? claim.Quote : claim.Alternative;
                if (start < 0 || start > text.Length - before.Length ||
                    !text.AsSpan(start,before.Length).SequenceEqual(before)) return null;
                result.Remove(start,before.Length).Insert(start,after);
            }
            text = result.ToString();
        }
        var opening = new ResolvedOpening(text,source.Speech,
            wanted.Select(i => claims[i]!).OrderBy(c => c.Start).ToArray());
        return opening with { Speech = source.Speech.Select(line => line with { Start = opening.Position(line.Start) }).ToArray() };
    }

    private static bool Matches(string original, ResolvedOpening prior)
    {
        var rest = prior.Passage.AsSpan();
        int cursor = 0;
        foreach (var claim in prior.Changes.OrderBy(c => c.Start))
        {
            if (claim.Start < cursor || claim.Start > original.Length - claim.Quote.Length ||
                !original.AsSpan(claim.Start,claim.Quote.Length).SequenceEqual(claim.Quote)) return false;
            var untouched = original.AsSpan(cursor,claim.Start - cursor);
            if (!rest.StartsWith(untouched,StringComparison.Ordinal)) return false;
            rest = rest[untouched.Length..];
            if (!rest.StartsWith(claim.Alternative,StringComparison.Ordinal)) return false;
            rest = rest[claim.Alternative.Length..];
            cursor = claim.Start + claim.Quote.Length;
        }
        return rest.SequenceEqual(original.AsSpan(cursor));
    }

    private static bool Supported(Scene scene, Reading state) =>
        state.Id != Guid.Empty && state.Revision >= 0 && state.Branch == null && ReadingWorld.Position(state) < 0 &&
        !string.IsNullOrEmpty(state.BookId) && !string.IsNullOrEmpty(state.Edition) &&
        (scene.Arrivals.Count != 0 || scene.Claims.Count != 0) &&
        scene.Claims.Count == scene.LocationClaims.Count + scene.SituationClaims.Count &&
        scene.Arrivals.All(a => a.Claims.Count == scene.Claims.Count);

    private static IReadOnlyList<PassageClaim?> Claims(Scene scene, int? arrival) =>
        arrival is int index ? scene.Arrivals[index].Claims : scene.Claims;

    private static bool Bound(Scene scene, Reading state, WovenScene woven, string sourceHash)
    {
        if (woven.Version != Version || woven.ReadingId != state.Id || woven.BookId != state.BookId ||
            woven.Edition != state.Edition || woven.SceneId != scene.Id || woven.Chapter != scene.Chapter ||
            woven.ViewpointId != scene.ViewpointId || woven.HistoryScope != scene.HistoryScope ||
            woven.Revision < 0 || woven.Revision > state.Revision || woven.SourceHash != sourceHash ||
            woven.ArrivalIndex is int index && (index < 0 || index >= scene.Arrivals.Count) ||
            woven.Patches == null || woven.Patches.Count > scene.Claims.Count) return false;
        var claims = Claims(scene,woven.ArrivalIndex);
        int last = -1;
        foreach (var patch in woven.Patches)
        {
            if (patch == null || patch.ClaimIndex <= last || patch.ClaimIndex >= claims.Count ||
                claims[patch.ClaimIndex]?.Start != patch.Start ||
                patch.AppliedRevision < 0 || patch.AppliedRevision > woven.Revision) return false;
            last = patch.ClaimIndex;
        }
        return true;
    }

    private static string SourceHash(Scene scene) => Convert.ToHexString(SHA256.HashData(
        JsonSerializer.SerializeToUtf8Bytes(new
        {
            scene.Passage, scene.Speech, scene.LocationClaims, scene.SituationClaims, scene.Arrivals,
            scene.SourceEntryOffset, scene.Interventions
        },JsonSerializerOptions.Web)));

    private static string Hash(string passage) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(passage)));
}
