using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static partial class ProfileJourneyChecks
{
    private sealed record TrialSite(SavedRun Run, Scene Scene, ScenePerson Target, string Listener,
        string? Mode, string Band, bool Alternate, string Channel);

    // Reservoir replacement within chapter thirds and viewpoint strata.
    // Keep at most the configured number of immutable saves, even for long books.
    private sealed class StrategySites
    {
        private readonly int budget;
        private readonly int[] chapters;
        private readonly string? primary;
        private readonly string script;
        private readonly HashSet<(string, string, string)> seen = [];
        private readonly Dictionary<(string Band, bool Alternate), int> counts = [];
        private readonly Random random = new(4187);
        internal readonly List<TrialSite> Selected = [];

        internal StrategySites(BookEdition book, int limit)
        {
            budget = limit;
            var routes = ChapterReplay.Targets(book).ToArray();
            chapters = routes.Select(s => s.Chapter).Distinct().Order().ToArray();
            primary = routes.Where(s => !s.Ending && s.ViewpointId != FullBookCompiler.BaselineId)
                .CountBy(s => s.ViewpointId).OrderByDescending(g => g.Value).Select(g => g.Key).FirstOrDefault();
            script = StoryEnvironment.French(book) ? "fr" : "en";
        }

        internal void Offer(SavedRun run, Scene scene, ScenePerson target, string listener, string? mode)
        {
            if (budget <= 0 || !seen.Add((scene.Id, scene.ViewpointId, target.Id))) return;
            int index = Array.BinarySearch(chapters, scene.Chapter);
            string band = index < 0 ? "other" : (index * 3 / chapters.Length) switch
                { 0 => "early", 1 => "middle", _ => "late" };
            bool alternate = primary != null && scene.ViewpointId != primary;
            var channel = CharacterDialogue.Modes(scene, target.Id).FirstOrDefault(m => m.Id == mode)?.Language;
            // Keep book-specific channel names out of exported diagnostics.
            var site = new TrialSite(run, scene, target, listener, mode, band, alternate, channel?.ToLowerInvariant() switch
            {
                "english" or "en" or "en-us" or "en-gb" => "en",
                "français" or "french" or "fr" or "fr-fr" or "fr-ca" => "fr",
                null or "" => "unspecified",
                _ => "other"
            });
            var key = (band, alternate);
            int offered = counts[key] = counts.GetValueOrDefault(key) + 1;
            if (Selected.Count < budget) { Selected.Add(site); return; }
            var bins = Selected.Index().ToLookup(e => (e.Item.Band, e.Item.Alternate), e => e.Index);
            var largest = bins.MaxBy(g => g.Count())!;
            int size = bins[key].Count();
            if (size + 1 < largest.Count() || size == 0)
                Selected[largest.ElementAt(random.Next(largest.Count()))] = site;
            else
            {
                int replace = random.Next(offered);
                if (replace < size) Selected[bins[key].ElementAt(replace)] = site;
            }
        }

        internal object Coverage(HashSet<int> answered) => new
        {
            defaultScriptLanguage = script,
            scriptLanguages = new[] { "en", "fr" }.Select(language => new
            {
                language,
                sites = Selected.Count(s => (s.Channel is "en" or "fr" ? s.Channel : script) == language),
                answered = Selected.Index().Count(p => answered.Contains(p.Index + 1) &&
                    (p.Item.Channel is "en" or "fr" ? p.Item.Channel : script) == language)
            }).ToArray(),
            channels = Selected.CountBy(s => s.Channel).ToDictionary(),
            selection = "Distinct unmasked conversation sites sampled by chapter thirds and viewpoint. Alternate means outside the most widely playable role.",
            eligibleSites = seen.Count, budget, chapters = Selected.Select(s => s.Scene.Chapter).Distinct().Order().ToArray(),
            alternateSites = Selected.Count(s => s.Alternate),
            bands = new[] { "early", "middle", "late", "other" }.Select(band => new
            {
                band,
                offered = counts.GetValueOrDefault((band, false)) + counts.GetValueOrDefault((band, true)),
                selected = Selected.Count(s => s.Band == band),
                answered = Selected.Index().Count(p => p.Item.Band == band && answered.Contains(p.Index + 1)),
                alternate = Selected.Count(s => s.Band == band && s.Alternate)
            }).ToArray()
        };
    }

    private sealed partial class QualityAudit(BookEdition book)
    {
        // Every denominator describes the observation being
        // tested. A missing opportunity is neither a success nor a failure.
        private sealed class Measure
        {
            internal int Total { get; private set; }
            internal int Failures { get; private set; }
            internal void Check(bool supported)
            {
                Total++;
                if (!supported) Failures++;
            }
            internal object Rate(int threshold, string unit, bool adverse = false)
            {
                int count = adverse ? Failures : Total - Failures;
                double? percent = Total == 0 ? null : 100d * count / Total;
                return new
                {
                    unit, count, denominator = Total, failures = Failures,
                    percent = percent == null ? null : (double?)Math.Round(percent.Value, 3),
                    target = (adverse ? "<" : ">=") + threshold + "%",
                    met = percent == null ? null : (bool?)(adverse ? percent.Value < threshold : percent.Value >= threshold)
                };
            }
            internal object Zero(string unit) => new
            {
                unit, violations = Failures, denominator = Total, target = 0,
                met = Total == 0 ? null : (bool?)(Failures == 0)
            };
        }

        private readonly Measure personal = new(), directed = new(), knowledge = new(), shifts = new(),
            saved = new(), replayed = new(), claims = new(), edits = new(), author = new(), maskedReceipts = new();
        private int measuredChanges, newScores, missingScores, noReceipt, protectedClaims, unknownTactics;
        private readonly List<(int Site, string Policy, int Step, string Check)> errors = [];
        private sealed record Voice(int Site, string Scene, string Actor, string Policy, string Language, string Words);
        private readonly List<Voice> voices = [];

        private static bool SameDecision(SavedRun original, SavedRun compared)
        {
            var a = original.State;
            var b = compared.State;
            return a.Revision == b.Revision && a.SceneId == b.SceneId && a.Minute == b.Minute &&
                original.EditionDigest == compared.EditionDigest &&
                original.Moments[^1].HasSameSavedMenu(compared.Moments[^1]) &&
                original.Moments[^1].Text == compared.Moments[^1].Text &&
                JsonSerializer.Serialize(a.Turns[^1]) == JsonSerializer.Serialize(b.Turns[^1]) &&
                JsonSerializer.Serialize(SocialDynamics.Transcript(a)) == JsonSerializer.Serialize(SocialDynamics.Transcript(b));
        }

        internal void Replay(SavedRun original, SavedRun? replay) => replayed.Check(replay != null && SameDecision(original, replay));

        internal void Overrides(TrialSite site)
        {
            // Independent, temporary save branches. Neither editor data nor
            // the reading supplied by the normal playthrough is modified.
            var state = site.Run.State;
            var actor = site.Target.Id;
            var other = site.Scene.ViewpointId;
            var chapter = site.Scene.Chapter;
            var minute = ProfileTimeline.Elapsed(book, state);
            var baseline = ProfileTimeline.Active(book, state, actor, other);
            int? opposite = ProfileTimeline.Active(book, state, other, actor).Directed("contempt");
            foreach (var (key, target) in new (string Key, string? Target)[] { ("selfControl", null), ("contempt", other) })
            {
                int? previous = target == null ? baseline.Personal(key) : baseline.Directed(key);
                int value = previous >= 50 ? 0 : 100;
                var point = new ProfilePoint(actor, target, key, chapter, minute, value, true, EditRevision: state.Revision);
                var existing = (state.ProfileEdits ?? []).Where(p => p.ActorId != actor || p.TargetId != target ||
                    p.CatalogTrait != key || p.Chapter != chapter || p.Minute != minute);
                var changed = state with { ProfileEdits = [.. existing, point] };
                bool Applied(Reading candidate)
                {
                    var current = ProfileTimeline.Active(book, candidate, actor, other);
                    int? active = target == null ? current.Personal(key) : current.Directed(key);
                    return active == value &&
                        ProfileTimeline.Evaluate(ProfileTimeline.Resolve(book, candidate, actor, target, key), chapter, minute) == value &&
                        ProfileTimeline.Active(book, candidate, other, actor).Directed("contempt") == opposite;
                }
                var restored = JsonSerializer.Deserialize<Reading>(JsonSerializer.SerializeToUtf8Bytes(changed))!;
                edits.Check(Applied(changed) && Applied(restored) &&
                    ProfileTimeline.Active(book, state, actor, target).Value(key) == previous);
                // A synthetic shared point is evaluated against the actual
                // manuscript. It may never silently replace a private choice.
                var address = (actor, target, key);
                var source = ProfileTimeline.Manuscript(book.ProfileBaseline[address]);
                int sharedValue = ProfileTimeline.Evaluate(source, chapter, minute) == 50 ? 49 : 50;
                var shared = point with { Value = sharedValue, EditRevision = null };
                var baselineOnly = ProfileTimeline.AuthorBaseline(source, [shared]);
                var temporary = book.WithAuthorProfiles([shared]);
                author.Check(ProfileTimeline.Evaluate(baselineOnly, chapter, minute) == shared.Value &&
                    ProfileTimeline.Active(temporary, restored, actor, other).Value(key) == value);
            }
        }

        internal void Observe(TrialSite site, int number, string policy, int step, bool final, Reading before,
            SavedRun run, SavedRun restored, bool answered, bool consistent)
        {
            var after = run.State;
            var actor = site.Target.Id;
            var other = site.Scene.ViewpointId;
            void Test(Measure measure, bool result, string key)
            {
                measure.Check(result);
                if (!result && errors.Count < 24) errors.Add((number, policy, step, key));
            }

            var reply = SocialDynamics.Transcript(after);
            if (reply != null)
                Test(saved, consistent && SameDecision(run, restored), "saved decision");
            if (answered && reply?.ProfileReaction is { } reaction)
            {
                // CharacterDeliberation reads the delivered opening before the
                // reply. An exchange-rule demand is evaluated before delivery.
                var at = reply.Exchange == null ? BeforeResponse(after, reply) : before;
                var active = ProfileTimeline.Active(book, at, actor, other);
                bool sameMoment = ProfileTimeline.Elapsed(book, at) == reaction.Minute;
                bool? delivery = MatchesResponse(reply);
                if (!delivery.HasValue) unknownTactics++;
                bool accountable = sameMoment && delivery != false;
                foreach (var factor in reaction.Factors)
                {
                    bool agrees = (factor.Directed ? active.Directed(factor.Trait) : active.Personal(factor.Trait)) == factor.Value &&
                        (factor.ContextRevision == null || Supported(at, actor, factor.ContextRevision.Value));
                    accountable &= agrees;
                    if (!delivery.HasValue) continue;
                    if (factor.Directed)
                        Test(directed, agrees && sameMoment && delivery.Value, "directed factor");
                    else if (ProfileCharacteristic.Find(factor.Trait)?.Layer == ProfileLayer.Personality)
                        Test(personal, agrees && sameMoment && delivery.Value, "personality factor");
                }
                var support = (reaction.Causes ?? []).Concat(reaction.EpisodeRevision is int revision ? [revision] : Array.Empty<int>())
                    .Distinct().ToArray();
                bool linked = support.All(r => Supported(at, actor, r));
                Test(claims, accountable && linked && (reaction.Factors.Count != 0 || support.Length != 0),
                    "reaction without verified support");
            }
            else if (answered) noReceipt++;

            bool credited = false;
            foreach (var (observer, speaker) in new[] { (actor, other), (other, actor) })
            {
                foreach (var belief in ProfileTimeline.Knowledge(book, after, observer).Where(b => b.Revision == after.Revision))
                {
                    if (belief.Confidential) protectedClaims++;
                    if (observer == actor && belief.Status == "heard" && belief.SourceId == other) credited = true;
                    Test(knowledge, VerifiedKnowledge(after, observer, belief), "knowledge receipt");
                }
                if (before.SceneId == after.SceneId) Changes(before, after, observer, speaker, Test);
            }

            if (policy == "control" && answered && credited)
            {
                // Remove only the listener's receipt. The sender's statement
                // and the saved reply alone cannot prove a hearing.
                var missing = after with { CharacterMemories = after.CharacterMemories
                    .Where(m => m.Revision != after.Revision || m.CharacterId != actor ||
                        m.SubjectId != other || m.Kind != "heard-from").ToList() };
                Test(maskedReceipts, !ProfileTimeline.Knowledge(book, missing, actor, other)
                    .Any(b => b.Revision == after.Revision && b.Status == "heard"), "missing hearing");
            }
            if (answered) CollectVoice(site, number, policy, after, final);
        }

        private static Reading BeforeResponse(Reading state, SocialChange reply)
        {
            int index = state.CharacterMemories.FindLastIndex(m => m.Revision == state.Revision &&
                m.CharacterId == reply.ActorId && m.SubjectId == reply.SubjectId && m.Kind == "said-to");
            int decision = state.SocialHistory.LastIndexOf(reply);
            if (index < 0 || decision < 0) return state;
            return state with
            {
                CharacterMemories = state.CharacterMemories.GetRange(0, index),
                SocialHistory = state.SocialHistory.GetRange(0, decision)
            };
        }

        private static bool? MatchesResponse(SocialChange reply)
        {
            // Reviewed exchanges have their own decision vocabulary.
            if (reply.Exchange != null) return reply.Exchange.Decision == reply.Response;
            return reply.ProfileReaction?.Strategy?.Immediate switch
            {
                "Decline" or "Reaffirm" or "EndExchange" or "Acknowledge" => reply.Response == "refused",
                "Invite" => reply.Response == "inviting",
                "Defer" => reply.Response == "deferred",
                "AskForEvidence" or "WeighRisk" or "Clarify" or "CheckUnderstanding" or "Probe" or
                    "Reconsider" or "Explore" or "CheckAwareness" or "Remind" => reply.Response == "clarifying",
                _ => null
            };
        }

        private bool Supported(Reading state, string actor, int revision)
        {
            if (revision < 1 || revision > state.Revision || revision > state.Turns.Count ||
                state.Turns[revision - 1] is not { } turn || turn.Revision != revision || turn.Minute > state.Minute ||
                book.FindScene(turn.FromSceneId) is not { } origin || book.FindScene(state.SceneId) is not { } current ||
                origin.HistoryScope != current.HistoryScope || origin.Chapter > current.Chapter ||
                book.ProfileIdentities.At(actor, null, origin.Chapter) != book.ProfileIdentities.At(actor, null, current.Chapter))
                return false;
            return state.CharacterMemories.TakeLast(4096).Any(m => m.Revision == revision && m.CharacterId == actor &&
                       m.SceneId == origin.Id && !m.ReportedSpeech && !Attention.Partial(m) &&
                       !(m.ReceivedAt > turn.Minute || m.ObservedAt > turn.Minute)) ||
                state.SocialHistory.TakeLast(4096).Any(e => e.Revision == revision && e.ActorId == actor &&
                    e.SceneId == origin.Id && e.Minute <= turn.Minute) ||
                origin.ViewpointId == actor && origin.Actions.Any(a => a.Id == turn.ActionId &&
                    PersonalSignal.Performed(origin, a, turn));
        }

        private static bool VerifiedKnowledge(Reading state, string recipient, ProfileBelief belief)
        {
            if (belief.ActorId != recipient || belief.Revision != state.Revision ||
                belief.Confidential && (belief.SourceId != null || belief.Holders.Count != 0 ||
                    belief.KnownRecipients.Count != 0 || belief.Disclosure != "protected" || belief.Truth != "unknown"))
                return false;
            var entries = state.CharacterMemories.TakeLast(4096).Where(m => m.Revision == belief.Revision &&
                m.CharacterId == recipient && !m.ReportedSpeech && !Attention.Partial(m) &&
                !(m.ReceivedAt > state.Minute || m.ObservedAt > state.Minute)).ToArray();
            if (belief.Status != "heard") return entries.Any(m => m.Topic != null && m.Confidential == belief.Confidential);
            return belief.SourceId is { } sender && belief.Truth == "unknown" &&
                entries.Any(m => m.Kind == "heard-from" && m.SubjectId == sender && ExchangeReceipt.DirectDelivery(
                    state.CharacterMemories, belief.Revision, m.SceneId, state.Minute, sender, recipient, m.Item));
        }

        // Include losses and gains, both directions, on each completed probe
        // step. Ignore a newly learned score when there was no starting value.
        private void Changes(Reading before, Reading after, string actor, string other, Action<Measure, bool, string> test)
        {
            var old = ProfileTimeline.Active(book, before, actor, other);
            var current = ProfileTimeline.Active(book, after, actor, other);
            ActiveProfile? advanced = null;
            foreach (var trait in ProfileCharacteristic.Defaults.Where(t => !t.DynamicRelationship))
            {
                int? Score(ActiveProfile p) => trait.Directed ? p.Directed(trait.Key) : p.Personal(trait.Key);
                var a = Score(old);
                var b = Score(current);
                if (a == null || b == null)
                {
                    if (a != null) missingScores++;
                    if (b != null) newScores++;
                    continue;
                }
                measuredChanges++;
                if (Math.Abs(b.Value - a.Value) < 20) continue;
                advanced ??= before.Minute == after.Minute ? old :
                    ProfileTimeline.Active(book, before with { Minute = after.Minute }, actor, other);
                int? timed = Score(advanced);
                bool explained = timed == b;
                if (!explained)
                {
                    var causes = ProfileTimeline.Breakdown(book, after, actor, trait.Directed ? other : null, trait.Key)?.Causes
                        .Where(c => c.Revision == after.Revision).Reverse().ToArray() ?? [];
                    explained = causes.Length > 0 && causes[0].Before == timed && causes[^1].After == b &&
                        causes.All(c => !string.IsNullOrWhiteSpace(c.Reason));
                }
                test(shifts, explained, "unexplained major score change");
            }
        }

        private void CollectVoice(TrialSite site, int number, string policy, Reading state, bool final)
        {
            // Use the spoken reply, never the surrounding narration, name
            // tag, hidden rule, score, or scene as a predictor of the actor.
            var owner = book.ProfileIdentities.At(site.Target.Id, null, site.Scene.Chapter);
            if (owner.Unassigned != null) return;
            var line = state.CharacterMemories.TakeLast(128).LastOrDefault(m => m.Revision == state.Revision &&
                m.Kind == "said-to" && m.CharacterId == site.Target.Id && m.SubjectId == site.Scene.ViewpointId);
            if (line == null || !ExchangeReceipt.DirectDelivery(state.CharacterMemories, line.Revision, line.SceneId,
                state.Minute, line.CharacterId, line.SubjectId, line.Item)) return;
            var names = StoryEngine.NormalizeWords($"{site.Scene.ViewpointName} {site.Target.Name} {site.Target.SubjectName}")
                .Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);
            var text = string.Join(' ', StoryEngine.NormalizeWords(line.Item).Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Where(token => !names.Contains(token)));
            if (text.Length == 0) return;
            var sample = new Voice(number, site.Scene.Id, owner.Actor ?? site.Target.Id, policy, site.Channel, text);
            if (final) voices.Add(sample);
            InspectVoice(book, site, sample, state, line.Item, final);
        }

        private object Distinctiveness(bool detailed)
        {
            var tested = new Measure();
            var testedActors = new HashSet<string>();
            var lexical = new Dictionary<Voice, Identification>();
            int pairs = 0, different = 0, ties = 0;
            foreach (var group in voices.GroupBy(v => (v.Policy, v.Language)))
            {
                var lines = group.Select(v => (Sample: v, Words: v.Words.Split(' ').ToHashSet(StringComparer.Ordinal))).ToArray();
                foreach (var (test, words) in lines)
                {
                    foreach (var candidate in lines.Where(l => l.Sample.Site < test.Site && l.Sample.Actor != test.Actor))
                    {
                        pairs++;
                        if (candidate.Sample.Words != test.Words) different++;
                    }
                    // Leave the entire scene out. At least one other speaker
                    // must be a possible answer, and ties count as misses.
                    var gallery = lines.Where(l => l.Sample.Scene != test.Scene).GroupBy(l => l.Sample.Actor)
                        .Select(person => (Actor: person.Key, Score: person.Max(l =>
                            2d * l.Words.Count(words.Contains) / (l.Words.Count + words.Count)))).ToArray();
                    if (gallery.Length < 2 || !gallery.Any(g => g.Actor == test.Actor)) continue;
                    testedActors.Add(test.Actor);
                    double top = gallery.Max(g => g.Score);
                    var winners = gallery.Where(g => g.Score == top).ToArray();
                    if (winners.Length != 1) ties++;
                    tested.Check(winners.Length == 1 && winners[0].Actor == test.Actor);
                    lexical[test] = new(gallery.Length, winners.Length, winners.Any(w => w.Actor == test.Actor));
                }
            }
            return new
            {
                proxy = tested.Rate(85, "Correct top-one listener identification from reply words alone, holding out each scene."),
                method = "Same final prompt, policy and channel language. Nearest token overlap after removing participant names. Ties fail.",
                eligibleSpeakers = testedActors.Count, ties, usableReplies = voices.Count,
                excluded = voices.Count - tested.Total, differentSpeakerPairs = pairs, differentWording = different,
                humanBlindValidation = "Unavailable. Scene context and unequal speaker frequencies can affect this proxy.",
                diagnostics = detailed ? VoiceReport(lexical) : null
            };
        }

        internal object Results(bool detailed = true) => new
        {
            method = "Local deterministic reader. Proxy tests cover structured evidence and delivered responses. No human labels, generated prose or external judge.",
            personalityConsistency = personal.Rate(95, "Cited personality factors matching the responding character at decision time and the recorded delivery."),
            relationshipConsistency = directed.Rate(95, "Cited relationship factors matching the responder toward the actual listener and the recorded delivery."),
            knowledgeViolations = knowledge.Zero("New knowledge records checked against holder, timing, direct delivery and confidentiality."),
            missingReceiptControls = maskedReceipts.Zero("Removed hearing receipts still credited to the listener."),
            unexplainedMajorShifts = shifts.Zero("Same-scene changes of at least 20 percentage points lacking an elapsed-time explanation or linked event."),
            scoreCoverage = new { knownBeforeAndAfter = measuredChanges, newScores, missingScores,
                scope = "Both participants and all non-derived catalog traits. Missing values are excluded from shift tests." },
            repeatableSavedDecisions = saved.Rate(100, "Saved exchange and turn text, decision receipt, subjects and offered menu identical after reload."),
            independentReplay = replayed.Rate(100, "Control exchanges replayed through the reader from an independently reloaded starting save."),
            unsupportedPsychologicalClaims = claims.Rate(5, "Delivered profile reactions lacking matching factors or a linked actor experience.", adverse: true),
            repliesWithoutProfileClaim = noReceipt, reactionsWithoutComparableTactic = unknownTactics, protectedClaims,
            characterDistinguishability = Distinctiveness(detailed),
            overrides = edits.Rate(100, "Private personal and relationship adjustments effective in the active profile and curve after reload, without changing the reverse relationship."),
            authorOverrides = author.Rate(100, "Isolated author adjustments and precedence of existing private edits, without a shared database write."),
            firstFailures = errors.Select(e => new { e.Site, e.Policy, e.Step, e.Check }).ToArray(),
            missingEvidence = "A null result means no eligible case. Story intent, psychological truth and literary quality require independent review."
        };
    }
}
