namespace Numa.Core;

// These are local choices of emphasis. This object, its evidence and
// the actor's private dispositions must never be serialized to a writer.
internal enum ViewpointFocus { Default, Immediate, Detail, Consequence, People }
internal enum ViewpointReasoning { Default, Observe, Qualify, Compare, Practical }
internal enum ViewpointDiction { Default, Familiar, Exact, Extended }
internal readonly record struct ProfileWritingView(ViewpointFocus Focus, ViewpointReasoning Reasoning,
    ViewpointDiction Diction, int? TypicalWords, bool ChangedSituation, bool Reserved,
    bool Distant, bool Receptive, bool RestrainedDisplay)
{
    internal SpokenStyle Speech { get; init; }
}

internal enum LineShape { None, Fragment, Compact, Broken, Paired, OpeningBeat, FinalBeat, Flowing, Single }
internal enum SpokenRegister { None, Courteous, Contracted, Plain, Elaborate }
internal enum SpokenHabit { None, Qualifies, Explains, Asks, Instructs, Delays, Emphasizes }
internal readonly record struct SpokenStyle(LineShape Shape, SpokenRegister Register, SpokenHabit Habit,
    ProfileCadence Delivery, int Samples, int? Words, bool Company);

public static partial class ProfileTimeline
{
    internal static ProfileWritingView WritingView(BookEdition book, Scene scene, Reading state,
        string? speakerId = null, StoryAction? action = null)
    {
        if (!CanExpress(book, scene, state)) return default;
        var here = scene.At(state);
        bool spoken = speakerId != null;
        bool asking = !spoken && action?.Interaction is { Mode.Signal: false } &&
            ReaderIntentions.Freedom(state) == NarrativeFreedom.Free;
        string actor = speakerId ?? here.ViewpointId;
        string? other = spoken ? here.ViewpointId : asking ? action!.Interaction!.Target : action == null ? null :
            ProfileIntent.Read(book, here, state, action)?.Partner;
        if (spoken && (ReaderIntentions.Freedom(state) != NarrativeFreedom.Free ||
            here.People.Find(p => p.Id == actor && p.CanConverse) is not { } speaker ||
            !SocialInteractions.Recognized(here, state, speaker) || DiscreetAddress.Restricted(here, state, actor) ||
            !CharacterDialogue.CanReply(here, state, actor, out _) &&
            !(SocialDynamics.Transcript(state) is { Exchange.Rule: 0, Speech: [_] } receipt &&
                receipt.ActorId == actor && receipt.SubjectId == here.ViewpointId && receipt.SceneId == here.Id)))
            return default;
        bool company = other != null && (KnowledgeHistory.InCompany(here, state, actor, other) ||
            (spoken || asking) && !ConfrontationAccess.IsPrivate(here, state, spoken ? actor : other));
        if (other != null && (company || !spoken &&
                (here.People.Find(p => p.Id == other) is not { } contact || !SocialInteractions.Recognized(here, state, contact)) ||
            DiscreetAddress.Restricted(here, state, other))) other = null;
        var active = Direct(book, state, actor, other);
        if (!active.Enabled) return default;
        var strain = Strain(book, state, actor);
        bool taxed = strain.Fatigue >= 65 || strain.Stress >= 65 || active.Personal("pain") >= 75 ||
            active.Personal("energy") <= 25;
        bool High(string trait) => active.Value(trait) >= 70;
        bool careful = High("attention") || High("deduction") || High("skepticism");
        bool reserved = High("selfControl") || High("patience") || High("secrecy");
        bool distant = other != null && (High("contempt") || High("dismissiveness") || High("resentment"));
        bool receptive = other != null && (High("affection") || High("loyalty") || High("protectiveness"));
        // The group setting cannot disclose the attitude toward a particular person.
        var focus = taxed || active.Personal("attention") <= 25 ? ViewpointFocus.Immediate :
            careful ? ViewpointFocus.Detail :
            High("duty") || High("determination") || High("resourcefulness") ? ViewpointFocus.Consequence :
            receptive || High("compassion") ? ViewpointFocus.People : ViewpointFocus.Default;
        var reasoning = taxed || active.Personal("selfControl") <= 25 ? ViewpointReasoning.Observe :
            High("skepticism") || High("wisdom") || High("selfControl") ? ViewpointReasoning.Qualify :
            High("deduction") || High("intelligence") ? ViewpointReasoning.Compare :
            High("resourcefulness") || High("determination") ? ViewpointReasoning.Practical : ViewpointReasoning.Default;

        // A generated answer can be present provisionally. It must not
        // supply its own precedent in either direction.
        var baseline = BehaviorBaseline(book, state, actor, other, beforeRevision: spoken ? state.Revision : null);
        var voice = baseline.Voice;
        bool? audience = spoken || asking ? company : null;
        var speech = audience.HasValue ? SpokenDelivery(baseline, company) : default;
        var habit = speech.Samples >= 3 ? speech.Delivery : voice.Style(audience);
        var diction = habit.HasFlag(ProfileCadence.Elaborate) ? ViewpointDiction.Extended :
            habit.HasFlag(ProfileCadence.ContractedVoice) ? ViewpointDiction.Familiar :
            careful || High("intelligence") ? ViewpointDiction.Exact : ViewpointDiction.Default;
        bool shift = taxed || new[] { "anger", "fear", "anxiety", "grief", "remorse" }.Any(t =>
            active.Personal(t) is int value && baseline.Count(t) >= 2 && baseline.Deviation(t, value) >= 30);
        bool moderated = false;
        if (spoken && other != null && UsesBaseline(state, actor, other))
        {
            // Different words and feelings are plausible. Look for an
            // actual account of intent or repeated outward modulation,
            // never a guess about deception from the listener's beliefs.
            bool Explain(string key, int shown)
            {
                if (active.Directed(key) is not int actual) return false;
                int warmer = key switch
                {
                    "contempt" or "dismissiveness" or "resentment" or "disregard" => actual - shown,
                    "affection" or "loyalty" or "protectiveness" => shown - actual,
                    _ => 0
                };
                return distant && warmer >= 20 || receptive && warmer <= -20;
            }
            var experience = Experiences(book, state, scene);
            moderated = experience.Encounters.TryGetValue((other, actor), out var prior) &&
                prior.Accounts.TakeLast(24).Reverse().Where(e => e.Revision < state.Revision &&
                    state.Revision - e.Revision <= 24 && scene.Chapter - e.Chapter is >= 0 and <= 2 &&
                    e.Cue.SpeakerView == "intended" && e.Cue.Confidence >= 60).DistinctBy(e => e.Cue.Trait)
                    .Any(e => Explain(e.Cue.Trait, e.Cue.Value)) ||
                ContextPatterns(book, state, actor, other).Any(c => c.Revision < state.Revision &&
                    Explain(c.Trait, c.Typical));
        }
        return new(focus, reasoning, diction, spoken ? speech.Words : null,
            shift, reserved, distant, receptive, moderated) { Speech = speech };
    }
}

public static partial class ProfileTimeline
{
    // Use complete lines only. A model citation can be half a sentence.
    // Unknown company is available only for public, attributed book text.
    private static IEnumerable<BehaviorEvidence> SpokenEvidence(BehaviorBaseline baseline, bool company) =>
        baseline.Evidence.Where(e => e.Public && e.Kind is "speech" or "question" or "reply" &&
            e.Evidence.Length is > 0 and <= 600 && (e.InCompany == company || e.InCompany == null))
            .OrderByDescending(e => e.InCompany == company)
            .DistinctBy(e => StoryEngine.NormalizeWords(e.Evidence)).Take(24);

    internal static SpokenStyle SpokenDelivery(BehaviorBaseline baseline, bool company)
    {
        if (baseline.SpeechSamples == 0) return default(SpokenStyle) with { Company = company };
        var available = SpokenEvidence(baseline, company).ToArray();
        int exact = available.Count(e => e.InCompany == company);
        var lines = exact >= 3 ? available[..exact] : available;
        // An identical fallback spoken repeatedly does not establish a voice.
        if (lines.Length < 3) return new(default, default, default, default, lines.Length, null, company);
        var voice = new BehaviorBaseline(lines).Voice;
        var habits = voice.Style(company);
        int startBeat = 0, endBeat = 0, pairs = 0, breaks = 0, emphatic = 0, delayedQuestions = 0;
        var lengths = new List<int>(lines.Length);
        foreach (var line in lines)
        {
            var text = line.Evidence.Trim().Trim('“', '”', '«', '»', '"', '「', '」', '『', '』').Trim();
            var words = StoryEngine.NormalizeWords(text).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            // Do not mistake an unsegmented writing system for clipped speech.
            if (words.Length == 0 || words.Length == 1 && words[0].Length > 12) continue;
            lengths.Add(words.Length);
            if (text.EndsWith('!') || text.EndsWith('！')) emphatic++;
            var parts = text.Split([',', ';', '—', '.', '!', '?', '…', '。', '！', '？', '،', '؛', '，', '、', '؟'],
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(p => ChoiceWindow.WordCount(p)).Where(n => n > 0).ToArray();
            if (parts.Length < 2) continue;
            if (text.IndexOfAny(['—', '…']) >= 0 || text.Contains("...", StringComparison.Ordinal)) breaks++;
            if (parts[0] <= 3 && parts[^1] >= parts[0] + 2) startBeat++;
            else if (parts[^1] <= 3 && parts[0] >= parts[^1] + 2) endBeat++;
            else if (parts.Length == 2 && Math.Abs(parts[0] - parts[1]) <= 2) pairs++;
            if (text.EndsWith('?') || text.EndsWith('？') || text.EndsWith('؟')) delayedQuestions++;
        }
        bool Often(int n) => n >= 2 && n * 2 >= lines.Length;
        int? median = lengths.Count >= 3 ? Numa.Core.BehaviorBaseline.Median(lengths) : null;
        var shape = median == null ? LineShape.None :
            Often(breaks) ? LineShape.Broken :
            Often(startBeat) ? LineShape.OpeningBeat : Often(endBeat) ? LineShape.FinalBeat :
            Often(pairs) ? LineShape.Paired : median <= 3 ? LineShape.Fragment :
            median <= 6 ? LineShape.Compact : median >= 15 ? LineShape.Flowing : LineShape.Single;
        var register = voice.FormalAddressPercent >= 50 ? SpokenRegister.Courteous :
            habits.HasFlag(ProfileCadence.ContractedVoice) ? SpokenRegister.Contracted :
            habits.HasFlag(ProfileCadence.Elaborate) || voice.MedianWordLength >= 6 ? SpokenRegister.Elaborate :
            voice.MedianWordLength <= 3 ? SpokenRegister.Plain : SpokenRegister.None;
        var habit = voice.QualificationPercent >= 50 ? SpokenHabit.Qualifies :
            voice.ExplanationPercent >= 50 ? SpokenHabit.Explains :
            Often(voice.Directives) ? SpokenHabit.Instructs :
            Often(delayedQuestions) ? SpokenHabit.Delays : voice.QuestionPercent >= 60 ? SpokenHabit.Asks :
            Often(emphatic) ? SpokenHabit.Emphasizes : SpokenHabit.None;
        return new(shape, register, habit, habits, lines.Length, median, company);
    }

    // Detect copied passages locally. Neither examples nor matching phrases
    // are stored in the voice projection or sent to the provider.
    internal static bool ReusesDelivery(BookEdition book, Reading state, string actor, string other,
        SpokenStyle style, string candidate, bool reply, bool requestedRepeat = false)
    {
        if (style.Samples == 0 || candidate.Length is < 12 or > 600) return false;
        var normalized = StoryEngine.NormalizeWords(candidate);
        var words = normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length < 3 || words.Length < 6 && normalized.Length < 22) return false;
        var baseline = BehaviorBaseline(book, state, actor, style.Company ? null : other,
            beforeRevision: reply ? state.Revision : null);
        // An explicit request can repeat a line previously delivered to
        // this listener, never a line from a different audience or a book excerpt.
        if (requestedRepeat && reply && baseline.Evidence.Any(e => e.Revision is int revision &&
            revision > 0 && revision < state.Revision && e.InCompany == style.Company && e.Public &&
            e.Kind is "speech" or "question" or "reply" && e.Evidence == candidate &&
            ExchangeReceipt.DirectDelivery(state.CharacterMemories, revision, e.SceneId,
                state.Turns[revision - 1].Minute, actor, other, candidate))) return false;
        const int size = 7;
        var phrases = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i <= words.Length - size; i++)
            phrases.Add(" " + string.Join(" ", words, i, size) + " ");
        foreach (var line in SpokenEvidence(baseline, style.Company))
        {
            var prior = StoryEngine.NormalizeWords(line.Evidence);
            if (prior == normalized) return true;
            var padded = " " + prior + " ";
            if (phrases.Any(p => padded.Contains(p, StringComparison.Ordinal))) return true;
        }
        return false;
    }
}
