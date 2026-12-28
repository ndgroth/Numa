namespace Numa.Core;

// Private playtest projections, reconstructed from delivered conduct.
// Neither the original words nor the actor's hidden rationale is copied.
public sealed record ProfileEpisode(int Revision, int Chapter, string SceneId, string Kind,
    string Event, string Interpretation, int Strength, int? ResolvedAt, IReadOnlyList<string> Witnesses)
{
    public bool Resolved => ResolvedAt.HasValue;
}

public static partial class ProfileTimeline
{
    public static IReadOnlyList<ProfileEpisode> Episodes(BookEdition book, Reading state,
        string actorId, string targetId)
    {
        if (state.BookId != book.Id || state.Edition != book.Edition || actorId == targetId ||
            book.FindScene(state.SceneId) is not { } here ||
            !Experiences(book, state, here).Encounters.TryGetValue((actorId, targetId), out var pair)) return [];
        return pair.Recent(state, Math.Max(1, book.Calendar?.MinutesPerDay ?? 1440));
    }

    private sealed partial class PairHistory
    {
        private readonly List<ProfileEpisode> episodes = [];
        internal readonly List<Expression> Displays = [];

        internal void Remember(Moment at, string kind, string what, string meaning, int strength,
            IReadOnlyList<string> witnesses)
        {
            episodes.Add(new(at.Turn.Revision, at.Scene.Chapter, at.Scene.Id, kind, what, meaning,
                strength, null, witnesses));
        }

        internal void Settle(int earlier, int now, string kind)
        {
            int i = episodes.FindLastIndex(e => e.Revision == earlier && e.Kind == kind && !e.Resolved);
            if (i >= 0 && earlier < now) episodes[i] = episodes[i] with { ResolvedAt = now };
        }

        internal IReadOnlyList<ProfileEpisode> Recent(Reading state, int day)
        {
            var recent = episodes.OrderByDescending(e => e.Revision).Take(12)
                .Concat(episodes.Where(e => !e.Resolved && (Unsettled.Contains(e.Revision) ||
                    BrokenAgreements.Contains(e.Revision))).OrderByDescending(e => e.Strength).Take(4))
                .DistinctBy(e => (e.Revision, e.Kind)).OrderByDescending(e => e.Revision).ToArray();
            for (int i = 0; i < recent.Length; i++)
            {
                var e = recent[i];
                int similar = recent.Skip(i + 1).Count(old => old.Kind == e.Kind && old.Revision != e.Revision &&
                    (old.ResolvedAt == null || old.ResolvedAt > e.Revision));
                long age = Math.Max(0L, (long)state.Minute - state.Turns[e.Revision - 1].Minute);
                long period = e.Kind switch
                {
                    "gratitude" or "rebuff" or "surprise" => Math.Max(1, day / 6),
                    "breach" or "pressure" => 3L * day,
                    _ => day
                };
                int fade = (int)Math.Min(30, age * 3 / period);
                int strength = e.Strength + Math.Min(15, 5 * similar) - fade;
                if (!e.Resolved && Unsettled.Contains(e.Revision) && e.Kind is "pressure" or "breach" or "concern")
                    strength = Math.Max(strength, 55);
                if (!e.Resolved) strength += Reminders.GetValueOrDefault((e.Revision, e.Kind));
                recent[i] = e with
                {
                    Strength = Math.Clamp(e.Resolved ? strength / 3 : strength, 5, 95),
                    Interpretation = similar > 0 && e.Kind is "rebuff" or "pressure" or "breach"
                        ? "A similar experience was still unresolved. " + e.Interpretation : e.Interpretation
                };
            }
            return recent;
        }
    }

    private sealed partial class Evolution
    {
        internal readonly Dictionary<(string Observer, string Actor), PairHistory> Encounters = [];
        internal DeliveredLines? LastExchange { get; private set; }

        private PairHistory? Pair(Moment at, string observer, string actor)
        {
            if (owners.At(observer, actor, at.Scene.Chapter) != owners.At(observer, actor, chapter)) return null;
            if (!Encounters.TryGetValue((observer, actor), out var pair)) Encounters[(observer, actor)] = pair = new();
            return pair;
        }

        private static string[] Audience(Moment at, string listener, string speaker, IEnumerable<string> witnesses,
            Func<Moment, string, string, bool> known) =>
            witnesses.Where(w => w != listener && w != speaker && known(at, w, speaker) && known(at, w, listener))
                .Distinct().Take(15).Prepend(listener).ToArray();

        private void Incident(Moment at, string observer, string actor, IEnumerable<string> witnesses,
            Func<Moment, string, string, bool> known) =>
            Pair(at, observer, actor)?.Remember(at, "breach", "An attempt to take a guarded item was noticed.",
                "Reason to be more cautious about access.", 70, Audience(at, observer, actor, witnesses, known));

        private void Repair(Moment at, string observer, string actor, int earlier)
        {
            if (Pair(at, observer, actor) is not { } pair) return;
            pair.Settle(earlier, at.Turn.Revision, "breach");
            pair.Remember(at, "repair", "An apology for the incident was acknowledged.",
                "This particular breach was addressed.", 65, [observer]);
        }

        private void RememberEncounters(BookEdition book, Reading state, Dictionary<int, Moment> actual, CharacterMemory[] memories,
            HashSet<(int Revision, string Speaker, string Listener)> deliveries,
            Func<Moment, string, string, bool> known)
        {
            if (memories.Length == 0) return;
            var replies = state.SocialHistory.TakeLast(HistoryLimit)
                .Where(c => c.Kind == "exchange" && c.Detail != null && c.Speech is { Count: > 0 })
                .ToLookup(c => (c.Revision, c.ActorId, c.SubjectId));
            var heard = memories.Where(m => m.Kind == "heard-from")
                .Select(m => (m.Revision, m.SubjectId, m.CharacterId, m.Item, m.Language)).ToHashSet();
            var overheard = memories.Where(m => m.Kind == "overheard-speech")
                .ToLookup(m => (m.Revision, m.SubjectId, m.Item, m.Language), m => m.CharacterId);
            var recorded = new HashSet<(int, string, string)>();
            var spoken = new Dictionary<(int Turn, string Actor, string Observer), string>();
            foreach (var m in memories)
            {
                if (m.Kind != "said-to" || m.Item.Length is < 1 or > 600) continue;
                var at = actual[m.Revision];
                string actor = m.CharacterId, observer = m.SubjectId;
                var viewpoint = at.Scene.ViewpointId;
                bool response = observer == viewpoint;
                if (at.Turn.ReportedSpeech || at.Turn.Participation != null ||
                    !deliveries.Contains((m.Revision, viewpoint, response ? actor : observer)) ||
                    !response && actor != viewpoint || !known(at, actor, observer) ||
                    !heard.Contains((m.Revision, actor, observer, m.Item, m.Language))) continue;
                var reply = replies[(m.Revision, response ? actor : observer, viewpoint)]
                    .FirstOrDefault(c => c.SceneId == at.Scene.Id && c.Minute == at.Turn.Minute);
                if (response ? !Spoken(at.Turn, actor, m.Item) && !SpokenResponse(reply, actor, m.Item) :
                    !Spoken(at.Turn, actor, m.Item)) continue;
                if (!recorded.Add((m.Revision, actor, observer))) continue;
                var audience = Audience(at, observer, actor, overheard[(m.Revision, actor, m.Item, m.Language)], known);
                if (Pair(at, observer, actor) is not { } pair) continue;
                spoken.Add((m.Revision, actor, observer), m.Item);
                bool company = audience.Length > 1 && WorldRules.CanSense(at.Scene, actor, "sight") &&
                    audience.Skip(1).Any(id => Attention.Sightline(at.Scene, id, actor));
                BehaviorLines.Add(new(m.Revision, actor, observer, m.Item, response, company));
                var expression = ReadExpression(m.Item, response, reply?.Response);
                if (expression == null) continue;
                if (expression.Kind is { } kind)
                    pair.Remember(at, kind, expression.Event, expression.Meaning, expression.Strength, audience);
                if (expression.Kind is "pressure" or "breach")
                    pair.Note(at, expression.Kind == "breach" ? IncidentKind.Breach :
                        SpeechAppraisal.Interpret(m.Item)?.Act == "threat" ? IncidentKind.Threat : IncidentKind.Pressure);
                if (!response && expression.Kind == "withdrawal" &&
                    reply?.Exchange is { Stage: "withdraw", Opening: var opening } receipt && opening < m.Revision &&
                    receipt.Verified(book, state, reply) &&
                    deliveries.Contains((opening, actor, observer)))
                {
                    pair.Settle(opening, m.Revision, "pressure");
                    pair.Note(at, IncidentKind.Withdrawal, opening);
                }
            }

            // Validate both halves again on reload. A reported, overheard or
            // removed line never licenses a personal impression.
            foreach (var ((revision, observer, actor), opening) in spoken)
            {
                var at = actual[revision];
                if (observer != at.Scene.ViewpointId) continue;
                // A delivered opening can stand alone. Silence or an
                // unheard answer contributes no evidence for the listener.
                var answer = spoken.GetValueOrDefault((revision, actor, observer), "");
                if (revision == state.Revision && at.Scene.Id == state.SceneId)
                    LastExchange = new(actor, observer, opening, answer);
                if (at.Turn.ObservedExchange is not { } assessed || assessed.ActorId != actor ||
                    assessed.SubjectId != observer || !ValidObservations(opening, answer, assessed.Observations)) continue;
                if (assessed.Observations.Count == 0)
                    Assess(at, observer, actor, "dialogue", assessed.Unavailable ? null : []);
                if (assessed.Unavailable) continue;
                foreach (var group in assessed.Observations.Where(o => o.SpeakerView == null).GroupBy(o => o.IsReply))
                    Assess(at, group.Key ? actor : observer, group.Key ? observer : actor, "dialogue",
                        group.Select(o => new ConductCue(ProfileCharacteristic.CatalogKey(o.Trait), o.Value, o.Confidence, o.Evidence)).ToArray());
                foreach (var observation in assessed.Observations)
                {
                    var key = observation.IsReply ? (observer, actor) : (actor, observer);
                    var evidence = observation.SpeakerView == null ? Encounters[key].Displays : Encounters[key].Accounts;
                    evidence.Add(new(revision, at.Scene.Chapter, at.Time, at.Scene.Id,
                        observation with { Trait = ProfileCharacteristic.CatalogKey(observation.Trait) }));
                }
            }

            var observations = memories.Where(m => m.Kind is "witnessed-action" or "heard-action")
                .ToLookup(m => (m.Revision, m.SubjectId, m.Item), m => m.CharacterId);
            foreach (var change in state.SocialHistory.TakeLast(HistoryLimit))
            {
                if (change.Kind != "reaction" || change.Attitude == null ||
                    !actual.TryGetValue(change.Revision, out var at) || change.SceneId != at.Scene.Id ||
                    change.Key != at.Turn.ActionId || change.Minute != at.Turn.Minute ||
                    change.SubjectId != at.Scene.ViewpointId || !known(at, change.ActorId, change.SubjectId) ||
                    at.Scene.World?.Social?.Experiences.FirstOrDefault(e => e.ActionId == change.Key &&
                        e.ObserverId == change.ActorId && e.Association == change.Detail) is not { } experience ||
                    at.Scene.Actions.Find(a => a.Id == change.Key) is not { WitnessSummary: { } summary } action ||
                    !PersonalSignal.Performed(at.Scene, action, at.Turn)) continue;
                var witnessed = observations[(change.Revision, change.SubjectId, summary)];
                if (!witnessed.Contains(change.ActorId)) continue;
                var audience = Audience(at, change.ActorId, change.SubjectId, witnessed, known);
                if (Pair(at, change.ActorId, change.SubjectId) is not { } pair) continue;
                if (experience.Trust < 0 || experience.Suspicion > 0)
                {
                    pair.Remember(at, "concern", "A witnessed decision caused concern.",
                        "A reason to check a similar claim more carefully.", 55, audience);
                    pair.Note(at, IncidentKind.Concern);
                }
                else if (experience.Trust > 0 || experience.Loyalty > 0)
                {
                    pair.Remember(at, "support", "A witnessed decision strengthened the relationship.",
                        "A reason to give this person a hearing.", 55, audience);
                    pair.Note(at, IncidentKind.Support);
                }
            }
        }

        private static bool SpokenResponse(SocialChange? reply, string actor, string words)
        {
            if (reply is not { Detail: { } text, Speech: [var span] } || span.CharacterId != actor ||
                span.Start < 0 || span.Length != words.Length + 2 || span.Start > text.Length - span.Length) return false;
            string quote = text.Substring(span.Start, span.Length);
            return SpeechAttribution.IsQuotedLine(quote) && quote.AsSpan(1, words.Length).SequenceEqual(words);
        }
    }
}
