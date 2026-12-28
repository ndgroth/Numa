using System.Runtime.CompilerServices;

namespace Numa.Core;

// Public projections are for the private inspector. They deliberately
// omit quotations, topic keys, message IDs and the contents of any belief.
public sealed record ProfileMind(string ActorId, string SubjectId, string? AboutId, string Aspect,
    string Assessment, string Basis, int Confidence, int Revision, int Chapter, int? Doubt = null);

public sealed record ProfileDependency(string HolderId, string OtherId, string Kind, string Basis,
    int Strength, int Revision, int Chapter, int? Deadline, bool Reliance, bool HolderAware = true);

public sealed record ProfileReputation(string ObserverId, string SubjectId, int Value, int Sources,
    int Witnessed, int Reported, string Basis, int Revision, int Chapter);

public sealed record ProfileSocialContext(IReadOnlyList<ProfileMind> Minds,
    IReadOnlyList<ProfileDependency> Dependencies, IReadOnlyList<ProfileReputation> Reputations);

public sealed record ProfileSocialInfluence(int? Reputation = null, int? Reliance = null, int? Leverage = null,
    int? Doubt = null, int? Revision = null)
{
    internal int? StandingTurn { get; init; }
    internal int? RelianceTurn { get; init; }
    internal int? LeverageTurn { get; init; }
    internal int? DoubtTurn { get; init; }
    internal int? RevisionFor(string basis) => basis switch
    {
        "standing" => StandingTurn, "reliance" => RelianceTurn,
        "leverage" => LeverageTurn, "doubt" => DoubtTurn, _ => null
    };
}

public static partial class ProfileTimeline
{
    // One bounded reconstruction for this immutable reading, shared across
    // the candidate actions. Selection never consults the author's view of
    // who else holds a belief or the other person's private assessment.
    private sealed partial class Evolution
    {
        internal readonly ConditionalWeakTable<BookEdition, SocialReview> Reviews = new();
    }

    private static SocialReview? Review(BookEdition book, Reading state, string actor, string? other)
    {
        if (state.Revision < 1 || state.Revision != state.Turns.Count ||
            !CanRecall(book, state, actor, other, out var site) || state.Turns[^1].SceneId != site.Id ||
            state.Turns[^1].Revision != state.Revision || state.Turns[^1].Minute > state.Minute) return null;
        var history = Experiences(book, state, site);
        return history.Reviews.GetValue(book, b => new(b, state, site, history));
    }

    public static ProfileSocialContext SocialContext(BookEdition book, Reading state, string actorId,
        string? targetId = null)
    {
        var review = Review(book, state, actorId, targetId);
        if (review == null) return new([], [], []);
        bool Selected(string a, string b) => a == actorId && (targetId == null || b == targetId);
        return new(
            review.Minds.Where(m => Selected(m.ActorId, m.SubjectId)).OrderByDescending(m => m.Revision).Take(12).ToArray(),
            review.Dependencies.Where(d => d.HolderAware && Selected(d.HolderId, d.OtherId) || Selected(d.OtherId, d.HolderId))
                .OrderByDescending(d => d.Revision).Take(12).ToArray(),
            review.Reputations.Where(r => Selected(r.ObserverId, r.SubjectId) || Selected(r.SubjectId, r.ObserverId))
                .OrderByDescending(r => r.Revision).Take(24).ToArray());
    }

    private static readonly ProfileSocialInfluence NoSocialEvidence = new();

    public static ProfileSocialInfluence SocialInfluence(BookEdition book, Reading state, string actorId,
        string targetId)
    {
        if (!Enabled(book, state) || !UsesBaseline(state, actorId, targetId) || string.IsNullOrWhiteSpace(targetId) ||
            ReaderIntentions.Freedom(state) != NarrativeFreedom.Free ||
            Review(book, state, actorId, targetId) is not { } review) return NoSocialEvidence;
        return review.Effects.GetValueOrDefault((actorId, targetId)) ?? NoSocialEvidence;
    }

    private sealed partial class SocialReview
    {
        internal readonly List<ProfileMind> Minds = [];
        internal readonly List<ProfileDependency> Dependencies = [];
        internal readonly List<ProfileReputation> Reputations = [];
        internal readonly Dictionary<(string Actor, string Other), ProfileSocialInfluence> Effects = [];

        private readonly BookEdition book;
        private readonly Scene site;
        private readonly Reading state;
        private readonly Evolution history;
        private readonly int first;
        private readonly SocialChange[] changes;
        private readonly ILookup<int, CharacterMemory> memories;
        private readonly HashSet<(int Revision, string From, string To, string Words)> direct;

        internal SocialReview(BookEdition book, Reading state, Scene site, Evolution history)
        {
            this.book = book;
            this.site = site;
            this.state = state;
            this.history = history;
            first = FirstVerifiedTurn(state);
            changes = state.SocialHistory.TakeLast(256).Where(c => OnPath(c.Revision, c.Minute)).ToArray();
            memories = state.CharacterMemories.TakeLast(512).Where(m => !m.Confidential && !m.ReportedSpeech &&
                !Attention.Partial(m) && OnPath(m.Revision, KnowledgeHistory.LearnedMinute(state, m)) &&
                !(m.ObservedAt > state.Minute) && ReadingConcepts.Remembered(state, m)).ToLookup(m => m.Revision);
            direct = history.BehaviorLines.TakeLast(256).Select(l => (l.Revision, l.Actor, l.Target, l.Words)).ToHashSet();
            ReadMinds();
            ReadResources();
            ReadReputation();

            void Add(string actor, string other, int revision, Func<ProfileSocialInfluence, ProfileSocialInfluence> update)
            {
                var prior = Effects.GetValueOrDefault((actor, other)) ?? NoSocialEvidence;
                Effects[(actor, other)] = update(prior) with { Revision = Math.Max(prior.Revision ?? 0, revision) };
            }
            // The strongest available signal owns its receipt. A newer
            // unrelated observation cannot be cited as its cause.
            foreach (var m in Minds.Where(m => m.Doubt != null).OrderBy(m => m.Doubt).ThenBy(m => m.Revision))
                Add(m.ActorId, m.SubjectId, m.Revision, p => p with { Doubt = m.Doubt, DoubtTurn = m.Revision });
            foreach (var d in Dependencies.OrderBy(d => d.Strength).ThenBy(d => d.Revision))
            {
                if (d.HolderAware)
                    Add(d.HolderId, d.OtherId, d.Revision, p => p with { Leverage = d.Strength, LeverageTurn = d.Revision });
                if (d.Reliance)
                    Add(d.OtherId, d.HolderId, d.Revision, p => p with { Reliance = d.Strength, RelianceTurn = d.Revision });
            }
            foreach (var r in Reputations)
                Add(r.ObserverId, r.SubjectId, r.Revision, p => p with { Reputation = r.Value, StandingTurn = r.Revision });
        }

        private bool OnPath(int revision, int minute) => revision >= first && revision <= state.Revision &&
            minute >= 0 && minute <= state.Minute && minute <= state.Turns[revision - 1].Minute;

        private bool Recognized(Scene source, string actor, string other, int revision)
        {
            if (actor == other || source.HistoryScope != site.HistoryScope || source.Chapter > site.Chapter ||
                book.ProfileIdentities.At(actor, other, source.Chapter) != book.ProfileIdentities.At(actor, other, site.Chapter))
                return false;
            bool Visible(string id) => !CharacterReality.Masked(site, state, id) &&
                !DiscreetAddress.Restricted(site, state, id) &&
                !source.People.Exists(p => p.Id == id && (p.Masked || p.LocalAddress));
            return Visible(actor) && Visible(other) &&
                !state.ExperienceHistory.TakeLast(HistoryLimit).Any(e => e.Kind == "identity" &&
                    e.Revision >= revision && e.Revision <= state.Revision && e.Minute <= state.Minute &&
                    e.State != "recognized" && (e.ActorId == actor && e.SubjectId == other ||
                        e.SubjectId == actor && e.ActorId == other)) &&
                CharacterReality.Identity(state, actor, other) is not { State: not "recognized" } &&
                CharacterReality.Identity(state, other, actor) is not { State: not "recognized" };
        }

        private Scene? At(int revision, string sceneId)
        {
            if (revision < first || revision > state.Revision) return null;
            var turn = state.Turns[revision - 1];
            if (turn.Participation != null || turn.ReportedSpeech || turn.Interior != null ||
                turn.Attempt?.Result is "failure" or "partial" || ActionTiming.WasInterrupted(turn) ||
                turn.FromSceneId != sceneId && turn.SceneId != sceneId) return null;
            return book.FindScene(sceneId);
        }

        private bool Heard(int revision, string sceneId, string speaker, string listener, string words, bool witness = false)
        {
            var rows = memories[revision].ToArray();
            if (ExchangeReceipt.DirectDelivery(rows, revision, sceneId, state.Turns[revision - 1].Minute,
                speaker, listener, words)) return true;
            return witness && rows.Any(m => m.SceneId == sceneId && m.SubjectId == speaker && m.CharacterId == listener &&
                m.Kind == "overheard-speech" && m.ReportedBy == null && m.Item == words &&
                rows.Any(s => s.SceneId == sceneId && s.CharacterId == speaker && s.Kind == "said-to" &&
                    s.ReportedBy == null && s.Item == words && s.Language == m.Language));
        }
    }
}
