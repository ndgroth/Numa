using System.Text.Json.Serialization;

namespace Numa.Core;

// A local intention influences an improvised response. It never gives someone
// an item, knowledge, access, an agreement or power over the reader's choices.
public sealed record ResponsePolicy(string ActorId, string TowardId, string Aim)
{
    public int PressureLimit { get; init; } = 3;

    public static bool ValidAim(string? value) => value is "protect" or "probe" or "support" or "distance" or "verify";

    internal static void Validate(BookEdition book, Scene scene)
    {
        if (scene.ResponsePolicies is not { } policies) return;
        bool Participant(string? id) => !string.IsNullOrWhiteSpace(id) &&
            scene.People.Any(p => p is { CanConverse:true } && p.Id == id && id != scene.ViewpointId);
        if (book.FormatVersion < BookEdition.SimulationFormat || scene.Ending ||
            scene.ViewpointId == "source-narrator" || policies.Count is 0 or > 16 ||
            policies.Any(p => p == null || !Participant(p.ActorId) || p.ActorId == p.TowardId ||
                (p.TowardId != scene.ViewpointId && !Participant(p.TowardId)) ||
                !ValidAim(p.Aim) || p.PressureLimit is < 2 or > 8) ||
            policies.DistinctBy(p => (p.ActorId,p.TowardId)).Count() != policies.Count)
            throw new BookValidationException($"'{scene.Id}' needs distinct response policies for local speakers in format 29.");
    }
}

public sealed partial class Scene
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ResponsePolicy>? ResponsePolicies { get; init; }
}

internal enum SocialDecision
{
    None, Invite, AskForEvidence, Clarify, Probe, CheckUnderstanding, Defer, Decline, Withdraw, Remind, Reconsider
}

internal static class CharacterDeliberation
{
    // Projections use only the deciding actor's receipts. In particular we do
    // not ask whether the other person really believes a statement or whether
    // the reader has seen it from a different viewpoint.
    private enum Expectation { Unknown, Heard, Claim, Doubt, AboutMe }
    private const int Horizon = 192;

    // A listener can wonder if the questioner thinks they know the answer.
    // Keep the initiating words as evidence, never as the answer. A bystander
    // who heard the same words does not receive this estimate.
    internal static Reading ObserveQuestions(BookEdition book, Scene scene, Reading state, IReadOnlyList<SocialChange> questions)
    {
        if (ReaderIntentions.Freedom(state) != NarrativeFreedom.Free || !ReaderIntentions.Available(scene,state)) return state;
        List<SocialChange>? additions = null;
        foreach (var question in questions.DistinctBy(q => (q.Key,q.SubjectId)).Take(4))
        {
            var actor = question.SubjectId;
            if (question.Detail == "request" ||
                scene.People.Find(p => p.Id == actor) is not { } partner ||
                !SocialInteractions.Recognized(scene,state,partner)) continue;
            var evidence = state.CharacterMemories.AsEnumerable().Reverse().TakeWhile(m => m.Revision == state.Revision)
                .FirstOrDefault(m => m.CharacterId == actor && m.SubjectId == question.ActorId && m.Kind == "heard-from" &&
                    !m.Confidential && KnowledgeHistory.Current(state,m));
            if (evidence == null || !evidence.Item.EndsWith('?') ||
                SocialDynamics.Mention(" " + StoryEngine.NormalizeWords(evidence.Item) + " ",question.Key) < 0) continue;
            var inference = new MentalEstimate(question.ActorId,question.Key,evidence.Item)
                { AboutId=actor, Aspect="suspicion" };
            if (!inference.IsValid(actor,id => CharacterReality.ActorPresent(scene,state,id))) continue;
            (additions ??= []).Add(SocialDynamics.Infer(scene,state,actor,inference) with
                { QuestionEstimateUntil=(int)Math.Min(int.MaxValue,(long)state.Minute+(book.Calendar?.MinutesPerDay ?? 1440)) });
        }
        return additions == null ? state : state with { SocialHistory=[..state.SocialHistory,..additions] };
    }

    internal static bool CurrentEstimate(Reading state, SocialChange estimate) =>
        estimate.QuestionEstimateUntil is not int until || state.Minute < until &&
        estimate.Revision > LastDisguise(state,estimate.ActorId,estimate.SubjectId) &&
        state.CharacterMemories.TakeLast(Horizon).Any(m => m.Revision==estimate.Revision &&
            m.CharacterId==estimate.ActorId && m.SubjectId==estimate.SubjectId && m.Kind=="heard-from" &&
            m.Item==estimate.Estimate?.Text && KnowledgeHistory.Current(state,m));

    private static Expectation Expected(Reading state, string actor, string other, string? topic, string words)
    {
        var normalized = topic == null ? " " + StoryEngine.NormalizeWords(words) + " " : "";
        bool Related(string? key) => !string.IsNullOrWhiteSpace(key) &&
            (topic != null ? topic == key : SocialDynamics.Mention(normalized,key) >= 0);
        var after = LastDisguise(state,actor,other);
        foreach (var c in state.SocialHistory.TakeLast(Horizon).Reverse())
        {
            if (c.ActorId != actor || c.SubjectId != other || c.Minute > state.Minute || c.Revision >= state.Revision ||
                c.Revision <= after || c.Estimate is not { } estimate || estimate.SubjectId != other ||
                !Related(estimate.Topic) || !CurrentEstimate(state,c)) continue;
            // "I suspect that she believes I know" is a reason to take care,
            // not a grant of the underlying knowledge to either of them.
            if (estimate.AboutId != null && estimate.AboutId != actor) continue;
            if (estimate.AboutId == actor) return Expectation.AboutMe;
            if (estimate.Aspect == "heard") return Expectation.Heard;
            if (estimate.Aspect == "suspicion") return Expectation.Doubt;
            if (estimate.Aspect is "belief" or "knowledge" or "claim")
            {
                var known = KnowledgeHistory.Preferred(state,actor,estimate.Topic);
                return known != null && StatementMeaning.Contradicts(known.Item,estimate.Text,known.PaidDaysPerWeek)
                    ? Expectation.Doubt : Expectation.Claim;
            }
        }
        foreach (var m in state.CharacterMemories.TakeLast(Horizon).Reverse())
        {
            if (m.CharacterId != actor || m.Revision >= state.Revision || m.Revision <= after || !Related(m.Topic) || m.Confidential ||
                !CharacterRecall.IsAccount(m) || !KnowledgeHistory.Current(state,m)) continue;
            if (m.AddressedTo?.Contains(other) == true) return Expectation.Heard;
            if (m.ReportedBy == other) return Expectation.Claim;
        }
        return Expectation.Unknown;
    }

    private static int LastDisguise(Reading state,string observer,string subject) => state.ExperienceHistory.FindLast(e =>
        e.Revision < state.Revision && e.Minute <= state.Minute && e.Kind == "identity" &&
        e.ActorId == observer && e.SubjectId == subject && e.State != "recognized")?.Revision ?? -1;

    internal static ResponsePolicy? Policy(Scene scene, string actor, string other) =>
        scene.ResponsePolicies?.FirstOrDefault(p => p.ActorId == actor && p.TowardId == other);

    internal static SocialDecision Decide(BookEdition book, Scene scene, Reading state, ScenePerson partner,
        string words, string? topic = null)
    {
        var actor = partner.Id;
        var other = scene.ViewpointId;
        if (book.FormatVersion < BookEdition.SimulationFormat ||
            ReaderIntentions.Freedom(state) != NarrativeFreedom.Free || !SocialInteractions.Recognized(scene,state,partner) ||
            !state.CharacterMemories.AsEnumerable().Reverse().TakeWhile(m => m.Revision == state.Revision)
                .Any(m => m.CharacterId == actor && m.SubjectId == other && m.Kind == "heard-from" &&
                    m.Item == words && KnowledgeHistory.Current(state,m))) return SocialDecision.None;

        var policy = Policy(scene,actor,other);
        var aim = policy?.Aim;
        var prior = Exchanges(book,state,actor,other,words,topic);
        var relation = SocialDynamics.Attitude(state,actor,other);
        var limit = Math.Clamp((policy?.PressureLimit ?? 3) + Math.Sign(relation.Willingness) +
            (aim == "distance" ? -1 : aim == "support" ? 1 : 0), 2, 8);

        // Hard boundaries and actual refusal receipts outrank the general
        // agenda. A relationship alone never predicts a specific agreement.
        if (prior.Pressure >= limit || Withdrawn(book,state,actor,other)) return SocialDecision.Withdraw;
        if (prior.Pressure == limit-1 || aim == "distance") return SocialDecision.Decline;
        if (aim == "protect" && KnowledgeHistory.InCompany(scene,state,actor,other)) return SocialDecision.Defer;
        if (topic == null && !words.EndsWith('?')) return SocialDecision.None;

        // Only a question about this subject, from the person kept in
        // the dark, can meet an earlier decision to conceal it.
        if (book.FormatVersion >= BookEdition.PerspectiveFormat)
        {
            var after = LastDisguise(state,actor,other);
            var question = " " + StoryEngine.NormalizeWords(topic ?? words) + " ";
            if (PerspectiveHistory.For(book,scene,state,actor).Any(r =>
                r.Current && r.Index.HasValue && r.Revision > after && r.Revision < state.Revision &&
                r.Evidence.TowardId == other && r.Evidence.Kind is "withholds" or "pretends" &&
                SocialDynamics.Mention(question,r.Evidence.Topic) >= 0))
                return SocialDecision.Defer;
        }

        var expectation = Expected(state,actor,other,topic,words);
        if (aim == "protect" && expectation != Expectation.Unknown) return SocialDecision.Defer;
        if (expectation == Expectation.AboutMe) return SocialDecision.Probe;
        if (expectation == Expectation.Doubt) return SocialDecision.AskForEvidence;
        if (expectation == Expectation.Heard && (prior.Repeated || aim is "probe" or "verify"))
            return SocialDecision.CheckUnderstanding;
        if (prior.Repeated) return SocialDecision.Reconsider;
        if (prior.Faded) return SocialDecision.Remind;
        return aim switch
        {
            "protect" => SocialDecision.Clarify,
            "probe" => expectation == Expectation.Claim ? SocialDecision.CheckUnderstanding : SocialDecision.Probe,
            "verify" => SocialDecision.AskForEvidence,
            "support" => SocialDecision.Invite,
            _ => SocialDecision.None
        };
    }

    // Withdrawal can survive a change of scene. It ends on renewed contact or
    // repair by this pair, or after a day away. It cannot revoke an existing loan.
    internal static bool Withdrawn(BookEdition book, Reading state, string actor, string other)
    {
        if (book.FormatVersion < BookEdition.SimulationFormat ||
            ReaderIntentions.Freedom(state) != NarrativeFreedom.Free) return false;
        var last = state.SocialHistory.TakeLast(Horizon).LastOrDefault(c => c.Kind == "exchange" && c.ActorId == actor &&
            c.SubjectId == other && c.Revision <= state.Revision && c.Minute <= state.Minute);
        return last is { DeliberateReply:true, Response:"silent" } &&
            (long)state.Minute-last.Minute < (book.Calendar?.MinutesPerDay ?? 1440) &&
            last.Revision > LastDisguise(state,actor,other) &&
            !state.CharacterMemories.TakeLast(Horizon).Any(m => m.CharacterId == actor && m.SubjectId == other &&
                m.Revision > last.Revision && m.Kind is "returned-item" or "accepted-apology" or "said-to" &&
                KnowledgeHistory.Current(state,m));
    }

    private static (int Pressure, bool Repeated, bool Faded) Exchanges(BookEdition book,
        Reading state, string actor, string other, string words, string? topic)
    {
        var pressure = 0;
        var repeated = false;
        var faded = false;
        var day = book.Calendar?.MinutesPerDay ?? 1440;
        var matching = StoryEngine.MatchText(words);
        var repaired = new HashSet<int>();
        var asked = new HashSet<int>();
        var after = LastDisguise(state,actor,other);

        // Different forms of a question can legitimately need separate
        // answers. Asking when after asking who need not be pressure.
        var form = topic == null ? null : state.SocialHistory.AsEnumerable().Reverse()
            .TakeWhile(s=>s.Revision==state.Revision).FirstOrDefault(s=>s.Kind=="question" &&
                s.ActorId==other && s.SubjectId==actor && s.Key==topic)?.Detail;
        var requests = form == null ? null : state.SocialHistory.TakeLast(Horizon)
            .Where(s => s.Kind == "question" && s.ActorId == other && s.SubjectId == actor &&
                s.Key == topic && s.Detail == form && s.Minute <= state.Minute && s.Revision < state.Revision)
            .Select(s => s.Revision).ToHashSet();
        var recent = state.CharacterMemories.TakeLast(Horizon).Where(m => m.Revision < state.Revision &&
            m.Revision > after && m.CharacterId == actor && m.SubjectId == other &&
            m.ReportedBy == null && !m.Confidential).ToArray();
        var emotional = recent.Where(m=>MemorySalience.IsEmotional(m) && KnowledgeHistory.Current(state,m))
            .Select(m=>m.Revision).ToHashSet();
        foreach (var m in recent.Reverse())
        {
            if (m.Kind is not ("accepted-apology" or "heard-from" or "noticed-attempt" or "witnessed-attempt") ||
                !KnowledgeHistory.Current(state,m)) continue;
            if (m.Kind == "accepted-apology")
            {
                if (m.RepairedAttemptRevision is int revision) repaired.Add(revision);
                else break;
                continue;
            }
            var age = Math.Max(0L, (long)state.Minute - KnowledgeHistory.LearnedMinute(state,m));
            // An affront or emotionally marked exchange lingers longer than
            // an ordinary question. A vague recollection never supplies a quote.
            var salient = emotional.Contains(m.Revision) || m.Kind is "noticed-attempt" or "witnessed-attempt";
            if (age >= day * (salient ? 30L : 7L)) continue;
            if (m.Kind is "noticed-attempt" or "witnessed-attempt")
            {
                if (!repaired.Contains(m.Revision)) pressure++;
                continue;
            }
            if (m.Kind != "heard-from" || !m.Item.EndsWith('?') ||
                (requests?.Contains(m.Revision) != true && StoryEngine.MatchText(m.Item) != matching) ||
                !asked.Add(m.Revision)) continue;
            if (age >= day * (salient ? 7L : 1L)) faded = true;
            else { pressure++; repeated = true; }
        }
        return (Math.Min(8,pressure),repeated,faded);
    }
}
