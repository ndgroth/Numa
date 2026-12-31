using Numa.Core;

namespace Numa.Foley;

public sealed record SoundPerformanceReview(SoundPerformance Event, string Evidence, string Reason);
public sealed record PendingSoundPlacement(string OriginEdition, string OriginDigest, string TargetEdition,
    SoundPerformanceReview Review);
public sealed record SoundCarryoverResult(SoundPerformance[] Matched, SoundPerformanceReview[] Unresolved);

/// <summary>Relocate reviewed sound events without choosing a new take or changing its performance.</summary>
public static class SoundCarryover
{
    private sealed record Move(SoundPerformance Original, SoundPerformance Target, string Evidence);

    public static SoundCarryoverResult Match(BookEdition previous, BookEdition current,
        IReadOnlyList<SoundPerformance> events, CancellationToken token = default)
    {
        if (previous.Id != current.Id || events.Count > SoundPerformanceSheet.MaximumEvents)
            throw new InvalidDataException("Sound placements must belong to one title and fit a single sheet.");
        var proposed = new List<Move>(events.Count);
        var review = new List<SoundPerformanceReview>();
        ILookup<(string, string), Scene>? byPassage = null;
        foreach (var group in events.GroupBy(e => e.SceneId))
        {
            token.ThrowIfCancellationRequested();
            var old = previous.FindScene(group.Key) ?? throw new InvalidDataException("Missing original sound scene.");
            var next = current.FindScene(old.Id);
            if (old.Passage.Length>0 && next?.Passage!=old.Passage)
            {
                // Scene IDs can change during compilation. Chapter numbers and titles
                // alone do not identify a scene, particularly in a multi-viewpoint book.
                byPassage ??= current.Scenes.ToLookup(s => (s.ViewpointId, s.Passage));
                var hits = byPassage[(old.ViewpointId, old.Passage)].Take(2).ToArray();
                if (hits.Length==1 && (next is null || next.ViewpointId==old.ViewpointId)) next=hits[0];
            }
            var oldCues = (old.PassageSounds ?? []).ToLookup(c => $"{c.Cue}:{c.Start}", StringComparer.Ordinal);
            var sameText = next?.Passage == old.Passage;
            foreach (var entry in group)
            {
                token.ThrowIfCancellationRequested();
                var extra = entry.AdditionalSound();
                var anchor = extra ?? oldCues[entry.Key].FirstOrDefault();
                if (anchor is null || !entry.Valid || anchor.Start > old.Passage.Length - anchor.Length)
                    throw new InvalidDataException($"Invalid stored performance {old.Id} / {entry.Key}.");
                var evidence = old.Passage.Substring(anchor.Start, anchor.Length);
                if (next is null || next.ViewpointId != old.ViewpointId)
                {
                    review.Add(new(entry,evidence,"The original scene or listening viewpoint changed."));
                    continue;
                }

                int? start = extra is null
                    ? FindCue(old, next, anchor, evidence, sameText)
                    : sameText ? anchor.Start : FindAdditionalSound(old, next, anchor, evidence);
                if (start is null)
                {
                    review.Add(new(entry,evidence,"The original action or cue changed, disappeared or has multiple possible matches."));
                    continue;
                }
                // A revised source may now supply an authored cue for a
                // movement previously timed by the sound editor.
                var nowAuthored=extra is not null && next.PassageSounds?.Any(c=>
                    c.Cue==anchor.Cue && c.Start==start && c.Length==anchor.Length && c.Design is null)==true;
                var key = extra is null || nowAuthored ? $"{anchor.Cue}:{start}" : $"{anchor.Cue}:{start}:{anchor.Length}";
                proposed.Add(new(entry,entry with { SceneId=next.Id, Key=key },evidence));
            }
        }

        var matched = new List<SoundPerformance>(proposed.Count);
        foreach (var group in proposed.GroupBy(m => m.Target.SceneId))
        {
            var conflicts = group.GroupBy(m => m.Target.Key).Where(g => g.Count()>1)
                .Select(g=>g.Key).ToHashSet(StringComparer.Ordinal);
            var overLimit = group.Count() > StorySound.MaximumPassageSounds;
            foreach (var move in group)
            {
                if (overLimit || conflicts.Contains(move.Target.Key))
                    review.Add(new(move.Original,move.Evidence,"Multiple placements compete for space in the new scene."));
                else matched.Add(move.Target);
            }
        }
        return new([..matched],[..review]);
    }

    private static int? FindCue(Scene old, Scene next, PassageSound anchor, string evidence, bool sameText)
    {
        bool Equivalent(Scene scene, PassageSound cue) =>
            cue.Cue == anchor.Cue && cue.Design == anchor.Design && cue.Length == anchor.Length &&
            scene.Passage.AsSpan(cue.Start,cue.Length).SequenceEqual(evidence);
        var matches = (next.PassageSounds ?? []).Where(c => Equivalent(next,c)).ToArray();
        if (sameText) return matches.Any(c=>c.Start==anchor.Start) ? anchor.Start : null;
        if (matches.Length == 0) return null;
        var originals = (old.PassageSounds ?? []).Where(c => Equivalent(old,c)).ToArray();
        if (originals.Length == 1 && matches.Length == 1)
            return Corroborated(old, next, anchor, matches[0].Start) ? matches[0].Start : null;

        // A short recurring phrase needs unique context in both editions.
        // Never fall back to the closest offset or the Nth occurrence.
        var start = Math.Max(0,anchor.Start-48);
        var end = Math.Min(old.Passage.Length, anchor.Start+anchor.Length+48);
        var context = old.Passage[start..end];
        var lead = anchor.Start-start;
        bool SameContext(Scene scene, PassageSound cue) =>
            cue.Start>=lead && scene.Passage.AsSpan(cue.Start-lead).StartsWith(context,StringComparison.Ordinal);
        if (originals.Count(c => SameContext(old,c))!=1) return null;
        var found = matches.Where(c => SameContext(next,c)).Take(2).ToArray();
        return found.Length==1 ? found[0].Start : null;
    }

    private static int? FindAdditionalSound(Scene old,Scene next,PassageSound anchor,string evidence)
    {
        if (evidence.Length==0 || string.IsNullOrWhiteSpace(evidence)) return null;
        static int Unique(string text,string phrase)
        {
            var i = text.IndexOf(phrase,StringComparison.Ordinal);
            return i>=0 && text.IndexOf(phrase,i+1,StringComparison.Ordinal)<0 ? i : -1;
        }
        var at=Unique(next.Passage,evidence);
        if (at>=0 && Unique(old.Passage,evidence)==anchor.Start)
            return Corroborated(old, next, anchor, at) ? at : null;
        // A short action or the opening word of a room can occur repeatedly.
        // Move it only if the surrounding prose identifies the same occurrence
        // uniquely in both editions. Never guess from distance or sequence.
        var left=Math.Max(0,anchor.Start-48);
        var right=Math.Min(old.Passage.Length,anchor.Start+anchor.Length+48);
        var context=old.Passage[left..right];
        if (Unique(old.Passage,context)!=left) return null;
        var relocated=Unique(next.Passage,context);
        return relocated>=0 ? relocated+(anchor.Start-left) : null;
    }

    // A recompile can reuse a scene ID for a different encounter. Even a name
    // or a short phrase such as "shut the gate" can be unique in both passages.
    // Look immediately to either side for support, independent of numbering.
    private static bool Corroborated(Scene old, Scene next, PassageSound anchor, int at)
    {
        var quote = old.Passage.AsSpan(anchor.Start, anchor.Length);
        if (quote.Length >= 24 && ChoiceWindow.WordCount(quote) >= 4) return true;

        const int radius = 48;
        var letters = 0;
        var left = 0;
        var right = 0;
        while (left < radius && left < anchor.Start && left < at &&
            old.Passage[anchor.Start - left - 1] == next.Passage[at - left - 1])
        {
            left++;
            if (char.IsLetterOrDigit(next.Passage[at - left])) letters++;
        }
        var end = anchor.Start + anchor.Length;
        var movedEnd = at + anchor.Length;
        while (right < radius && end + right < old.Passage.Length && movedEnd + right < next.Passage.Length &&
            old.Passage[end + right] == next.Passage[movedEnd + right])
        {
            if (char.IsLetterOrDigit(next.Passage[movedEnd + right])) letters++;
            right++;
        }
        // A very short passage can survive as a complete paragraph, even when
        // the evidence accounts for every word of it.
        static bool WholeParagraph(string text, int start, int end) =>
            (start == 0 || text[start - 1] == '\n') && (end == text.Length || text[end] == '\n');
        return letters >= 8 ||
            left == anchor.Start && end + right == old.Passage.Length &&
            WholeParagraph(next.Passage, at - left, movedEnd + right) ||
            left == at && movedEnd + right == next.Passage.Length &&
            WholeParagraph(old.Passage, anchor.Start - left, end + right);
    }
}
