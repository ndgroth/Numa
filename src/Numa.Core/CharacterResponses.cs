namespace Numa.Core;

// The published contract contains an approved observable consequence, never
// the profile, trait label, motive, suggested interpretation or editorial note.
public sealed record CharacterResponse(string Id, string ActorId, string SubjectId, StoryTrigger Cause,
    StoryTrigger Effect, string Passage, int Strength)
{
    public StoryTrigger? Repair { get; init; }
    public StoryTrigger? Opportunity { get; init; }
    public int? ExpiresMinutes { get; init; }
    public bool Spoken { get; init; }
    public bool NoticesCue { get; init; }
    public string? GoalFact { get; init; }
    public SocialRequirement? Boundary { get; init; }
    public ExperienceRequirement? Knowledge { get; init; }
    public string? Development { get; init; }
    public bool FavorsTrust { get; init; }
}

// Store the actual observers at the moment of the choice. Looking at the
// current cast on a later visit would give absent people the same memory.
public sealed record ResponseTrace(string? ResponseId, int? CauseRevision, IReadOnlyList<string> Witnesses)
{
    internal bool Matches(ResponseTrace? other) => other != null && ResponseId == other.ResponseId &&
        CauseRevision == other.CauseRevision && Witnesses.SequenceEqual(other.Witnesses);
}

internal sealed class ResponseIndex
{
    private readonly ILookup<StoryTrigger, CharacterResponse> effects;
    private readonly ILookup<StoryTrigger, CharacterResponse> opportunities;
    private readonly ILookup<StoryTrigger, string> observers;
    private readonly HashSet<(StoryTrigger, string)> specific;
    private readonly Dictionary<string, CharacterResponse> spoken;

    private ResponseIndex(IReadOnlyList<CharacterResponse> rules)
    {
        effects = rules.ToLookup(r => r.Effect);
        opportunities = rules.Where(r => r.Opportunity != null).ToLookup(r => r.Opportunity!);
        spoken = rules.Where(r => r.Spoken).ToDictionary(r => r.Id, StringComparer.Ordinal);
        specific = rules.Where(r => r.NoticesCue).Select(r => (r.Cause, r.ActorId)).ToHashSet();
        observers = rules.SelectMany(r => new[] { r.Cause, r.Repair }.OfType<StoryTrigger>()
            .Select(cue => (cue, r.ActorId))).Distinct().ToLookup(x => x.cue, x => x.ActorId);
    }

    internal List<SpokenSpan>? Speech(ResponseTrace? trace, string passage, List<SpokenSpan> original)
    {
        if (trace?.ResponseId is not string id || !spoken.TryGetValue(id, out var rule)) return null;
        var offset = passage.Length - rule.Passage.Length;
        var result = new List<SpokenSpan>(original);
        foreach (var range in SpeechAttribution.QuotationRanges(rule.Passage))
            result.Add(new(offset + range.Start.Value, range.End.Value - range.Start.Value, rule.ActorId));
        return result.Count == 0 ? null : result;
    }

    internal static ResponseIndex? Bind(BookEdition book)
    {
        if (book.Responses == null) return null;
        if (book.FormatVersion < 24 || book.Responses.Count is < 1 or > 1024)
            throw new BookValidationException("Character responses need format 24 and 1 to 1,024 approved entries.");
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var rule in book.Responses)
        {
            if (rule == null || !Text(rule.Id, 120) || !ids.Add(rule.Id) ||
                rule.Strength is < 1 or > 4 || !Text(rule.Passage, 500) ||
                rule.ExpiresMinutes is < 1 or > 525600 || rule.ActorId == rule.SubjectId ||
                rule.SubjectId == "source-narrator" || !Text(rule.ActorId, 200) || !Text(rule.SubjectId, 200) ||
                !book.CastById!.ContainsKey(rule.ActorId) || !book.CastById.ContainsKey(rule.SubjectId))
                throw new BookValidationException("Invalid actor, strength, duration, passage or response ID.");
            ValidateSites(book, rule);
        }
        var index = new ResponseIndex(book.Responses);
        if (index.effects.Any(group => group.Count() > 32) || index.opportunities.Any(group => group.Count() > 32) ||
            index.observers.Any(group => group.Count() > 32))
            throw new BookValidationException("A choice supports up to 32 competing responses, offers or witnesses.");
        foreach (var group in index.opportunities)
        {
            var key = group.Key;
            var scene = book.ScenesById[key.SceneId];
            if (index.effects.Contains(key) || index.observers.Contains(key) ||
                !scene.Actions.Any(a => a.Id != key.ActionId && !index.opportunities.Contains(new(scene.Id, a.Id)) &&
                    a.To != null && a.To != scene.Id && a.Requires.Count == 0 && a.Forbids.Count == 0 &&
                    !a.NeedsSituation && a.Object == null && a.Held == null && !ReadingControls.Memory(a)))
                throw new BookValidationException("A response opportunity needs an independent way forward.");
        }
        return index;
    }

    private static bool Text(string? text, int limit) =>
        !string.IsNullOrWhiteSpace(text) && text.Length <= limit && !text.Any(char.IsControl);

    private static void ValidateSites(BookEdition book, CharacterResponse rule)
    {
        Scene Site(StoryTrigger key)
        {
            if (key == null || !Text(key.SceneId, 200) || !Text(key.ActionId, 200) ||
                book.FindScene(key.SceneId) is not { Ending: false } scene || scene.ViewpointId != rule.SubjectId ||
                !scene.People.Any(p => p.Id == rule.ActorId) ||
                scene.Actions.FirstOrDefault(a => a.Id == key.ActionId) is not { } action ||
                ReadingControls.Utility(action) || action.Timing != null || action.Inspection != null ||
                action.Discretion != null || action.Message != null ||
                action.To != null && book.FindScene(action.To)?.ViewpointId != rule.SubjectId)
                throw new BookValidationException($"Check the triggers, participants and viewpoint of response '{rule.Id}'.");
            return scene;
        }
        var cause = Site(rule.Cause);
        var effect = Site(rule.Effect);
        if (cause.Chapter > effect.Chapter ||
            rule.Repair is { } repair && (repair == rule.Cause || repair == rule.Effect || Site(repair).Chapter < cause.Chapter) ||
            rule.Opportunity is { } offer && Site(offer).Chapter < effect.Chapter ||
            rule.Spoken && !effect.People.Any(p => p.Id == rule.ActorId && p.CanConverse) ||
            !rule.Spoken && SpeechAttribution.QuotationRanges(rule.Passage).Any() ||
            rule.Knowledge is { } knowledge && (!Text(knowledge.Key, 120) || !Text(knowledge.State, 120)) ||
            rule.GoalFact is { } goal && (!book.FactsById.TryGetValue(goal, out var fact) ||
                !fact.KnownTo.Contains(rule.ActorId) && fact.Relationship?.From != rule.ActorId) ||
            rule.Development is { } track && effect.World?.Development?.Any(t =>
                t.Actor(effect) == rule.ActorId && t.Key == track) != true ||
            rule.Boundary is { } boundary && (boundary.SubjectId != rule.SubjectId ||
                boundary.Aspect is not ("trust" or "loyalty" or "suspicion" or "resentment" or "reputation") ||
                boundary.Minimum < -10 || boundary.Minimum > boundary.Maximum || boundary.Maximum > 10))
            throw new BookValidationException($"Check the chronology, communication and actor evidence of '{rule.Id}'.");
    }

    // Classification for ranking actions that have already passed Eligible.
    internal bool IsOpportunity(Scene scene, StoryAction action) =>
        opportunities.Contains(new(scene.Id, action.Id));

    // Only the most recent witnessed cue can earn an offer. A fresh signal,
    // a witnessed correction or spending the offer closes the previous one.
    internal bool Eligible(Scene scene, Reading state, StoryAction action)
    {
        var key = new StoryTrigger(scene.Id, action.Id);
        if (!opportunities.Contains(key)) return true;
        foreach (var rule in opportunities[key])
        {
            if (!CanParticipate(scene, state, rule)) continue;
            var cause = LastCue(rule, state);
            if (cause == null) continue;
            for (int i = state.Turns.Count - 1; i >= 0; --i)
            {
                var turn = state.Turns[i];
                if (turn.Revision < cause || key.Matches(turn)) break;
                if (turn.Response?.ResponseId == null || !rule.Effect.Matches(turn)) continue;
                // A new decision at this site replaces its earlier, competing offer.
                if (turn.Response.ResponseId == rule.Id && turn.Response.CauseRevision == cause) return true;
                break;
            }
        }
        return false;
    }

    private static int? LastCue(CharacterResponse rule, Reading state)
    {
        for (int i = state.Turns.Count - 1; i >= 0; --i)
        {
            var turn = state.Turns[i];
            if (rule.ExpiresMinutes is int duration && state.Minute - turn.Minute >= duration) return null;
            if (turn.Response?.Witnesses.Contains(rule.ActorId) != true) continue;
            if (rule.Repair?.Matches(turn) == true) return null;
            if (rule.Cause.Matches(turn)) return turn.Revision;
        }
        return null;
    }

    // One answer settles the competing observations already made at that
    // point, even when different witnesses saw different earlier actions.
    private static bool Answered(Reading state, StoryTrigger effect, int cause)
    {
        for (int i = state.Turns.Count - 1; i >= 0; --i)
        {
            var turn = state.Turns[i];
            if (turn.Revision < cause) break;
            if (turn.Response?.ResponseId != null && effect.Matches(turn)) return true;
        }
        return false;
    }

    private static bool Present(Scene scene, Reading state, string actor) =>
        CharacterReality.ActorPresent(scene, state, actor) && !CharacterReality.Masked(scene, state, actor) &&
        CharacterReality.Identity(state, actor, scene.ViewpointId) is not { State: not "recognized" };

    internal (string Passage, string? To, ResponseTrace? Response) Resolve(BookEdition book, Scene scene,
        Reading state, StoryAction action, string passage, string? to)
    {
        var key = new StoryTrigger(scene.Id, action.Id);
        if (!effects.Contains(key) && !observers.Contains(key)) return (passage, to, null);
        var witnesses = observers[key].Where(id => Present(scene, state, id) &&
            Attention.Sees(scene, scene.ViewpointId, id, specific.Contains((key, id)))).ToArray();
        CharacterResponse? winner = null;
        int? cause = null;
        var best = int.MinValue;
        foreach (var rule in effects[key])
        {
            var revision = rule.Cause == key ? witnesses.Contains(rule.ActorId) ? state.Revision + 1 : (int?)null
                : LastCue(rule, state);
            if (revision == null || Answered(state, key, revision.Value) ||
                !CanRespond(book, scene, state, rule)) continue;
            var score = Score(scene, state, rule);
            if (score < best || score == best && string.CompareOrdinal(rule.Id, winner?.Id) >= 0) continue;
            (winner, best, cause) = (rule, score, revision);
        }
        if (winner == null && witnesses.Length == 0) return (passage, to, null);
        var trace = new ResponseTrace(winner?.Id, cause, witnesses);
        return (winner == null ? passage : passage + "\n\n" + winner.Passage, to, trace);
    }

    // A reply records what happened. Taking the offer later still requires
    // the actor's current knowledge and relationship with this subject.
    private static bool CanParticipate(Scene scene, Reading state, CharacterResponse rule) =>
        Present(scene, state, rule.ActorId) && !CharacterReality.Interrupted(state) &&
        (rule.Knowledge == null || CharacterReality.Meets(state, rule.ActorId, rule.Knowledge)) &&
        (rule.Boundary == null || SocialDynamics.Meets(state, rule.ActorId, rule.Boundary));

    private static bool CanRespond(BookEdition book, Scene scene, Reading state, CharacterResponse rule)
    {
        var actor = rule.ActorId;
        if (!CanParticipate(scene, state, rule) ||
            !PassageSafety.Allows(book, scene, state, rule.Passage)) return false;
        if (!rule.Spoken) return Attention.Sees(scene, actor, rule.SubjectId);
        return scene.People.Any(p => p.Id == actor && p.CanConverse) &&
            CharacterDialogue.TryLanguage(scene, actor, rule.SubjectId, out var language) &&
            Attention.Full(scene, state, actor, rule.SubjectId, language, rule.Passage, null, null, state.Revision, []);
    }

    private static int Score(Scene scene, Reading state, CharacterResponse rule)
    {
        var score = rule.Strength;
        if (rule.GoalFact != null && state.Facts.Contains(rule.GoalFact)) score += 4;
        if (rule.Development is { } key && scene.World?.Development?.FirstOrDefault(t =>
                t.Key == key && t.Actor(scene) == rule.ActorId) is { } track &&
            CharacterGrowth.Known(scene, state, track) && CharacterGrowth.Meets(scene, state, track)) score += 2;
        if (rule.FavorsTrust)
        {
            var attitude = SocialDynamics.Attitude(state, rule.ActorId, rule.SubjectId);
            score += Math.Clamp(attitude.Trust + attitude.Loyalty - attitude.Resentment - attitude.Suspicion, -4, 4);
            if (Negotiations.Known(state, rule.ActorId).Any(p => p.Debtor == rule.ActorId &&
                p.Creditor == rule.SubjectId && p.Status == "accepted")) score += 3;
        }
        return score;
    }
}
