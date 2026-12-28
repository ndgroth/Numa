using Numa.Core;

namespace Numa.Checks;

internal static partial class ProfileJourneyChecks
{
    private sealed partial class QualityAudit
    {
        private sealed record Identification(int Candidates, int Winners, bool AmongBest)
        {
            internal bool Correct => Winners == 1 && AmongBest;
        }

        // Raw dialogue, participant names, scene coordinates and feature
        // vectors stay in the test process. Only aggregate counts leave it.
        private sealed record VoiceLine(Voice Reply, bool Final, string? Prompt, string Form,
            int Length, double[] Style);
        private readonly List<VoiceLine> samples = [];
        private sealed record PriorVoice(int Samples, int? Words, int? Questions);
        private readonly Dictionary<int, PriorVoice> priorSpeech = [];

        private void InspectVoice(BookEdition edition, TrialSite site, Voice sample, Reading state,
            string delivery, bool final)
        {
            if (!priorSpeech.ContainsKey(sample.Site))
            {
                var prior = ProfileTimeline.Voice(edition, site.Run.State, site.Target.Id, site.Scene.ViewpointId);
                priorSpeech[sample.Site] = new(prior.SpeechSamples, prior.TypicalWords, prior.QuestionPercent);
            }
            var incoming = state.CharacterMemories.TakeLast(128).LastOrDefault(m =>
                m.Revision == state.Revision && m.Kind == "heard-from" &&
                m.CharacterId == site.Target.Id && m.SubjectId == site.Scene.ViewpointId);
            string? prompt = incoming != null && ExchangeReceipt.DirectDelivery(state.CharacterMemories,
                incoming.Revision, incoming.SceneId, state.Minute, incoming.SubjectId, incoming.CharacterId, incoming.Item)
                ? StoryEngine.NormalizeWords(incoming.Item) : null;
            string form = SocialDynamics.Transcript(state)?.Response switch
            {
                "refused" or "decline" or "Guarded" => "refusal",
                "deferred" => "deferral",
                "clarifying" or "clarify" or "Ask" or "challenge" => "clarification",
                "inviting" or "Open" => "invitation",
                "acknowledged" or "acknowledge" => "acknowledgment",
                _ => "other"
            };
            var tokens = sample.Words.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            samples.Add(new(sample, final, prompt, form, tokens.Length, Features(tokens, delivery)));
        }

        // Fixed, bounded measurements. Deliberately exclude n-grams, content
        // words, the prompt, character metadata and the engine's tactic.
        private static double[] Features(string[] words, string line)
        {
            double Has(params ReadOnlySpan<string> forms)
            {
                foreach (var form in forms) if (words.Contains(form)) return 1;
                return 0;
            }
            double Mark(params ReadOnlySpan<char> marks) => line.AsSpan().IndexOfAny(marks) >= 0 ? 1 : 0;
            return
            [
                Math.Min(1, words.Length / 18d),
                Math.Min(1, words.Average(w => w.Length) / 8d),
                1d - words.Distinct().Count() / (double)words.Length,
                Mark('?', '？', '؟'), Mark('!', '！'), Mark(',', ';', '—', '–', '…'),
                line.Count(c => c is '.' or '?' or '!') > 1 ? 1 : 0,
                Mark('’', '\''),
                Has("i", "me", "my", "je", "moi", "mon", "ma"),
                Has("we", "us", "our", "nous", "notre"),
                Has("you", "your", "tu", "toi", "vous", "votre"),
                Has("no", "not", "never", "nothing", "non", "pas", "jamais", "rien"),
                Has("please", "thanks", "thank", "sorry", "merci", "désolé", "désolée", "plaît"),
                Has("would", "could", "might", "perhaps", "maybe", "pourriez", "pourrait", "peut", "plutôt"),
                Has("because", "if", "since", "but", "so", "si", "mais", "donc", "car", "parce"),
                Has("why", "how", "what", "where", "when", "pourquoi", "comment", "quoi", "quand", "où")
            ];
        }

        private static double[] Center(IEnumerable<double[]> vectors)
        {
            var rows = vectors.ToArray();
            return Enumerable.Range(0, rows[0].Length).Select(i => rows.Average(r => r[i])).ToArray();
        }

        private static double Distance(double[] a, double[] b)
        {
            double total = 0;
            for (int i = 0; i < a.Length; i++) total += (a[i] - b[i]) * (a[i] - b[i]);
            return total;
        }

        private static double? PercentOf(double value, int total) =>
            total == 0 ? null : Math.Round(100 * value / total, 2);

        private object VoiceReport(Dictionary<Voice, Identification> lexical)
        {
            var heldOut = new Dictionary<Voice, Identification>();
            var unseen = new HashSet<Voice>();
            int unverified = 0, missingActor = 0, noRival = 0;
            var finals = samples.Where(s => s.Final).ToArray();
            var training = samples.Where(s => !s.Final && !string.IsNullOrEmpty(s.Prompt)).ToArray();
            foreach (var query in finals)
            {
                if (string.IsNullOrEmpty(query.Prompt)) { unverified++; continue; }
                var answer = query.Reply;
                // The gallery is built from earlier script lines at other
                // sites. Leave the entire scene, policy and cue out together.
                var pool = training.Where(t => t.Reply.Language == answer.Language &&
                    t.Reply.Scene != answer.Scene && t.Reply.Policy != answer.Policy &&
                    t.Prompt != query.Prompt).ToArray();
                var gallery = pool.GroupBy(t => t.Reply.Actor).Select(speaker =>
                {
                    // Equal weight per distinct opening within a speaker.
                    // Multiple repetitions of a stock answer cannot add votes.
                    var center = Center(speaker.GroupBy(t => t.Prompt).Select(group =>
                        Center(group.DistinctBy(t => t.Reply.Words).Select(t => t.Style))));
                    return (Speaker: speaker.Key, Distance: Distance(center, query.Style));
                }).ToArray();
                if (!gallery.Any(s => s.Speaker == answer.Actor)) { missingActor++; continue; }
                if (gallery.Length < 2) { noRival++; continue; }
                double best = gallery.Min(s => s.Distance);
                var tied = gallery.Where(s => s.Distance <= best + 1e-10).ToArray();
                heldOut[answer] = new(gallery.Length, tied.Length, tied.Any(s => s.Speaker == answer.Actor));
                if (!pool.Any(t => t.Reply.Words == answer.Words)) unseen.Add(answer);
            }

            var templates = finals.GroupBy(s => (s.Reply.Language, s.Reply.Words)).OrderByDescending(g => g.Count()).ToArray();
            var shared = templates.Where(g => g.Select(s => s.Reply.Actor).Distinct().Count() > 1).ToArray();
            var collisions = shared.Select(g => g.Key).ToHashSet();
            bool Shared(VoiceLine item) => collisions.Contains((item.Reply.Language, item.Reply.Words));
            static object Accuracy(IEnumerable<VoiceLine> test, Dictionary<Voice, Identification> outcomes)
            {
                var all = test.ToArray();
                var eligible = all.Where(t => outcomes.ContainsKey(t.Reply)).ToArray();
                var grades = eligible.Select(t => outcomes[t.Reply]).ToArray();
                int correct = grades.Count(g => g.Correct);
                var speakers = eligible.GroupBy(s => s.Reply.Actor).ToArray();
                return new
                {
                    correct, denominator = grades.Length, excluded = all.Length - grades.Length,
                    percent = PercentOf(correct, grades.Length),
                    sparse = grades.Length < 10 || eligible.Select(s => s.Reply.Scene).Distinct().Count() < 3,
                    ties = grades.Count(g => g.Winners > 1),
                    tiesIncludingCorrect = grades.Count(g => g.Winners > 1 && g.AmongBest),
                    wrongUnique = grades.Count(g => g.Winners == 1 && !g.AmongBest),
                    speakers = speakers.Length,
                    speakerMacroPercent = PercentOf(speakers.Sum(g => g.Count(s => outcomes[s.Reply].Correct) / (double)g.Count()), speakers.Length),
                    randomChoicePercent = PercentOf(grades.Sum(g => 1d / g.Candidates), grades.Length),
                    allCaseLowerBoundPercent = PercentOf(correct, all.Length)
                };
            }

            object Describe(VoiceLine[] group)
            {
                var sites = group.Select(s => s.Reply.Site).Distinct().ToArray();
                int scenes = group.Select(s => s.Reply.Scene).Distinct().Count();
                var wording = group.CountBy(s => s.Reply.Words).Select(g => g.Value).ToArray();
                double? Share(int index) => PercentOf(group.Sum(s => s.Style[index]), group.Length);
                return new
                {
                    sites = sites.Length, scenes, replies = group.Length, distinctWordings = wording.Length,
                    mostCommon = wording.DefaultIfEmpty().Max(), sharedReplies = group.Count(Shared),
                    sharedPercent = PercentOf(group.Count(Shared), group.Length),
                    sitesWithPriorSpeech = sites.Count(s => priorSpeech[s].Samples > 0),
                    sitesWithThreePriorLines = sites.Count(s => priorSpeech[s].Samples >= 3),
                    priorMeanTypicalWords = sites.Average(s => priorSpeech[s].Words),
                    priorMeanQuestionPercent = sites.Average(s => priorSpeech[s].Questions),
                    sparse = scenes < 3 || group.Length < 10,
                    meanWords = group.Length == 0 ? (double?)null : Math.Round(group.Average(s => s.Length), 2),
                    questionPercent = Share(3), exclamationPercent = Share(4), pausePercent = Share(5),
                    multipleStopsPercent = Share(6), apostrophePercent = Share(7), firstPersonPercent = Share(8),
                    pluralPercent = Share(9), secondPersonPercent = Share(10), negationPercent = Share(11),
                    courtesyPercent = Share(12), qualificationPercent = Share(13), connectorPercent = Share(14),
                    interrogativePercent = Share(15),
                    lexical = Accuracy(group, lexical), crossPrompt = Accuracy(group, heldOut)
                };
            }

            return new
            {
                scope = "Only verified spoken replies. Wordings are normalized after removing participant names. A shared wording occurred for multiple speakers in the same language. Speaker slots rank this run by final reply count.",
                evidence = "Prior speech is available to this pair before the probe. Sparse groups have fewer than three distinct scenes or ten final replies.",
                crossPrompt = new
                {
                    method = "Final replies against other scenes, other script policies and different verified prompts in the same channel language. Nearest mean of 16 fixed length, punctuation and function-word features. All ties fail.",
                    trainingReplies = training.Length, testReplies = finals.Length,
                    heldOut = Accuracy(finals, heldOut), unseenWording = Accuracy(finals.Where(s => unseen.Contains(s.Reply)), heldOut),
                    unverified, missingActor, noRival,
                    caveat = "This is a style proxy. The lower bound counts all excluded cases as misses. Macro accuracy weights each tested speaker equally. Responses from one scene are correlated."
                },
                overall = Describe(finals),
                templates = new
                {
                    distinct = templates.Length, shared = shared.Length, sharedReplies = shared.Sum(g => g.Count()),
                    mostShared = shared.Take(10).Select(g => new
                    {
                        replies = g.Count(), speakers = g.Select(s => s.Reply.Actor).Distinct().Count(),
                        scenes = g.Select(s => s.Reply.Scene).Distinct().Count(),
                        ties = g.Count(s => lexical.GetValueOrDefault(s.Reply)?.Winners > 1)
                    }).ToArray()
                },
                bySpeaker = samples.GroupBy(s => s.Reply.Actor).OrderByDescending(g => g.Count(s => s.Final))
                    .Select((g, index) => new
                    {
                        slot = index + 1, allReplies = g.Count(), trainingReplies = g.Count(s => !s.Final && s.Prompt != null),
                        distinctTrainingPrompts = g.Where(s => !s.Final && s.Prompt != null).Select(s => s.Prompt).Distinct().Count(),
                        forms = g.Where(s => s.Final).CountBy(s => s.Form).ToDictionary(),
                        final = Describe(g.Where(s => s.Final).ToArray())
                    }).ToArray(),
                byResponse = finals.GroupBy(s => s.Form).ToDictionary(g => g.Key, g => Describe(g.ToArray())),
                byPolicy = finals.GroupBy(s => s.Reply.Policy).ToDictionary(g => g.Key, g => Describe(g.ToArray()))
            };
        }
    }
}
