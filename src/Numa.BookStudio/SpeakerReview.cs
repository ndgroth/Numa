namespace Numa.BookStudio;

public sealed record ReviewedSpeakers(string Id, int Chapter, string Fingerprint, string Speaker, string Respondent);

internal sealed record SpeakerQuestion(DialoguePair Pair, ReplyPosition Position, string Before, string Between,
    string SourceHash, ReviewedSpeakers? Saved)
{
    internal string Key => ManuscriptCast.Hash(new { SourceHash, Pair, Position, Between });
    internal SpeakerAdvice Advice { get; init; } = SpeakerAdvice.None;
    internal bool CanSelect => Saved == null && Advice is { First: not null, Second: not null,
        Strength: SpeakerStrength.Supported or SpeakerStrength.Possible };
    internal string AdviceKey => ManuscriptCast.Hash(new { Key, Advice });
    internal bool IsQuestion => Pair.Opening.Words.EndsWith('?');
    internal bool HasBeat => Between.IndexOf("\n\n", StringComparison.Ordinal) != Between.LastIndexOf("\n\n", StringComparison.Ordinal);
    internal string Summary => Pair.Opening.Words is { Length: > 85 } words
        ? words[..(char.IsHighSurrogate(words[84]) ? 84 : 85)] + "…" : Pair.Opening.Words;
}

internal sealed class SpeakerReview
{
    private readonly StudioDraft draft;
    private readonly ImportedBook source;
    private readonly ParticipationImport people;
    private readonly Dictionary<string, ReviewedSpeakers> saved = [];
    private readonly Dictionary<string, CastProfile> cast;

    internal SpeakerReview(StudioDraft draft, ImportedBook source, ParticipationImport? participants = null)
    {
        this.draft = draft;
        this.source = source;
        people = participants ?? new(draft, source);
        cast = draft.Cast.ToDictionary(c => c.Id);
        foreach (var review in draft.SpeakerReviews ?? [])
            if (review == null || string.IsNullOrWhiteSpace(review.Id) || !saved.TryAdd(review.Id, review))
                throw new InvalidDataException("Each exchange can have only one speaker assignment.");
    }

    internal bool Eligible(int chapter, string id) => people.Resolved(chapter, id);

    internal IEnumerable<SpeakerQuestion> Advise(int? chapter = null, CancellationToken token = default)
    {
        var confirmed = Resolve(token).ToLookup(p => p.Chapter);
        var chapters = source.Chapters.ToDictionary(c => c.Number);
        var scenes = draft.Scenes.Where(s => s.Evidence.Count > 0 && s.Viewpoint != FullBookCompiler.BaselineId)
            .ToLookup(s => s.Evidence[0].ParagraphId);
        SpeakerAdvisor? advisor = null;
        int? current = null;
        foreach (var row in Scan(chapter, token))
        {
            if (row.Saved != null) { yield return row; continue; }
            var number = row.Pair.Chapter;
            if (advisor == null || number != current)
            {
                current = number;
                advisor = new(chapters[number], people, confirmed[number]);
            }
            yield return row with { Advice = advisor.Evaluate(row.Pair, scenes, token) };
        }
    }

    internal IEnumerable<SpeakerQuestion> Scan(int? chapter = null, CancellationToken token = default,
        bool reviewedOnly = false)
    {
        if (!draft.IncludesCompleteSource) yield break;
        var chapters = reviewedOnly ? saved.Values.Select(s => s.Chapter).ToHashSet() : null;
        foreach (var section in source.Chapters)
        {
            token.ThrowIfCancellationRequested();
            if (chapter != null && chapter != section.Number || chapters?.Contains(section.Number) == false) continue;
            var dialogue = new DialogueAttribution(people.Speakers.At(section.Number));
            ReplyPassages? passages = null;
            Dictionary<(string, int), DialogueTurn>? hints = null;
            foreach (var pair in dialogue.ReviewPairs(section, token))
            {
                if (pair.Opening.Explicit && !Eligible(section.Number, pair.Opening.Actor!) ||
                    pair.Reply.Explicit && !Eligible(section.Number, pair.Reply.Actor!) ||
                    pair.Explicit && !people.DistinctPeople(section.Number, pair.Opening.Actor!, pair.Reply.Actor!)) continue;
                passages ??= new(section, source.Sha256, draft);
                if (passages.Locate(pair).Position is not { } position) continue;
                var prior = saved.GetValueOrDefault(position.Id);
                if (reviewedOnly && prior == null) continue;
                hints ??= dialogue.Pairs(section, token).Where(p => p.Reply.Cue is SpeakerCue.Address or SpeakerCue.Alternation)
                    .ToDictionary(p => (p.Reply.Evidence.ParagraphId, p.Reply.Start), p => p.Reply);
                DialogueTurn Suggest(DialogueTurn line) => line.Actor == null &&
                    hints.TryGetValue((line.Evidence.ParagraphId, line.Start), out var hint) ? hint : line;
                var (before, between) = passages.Context(position);
                yield return new(new(section.Number, Suggest(pair.Opening), Suggest(pair.Reply)), position, before,
                    between, source.Sha256, prior);
            }
        }
    }

    private ReviewedSpeakers Identify(SpeakerQuestion item, string speaker, string respondent)
    {
        var pair = item.Pair;
        if (pair.Opening.Explicit && pair.Opening.Actor != speaker ||
            pair.Reply.Explicit && pair.Reply.Actor != respondent)
            throw new InvalidDataException("Keep the speaker explicitly named in the manuscript.");
        if (!people.DistinctPeople(pair.Chapter, speaker, respondent))
            throw new InvalidDataException("Choose two distinct cast members with clear identities in this chapter.");
        object Identity(string id) => new { id, cast[id].Name, Actor = draft.CastIdentities?.ActorFor(id, pair.Chapter) };
        var fingerprint = ManuscriptCast.Hash(new { item.Key, First = Identity(speaker), Second = Identity(respondent) });
        return new(item.Position.Id, pair.Chapter, fingerprint, speaker, respondent);
    }

    internal StudioDraft Edit(SpeakerQuestion item, string? speaker, string? respondent, bool withdraw = false)
    {
        var id = item.Position.Id;
        if (item.SourceHash != source.Sha256 || item.Saved != saved.GetValueOrDefault(id) || withdraw && item.Saved == null)
            throw new InvalidDataException("The speaker review changed. Reopen this exchange.");
        if (draft.ApprovedReplies?.Any(r => r.Id == id) == true)
            throw new InvalidDataException("Withdraw the approved reply before changing its speakers.");
        var revised = saved.Values.Where(r => r.Id != id).ToList();
        if (!withdraw) revised.Add(Identify(item, speaker ?? "", respondent ?? ""));
        return draft with { SpeakerReviews = revised.Count == 0 ? null : revised };
    }

    // The form sends only fingerprints. Names and evidence always come from
    // this revision, and all selected pairs are applied to one draft snapshot.
    internal StudioDraft ConfirmSelected(IReadOnlyList<SpeakerQuestion> rows)
    {
        if (rows.Count is < 1 or > 5 || rows.DistinctBy(r => r.Position.Id).Count() != rows.Count)
            throw new InvalidDataException("Choose up to five different exchanges.");
        var updates = saved.Values.ToList();
        foreach (var row in rows)
        {
            if (!row.CanSelect || row.SourceHash != source.Sha256 || saved.ContainsKey(row.Position.Id) ||
                draft.ApprovedReplies?.Any(r => r.Id == row.Position.Id) == true)
                throw new InvalidDataException("A speaker suggestion changed. Reopen this page.");
            updates.Add(Identify(row, row.Advice.First!, row.Advice.Second!));
        }
        return draft with { SpeakerReviews = updates };
    }

    // Re-resolve every saved decision at build time. Two adjacent exchanges can
    // share a single quotation, which must keep one identity in both.
    internal IReadOnlyList<DialoguePair> Resolve(CancellationToken token = default)
    {
        if (saved.Count == 0) return [];
        var lines = new Dictionary<(string, int), string>();
        var results = new List<DialoguePair>();
        var seen = new HashSet<string>();
        foreach (var item in Scan(token: token, reviewedOnly: true))
        {
            var review = item.Saved!;
            if (Identify(item, review.Speaker, review.Respondent) != review || !seen.Add(review.Id))
                throw new InvalidDataException("The manuscript or cast changed. Review these speakers again.");
            results.Add(new(item.Pair.Chapter, Confirm(item.Pair.Opening, review.Speaker),
                Confirm(item.Pair.Reply, review.Respondent)));
        }
        if (seen.Count != saved.Count)
            throw new InvalidDataException("A speaker assignment no longer matches an eligible exchange.");
        return results;

        DialogueTurn Confirm(DialogueTurn line, string id)
        {
            var key = (line.Evidence.ParagraphId, line.Start);
            if (!lines.TryAdd(key, id) && lines[key] != id)
                throw new InvalidDataException("Another exchange assigns this line to someone else. Check both pairs.");
            return line with { Actor = id, Cue = SpeakerCue.Reviewed };
        }
    }
}
