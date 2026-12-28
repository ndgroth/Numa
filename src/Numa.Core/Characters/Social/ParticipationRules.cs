using System.Text.Json.Serialization;

namespace Numa.Core;

// Activity and circumstances are edition vocabulary. The viewpoint is
// the other participant. Neither labels nor relationship scores grant access.
public sealed record ParticipationScope(string PartnerId, string Activity, string Circumstances);

// Titles are chosen for one sequence, between these two people. A title
// in the cast register or an earlier sequence never supplies a role.
public sealed record NegotiatedRoles(string ViewpointRole, string PartnerRole, string Limit, string StopSignal)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Intimate { get; init; }
}

public sealed record ParticipationDecision(ParticipationScope Scope, string Kind, string Evidence)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NegotiatedRoles? Roles { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Leads { get; init; }
    [JsonIgnore] public bool UsesRoles => Roles != null || Leads != null || Kind == "checked-in";
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? Stages { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? Witnesses { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Stage { get; init; }
    [JsonIgnore]
    public bool UsesSequence => Stages != null || Stage != null || Witnesses != null ||
        Kind is "suspended" or "resumed" or "honoured" or "ignored";
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PartnerEvidence { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? ValidForMinutes { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ByPartner { get; init; }
}

public sealed record ParticipationRequirement(ParticipationScope Scope, string Kind);

// The recorded conduct and the participant's boundary can differ. The
// quotation itself stays in the committed passage, in its original voice.
public sealed record ParticipationReceipt(string ViewpointId, ParticipationScope Scope, string Kind,
    string? Boundary, string? SetBy, int? AgreementRevision)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ParticipationProgress? Progress { get; init; }

    internal bool Matches(ParticipationRequirement guard) => Scope == guard.Scope &&
        (Kind == guard.Kind || Boundary == guard.Kind ||
         guard.Kind == "completed" && Kind == "voluntary" && Progress is { } p && p.Completed == p.Total);
}

public sealed record ParticipationProgress(int Completed, int Total, int Deadline, bool Paused)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NegotiatedRoles? Roles { get; init; }
}

public sealed partial class StoryAction
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ParticipationDecision? Participation { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ParticipationRequirement? ParticipationRequires { get; init; }
}

internal static partial class ParticipationRules
{
    private static bool Recognized(Scene scene, Reading state, string other) =>
        scene.People.Any(p => p.Id == other && !p.Masked) &&
        CharacterReality.Identity(state, other, scene.ViewpointId) is not { State: not "recognized" };

    private static bool Heard(Scene scene, Reading state, StoryAction action, string speaker, string listener, string words)
    {
        var line = action.Speech.Single(s => s.CharacterId == speaker &&
            action.Passage.AsSpan(s.Start, s.Length).SequenceEqual(words));
        return CharacterDialogue.TryLanguage(scene, speaker, listener, out var language) &&
            Attention.Full(scene, state, speaker, listener, language, words, line.Delivery, null,
                state.Revision, [], namedListener: true);
    }

    // The two reviewed statements are for one next decision in this encounter.
    // Any intervening turn, even an unclassified utterance, requires a fresh
    // exchange. Paging does not commit a turn. A former agreement is history.
    private static bool Current(Scene scene, Reading state, StoryAction action, ParticipationDecision step)
    {
        if (state.Turns.LastOrDefault() is not { Participation: { Kind: "agreed" } grant } prior ||
            prior.Revision != state.Revision || prior.FromSceneId != scene.Id || prior.SceneId != scene.Id ||
            grant.ViewpointId != scene.ViewpointId || grant.Scope != step.Scope || prior.Minute > state.Minute ||
            scene.Actions.Find(a => a.Id == prior.ActionId) is not
                { Participation: { Kind: "agreed", ValidForMinutes: int span } agreement } offer ||
            agreement.Scope != step.Scope || agreement.Stages != null || step.Stage != null) return false;
        if (step.Kind == "withdrawn") return true;
        return (long)state.Minute + WorldRules.Duration(scene, action) <= (long)prior.Minute + span &&
            offer.SituationRequires.All(r => Situations.Meets(state, r, scene.ViewpointId)) &&
            InContext(SceneContinuity.Passage(scene, state), step.Scope.Circumstances);
    }

    // Historical consequences can outlast the encounter. An unplayed
    // choice, a different history or another character's private turn
    // supplies no evidence. Keep retrospective work bounded.
    private static ParticipationReceipt? Latest(BookEdition book, Scene scene, Reading state, ParticipationScope scope)
    {
        for (int i = state.Turns.Count - 1; i >= Math.Max(0, state.Turns.Count - 4096); i--)
        {
            var turn = state.Turns[i];
            if (turn.Participation is not { } entry || entry.Scope != scope || entry.ViewpointId != scene.ViewpointId ||
                turn.Revision != i + 1 || turn.Minute > state.Minute ||
                book.FindScene(turn.FromSceneId) is not { } origin || origin.HistoryScope != scene.HistoryScope ||
                origin.Chapter > scene.Chapter || origin.ViewpointId != scene.ViewpointId ||
                origin.Actions.Find(a => a.Id == turn.ActionId)?.Participation is not { } decision ||
                decision.Kind != entry.Kind || decision.Scope != scope) continue;
            return entry;
        }
        return null;
    }

    internal static bool Eligible(BookEdition book, Scene scene, Reading state, StoryAction action)
    {
        if (action.ParticipationRequires is { } requirement)
        {
            var last = Latest(book, scene, state, requirement.Scope);
            if (last == null || !last.Matches(requirement) ||
                CharacterReality.Masked(scene, state, requirement.Scope.PartnerId)) return false;
        }
        if (action.Participation is not { } step) return true;
        var other = step.Scope.PartnerId;
        if (!Recognized(scene, state, other)) return false;
        if (step.Kind == "checked-in")
        {
            var prior = Latest(book,scene,state,step.Scope);
            return prior is { Kind:"withdrawn" or "refused" or "honoured" or "ignored" or "pressured" or "imposed" } ||
                prior is { Kind:"voluntary" } && (prior.Progress is not { } p || p.Completed == p.Total);
        }
        if (step.ByPartner && !Heard(scene, state, action, other, scene.ViewpointId, step.Evidence)) return false;
        if (step.UsesSequence || step.Kind == "withdrawn" && state.Turns.LastOrDefault()?.Participation?.Progress != null)
            return SequenceEligible(book, scene, state, action, step);
        return step.Kind switch
        {
            "agreed" => scene.People.Any(p => p.Id == other && p.CanConverse) &&
                InContext(SceneContinuity.Passage(scene, state), step.Scope.Circumstances) &&
                Heard(scene, state, action, scene.ViewpointId, other, step.Evidence) &&
                Heard(scene, state, action, other, scene.ViewpointId, step.PartnerEvidence!),
            "voluntary" or "withdrawn" => Current(scene, state, action, step),
            _ => true
        };
    }

    internal static ParticipationReceipt? Receipt(BookEdition book, Scene scene, Reading before, StoryAction action)
    {
        if (action.Participation is not { } step) return null;
        if (step.Stages != null || step.Stage != null || step.Kind is "resumed" or "suspended" ||
            step.Kind == "withdrawn" && before.Turns.LastOrDefault()?.Participation?.Progress != null)
            return SequenceReceipt(scene, before, action, step);
        var who = step.ByPartner ? step.Scope.PartnerId : scene.ViewpointId;
        var prior = step.Kind is "imposed" or "pressured" or "asked" or "paused" or "honoured" or "ignored" or "checked-in"
            ? Latest(book, scene, before, step.Scope) : null;
        var boundary = step.Kind is "withdrawn" or "refused" ? step.Kind : prior?.Boundary;
        return new(scene.ViewpointId, step.Scope, step.Kind, boundary, prior?.SetBy ?? (boundary == null ? null : who),
            step.Kind is "voluntary" or "withdrawn" ? before.Revision : null);
    }
}
