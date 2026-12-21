namespace Numa.Core;

public enum RecollectionKind { Unknown, Direct, Partial, Reported, Tentative, Disputed, Corrected, Historical }

public sealed record Recollection(RecollectionKind Kind, IReadOnlyList<string> Evidence)
{
    internal IReadOnlyList<int> Revisions { get; init; } = [];
}

public static partial class CharacterRecall
{
    internal const string ActionId = "reader:recall";

    public static bool TrySubject(string request, out string subject)
    {
        subject = "";
        var text = request.Trim();
        if (text.StartsWith("remember to ", StringComparison.OrdinalIgnoreCase)) return false;
        foreach (var prefix in new[] { "recall:", "think back ", "try to remember ", "remember ", "recall ",
            "me souvenir ", "se souvenir ", "repense à ", "repenser à ", "rappelle-toi ", "je me souviens " })
        {
            if (!text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
            subject = text[prefix.Length..].Trim();
            return true;
        }
        return false;
    }

    // Newest first, for one observer and audience. A correction supersedes the
    // earlier version only here. The original conversation remains in the journal.
    internal static KnowledgeConfidence AccountConfidence(CharacterMemory memory, IReadOnlyList<CharacterMemory> accounts,
        Reading? reading = null)
    {
        if (memory.Topic != null)
        {
            var disputed = false;
            foreach (var account in accounts)
            {
                if (account.Topic != memory.Topic) continue;
                if (account.Revision > memory.Revision && account.Kind == "account-correction" &&
                    (account.ReportedBy == null || account.ReportedBy == memory.ReportedBy))
                    return KnowledgeConfidence.Unknown;
                if (StatementMeaning.Disagree(account, memory)) disputed = true;
                if (account.Kind == "account-correction" && account.ReportedBy == null) break;
            }
            if (disputed)
            {
                if (reading == null || KnowledgeHistory.Weigh(reading,
                    KnowledgeHistory.Evidence(reading,memory.CharacterId,memory.Topic,accounts))
                    is not { Best: { } best, Rival:null }) return KnowledgeConfidence.Disputed;
                if (StatementMeaning.Disagree(best,memory)) return KnowledgeConfidence.Unknown;
            }
        }
        return memory.Kind switch
        {
            "account-inferred" or "account-mistaken" => KnowledgeConfidence.Believed,
            "account-observed" => KnowledgeConfidence.Observed,
            "account-correction" when memory.ReportedBy == null => KnowledgeConfidence.Observed,
            _ => KnowledgeConfidence.Reported
        };
    }

    internal static bool IsAccount(CharacterMemory memory) =>
        memory.Kind is "account-heard" or "account-observed" or "account-correction" or "account-inferred" or "account-mistaken";

    // Match against words the character actually heard or observed. Shared
    // locations, related objects and recency alone cannot answer a question.
    internal static IEnumerable<string> SignificantWords(string text) =>
        StoryEngine.NormalizeWords(text).Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(w => w switch
            {
                "photo" or "photographed" or "photographs" or "photographie" => "photograph",
                "sent" or "sending" => "send",
                "copied" or "copying" => "copy",
                _ => w
            })
            .Where(w => (w.Length >= 3 || w.Any(char.IsDigit)) &&
                w is not ("the" or "his" or "her" or "they" or "what" or "that" or "this" or "how" or "was" or
                    "where" or "when" or "why" or "did" or "have" or "had" or "were" or "about" or "and" or
                    "for" or "there" or "from" or "with" or "said" or "tell" or "told" or "les" or "une" or
                    "des" or "dans" or "sur" or "avec" or "que" or "qui" or "pour" or "est" or "avait" or "était"));

    public static Recollection Assess(BookEdition book, Reading state, string subject)
    {
        var unknown = new Recollection(RecollectionKind.Unknown, []);
        if (state.BookId != book.Id || state.Edition != book.Edition ||
            book.FindScene(state.SceneId)?.At(state) is not { } scene || !ReaderIntentions.Available(scene, state))
            return unknown;
        var terms = SignificantWords(subject).Take(48).ToHashSet(StringComparer.Ordinal);
        if (terms.Count == 0) return unknown;
        int Score(string text) => SignificantWords(text).Intersect(terms).Count();
        int MatchMemory(CharacterMemory memory)
        {
            var words = memory.Item;
            if (memory.Kind is "said-to" or "heard-from" or "overheard-speech" or "account-heard")
                words += " " + memory.SubjectName;
            if (CharacterAccounts.PublicTopic(book, memory)) words += " " + memory.Topic;
            return Score(words);
        }

        var viewer = scene.ViewpointId;
        var day = book.Calendar?.MinutesPerDay ?? 1440;
        bool yesterday = terms.RemoveWhere(term => term is "yesterday" or "hier") > 0;
        bool prior = terms.RemoveWhere(term => term is "previously" or "earlier" or "auparavant") > 0;
        if (terms.Count == 0) return unknown;
        if (book.FormatVersion>=21 && !prior && !yesterday && scene.World?.Reality is { } rules &&
            rules.Deductions.FirstOrDefault(d=>d.ActorId==viewer && d.Discussion!=null &&
                SignificantWords(d.Discussion.Topic).ToHashSet().SetEquals(terms)) is { } subjectRule &&
            state.ExperienceHistory.FindLast(e=>e.ActorId==viewer && e.SceneId==scene.Id &&
                e.Kind=="deduction" && e.Key==subjectRule.Key && e.Revision<=state.Revision && e.Minute<=state.Minute)
                is { Detail: { } description } receipt && !(receipt.Expires<=state.Minute))
        {
            var reason=DeductionDialogue.Basis(scene,state,subjectRule.Key);
            var assessment=CharacterReality.ReasoningFindings(scene,state,viewer)
                .Where(f=>f.Kind=="claim" && rules.Claims?.Any(c=>c.ActorId==viewer &&
                    c.Key==f.Key && subjectRule.Clues.Contains(c.Source))==true).Select(f=>f.Text);
            var visible=reason.Concat(assessment).Append(description).Distinct()
                .Where(line=>PassageSafety.Allows(book,scene,state,line)).Take(12).ToArray();
            if (visible.Length!=0)
                return new(receipt.State=="refuted" ? RecollectionKind.Corrected : RecollectionKind.Tentative,visible);
        }
        if (yesterday || prior)
        {
            // A historical question can refer to an account since corrected.
            // Limit it to what this person actually knew at the requested time.
            var history = state.CharacterMemories.AsEnumerable().Reverse().Where(m =>
                m.CharacterId == viewer && m.Revision <= state.Revision && m.Item.Length is > 0 and <= 1000 &&
                ReadingConcepts.Remembered(state,m) &&
                (IsAccount(m) || m.Kind == "event-observation" || m.LocationBound || m.Fixture != null) &&
                (!yesterday || KnowledgeHistory.LearnedMinute(state,m) / day == state.Minute / day - 1));
            var previous = history.Where(m => MatchMemory(m) > 0).Take(32)
                .Where(m => PassageSafety.Allows(book,scene,state,IncidentalActions.MemoryDescription(m)) &&
                    (!CharacterAccounts.PublicTopic(book,m) || PassageSafety.Allows(book,scene,state,m.Topic!)))
                .DistinctBy(m => (m.Topic, m.Item, KnowledgeHistory.ObservedMinute(state,m))).Take(3).Reverse()
                .Select(m => KnowledgeHistory.Dated(state, m)).ToArray();
            return previous.Length == 0 ? unknown : new(RecollectionKind.Historical,previous);
        }
        var salience = new MemorySalience(state, viewer, book.Calendar?.MinutesPerDay ?? 1440);
        var accessible = Candidates(scene, state, null, null).Where(m => m.Revision <= state.Revision);
        var hits = accessible.Where(m => m.Item.Length is > 0 and <= 1000)
            .Select(m => (Memory: m, Matches: MatchMemory(m), Strength: salience.Strength(m)))
            .Where(hit => hit.Matches > 0 && (hit.Strength > 0 || IsAccount(hit.Memory))).OrderByDescending(hit => hit.Matches)
            .ThenByDescending(hit => IsAccount(hit.Memory)).ThenByDescending(hit => hit.Strength).ThenByDescending(hit => hit.Memory.Revision)
            .Take(12);
        var best = hits.FirstOrDefault(hit =>
            PassageSafety.Allows(book, scene, state, IncidentalActions.MemoryDescription(hit.Memory)) &&
            (!CharacterAccounts.PublicTopic(book, hit.Memory) || PassageSafety.Allows(book, scene, state, hit.Memory.Topic!)));
        var fact = FactVisibility.ForPrompt(book, scene, state)
            .Where(f => f.Kind is "knowledge" or "memory" || f.Relationship != null)
            .Select(f => (f.Label, Matches: Score(f.Label))).Where(f => f.Matches > best.Matches)
            .OrderByDescending(f => f.Matches).FirstOrDefault(f => PassageSafety.Allows(book, scene, state, f.Label));
        var episode = EpisodeMemory.Match(book, state, terms, salience);
        if (best.Memory is { } past && KnowledgeHistory.Stale(state,past) &&
            !accessible.Any(m => m.Topic == past.Topic && (m.Topic != null || m.Item == past.Item) &&
                KnowledgeHistory.ObservedMinute(state,m) >= KnowledgeHistory.ObservedMinute(state,past) &&
                KnowledgeHistory.Current(state,m)))
            return new(RecollectionKind.Historical, [KnowledgeHistory.Describe(state, past)]);
        if (episode.Score > best.Matches && episode.Score > fact.Matches)
        {
            var french = ReaderIntentions.InFrench(subject) || StoryEnvironment.French(book);
            return new(episode.Score == terms.Count && !episode.Episodes.Any(e => e.Faint)
                    ? RecollectionKind.Direct : RecollectionKind.Partial,
                episode.Episodes.Select(e => e.Describe(french)).ToArray())
                { Revisions = episode.Episodes.Where(e => !e.Faint).Select(e => e.Revision).ToArray() };
        }
        if (fact.Label != null)
            return new(fact.Matches == terms.Count ? RecollectionKind.Direct : RecollectionKind.Partial, [fact.Label]);
        if (best.Memory is not { } memory) return unknown;

        if (IsAccount(memory) && memory.Topic != null)
        {
            var accounts = KnowledgeHistory.Evidence(state,viewer,memory.Topic,accessible.Reverse())
                .Where(m => PassageSafety.Allows(book, scene, state, IncidentalActions.MemoryDescription(m))).ToArray();
            var assessment = KnowledgeHistory.Weigh(state,accounts);
            if (assessment.Best is not { } latest) return unknown;
            if (KnowledgeHistory.Stale(state,latest))
                return new(RecollectionKind.Historical, [KnowledgeHistory.Describe(state,latest)]);
            // A checked document can settle the next decision while the
            // conflicting testimony remains an actual dispute in the journal.
            var rival = assessment.Rival;
            if (rival == null && latest.Kind != "account-correction" && latest.EvidenceSource?.StartsWith(
                "document/",StringComparison.Ordinal) == true)
                rival = accounts.FirstOrDefault(m => KnowledgeHistory.Current(state,m) &&
                    StatementMeaning.Disagree(latest,m) && state.SocialHistory.Exists(h =>
                        h.ActorId == viewer && h.SubjectId == m.ReportedBy && h.Kind == "disputed" &&
                        h.Revision <= state.Revision && h.Revision >= m.Revision && h.Key == memory.Topic));
            if (rival is { } other)
            {
                return new(RecollectionKind.Disputed,
                    [IncidentalActions.MemoryDescription(other), IncidentalActions.MemoryDescription(latest)])
                    { Revisions = [other.Revision, latest.Revision] };
            }
            if (latest.Kind == "account-correction")
                return new(RecollectionKind.Corrected, [IncidentalActions.MemoryDescription(latest)]);
            memory = latest;
        }
        var kind = memory.Kind switch
        {
            _ when state.Corrections.Any(c => c.ActorId == viewer && c.Kind == "memory" &&
                c.Revision == memory.Revision && c.Replacement == memory.Item) => RecollectionKind.Corrected,
            // The observer cannot know an interpretation is mistaken until
            // evidence reaches them, even if the private edition already knows.
            "account-mistaken" or "account-inferred" or "inferred" or "anticipation" => RecollectionKind.Tentative,
            "speech-fragment" => RecollectionKind.Partial,
            "heard-from" or "overheard-speech" or "account-heard" => RecollectionKind.Reported,
            _ when best.Matches < terms.Count => RecollectionKind.Partial,
            _ => RecollectionKind.Direct
        };
        return new(kind, [IncidentalActions.MemoryDescription(memory)]) { Revisions = [memory.Revision] };
    }

    public static (StoryAction Action, Reading State) Recall(BookEdition book, Reading state, string subject, bool french = false) =>
        Recall(book, state, subject, french, requireEvidence: false)!.Value;

    internal static (StoryAction Action, Reading State)? Recall(BookEdition book, Reading state, string subject,
        bool french, bool requireEvidence)
    {
        if (string.IsNullOrWhiteSpace(subject) || subject.Length > 500 || subject.Any(char.IsControl) ||
            book.FindScene(state.SceneId) is not { } scene || !ReaderIntentions.Available(scene, state))
            throw new InvalidOperationException("Choose a subject to recall in a playable character scene.");
        var recall = Assess(book, state, subject);
        // A shared word is insufficient to replace a rejected generated memory.
        // Deliberate local queries can still report incomplete or missing evidence.
        if (requireEvidence && recall.Kind is RecollectionKind.Unknown or RecollectionKind.Partial) return null;
        var heading = recall.Kind switch
        {
            RecollectionKind.Direct => french ? "Souvenir précis" : "Remembered detail",
            RecollectionKind.Partial => french ? "Souvenir partiel" : "Partial recollection",
            RecollectionKind.Reported => french ? "Propos rapportés" : "What was said",
            RecollectionKind.Tentative => french ? "Impression incertaine" : "Tentative impression",
            RecollectionKind.Disputed => french ? "Les récits divergent." : "The accounts disagree.",
            RecollectionKind.Corrected => french ? "Souvenir rectifié" : "Later correction",
            RecollectionKind.Historical => french ? "Observation antérieure" : "Earlier observation",
            _ => french ? "Aucun souvenir précis à ce sujet." : "No clear recollection of that."
        };
        var action = new StoryAction
        {
            Id = ActionId, Label = french ? "Se souvenir" : "Recall a detail",
            Passage = string.Join("\n\n", recall.Evidence.Prepend(heading)), IsReaderControl = true
        };
        var next = StoryEngine.ApplyResolved(book, state, action);
        if (recall.Revisions.Count != 0)
            next.Turns[^1] = next.Turns[^1] with { Rehearsal = new(scene.ViewpointId, recall.Revisions.Distinct().ToArray()) };
        return (action, next);
    }
}
