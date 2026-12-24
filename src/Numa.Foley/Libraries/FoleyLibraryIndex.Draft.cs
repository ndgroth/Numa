using Numa.Core;

namespace Numa.Foley;

public sealed record FoleyDraftMatch(string ClipId, string Cue, int Chapter, string Description);

public sealed partial class FoleyLibraryIndex
{
    // Audition is local and returns only suggestions. Never return the private
    // index, grant approval, or turn these IDs into shared playback URLs.
    public static IReadOnlyList<FoleyDraftMatch> SuggestForDraft(IReadOnlyList<FoleyPackClip> clips,
        BookEdition book, IReadOnlyList<FoleyNeed> needs, IReadOnlySet<StoryRecording> occupied,
        CancellationToken token)
    {
        var slots = new Dictionary<StoryRecording, FoleyNeed?>();
        foreach (var need in needs)
        {
            token.ThrowIfCancellationRequested();
            var cue = need.Key.Split(':', 2)[0];
            if (!StorySound.IsAudibleCue(cue) || book.FindScene(need.SceneId)?.Chapter is not int chapter ||
                chapter < 1 || book.SoundFile(cue, chapter) != null) continue;
            var slot = new StoryRecording(cue, chapter);
            if (occupied.Contains(slot)) continue;
            // A chapter file plays once. Only the sound sheet can repeat
            // an isolated take at the requested intervals.
            if (need.Contacts > 1)
            {
                slots[slot] = null;
                continue;
            }
            // Studio assignments affect the entire chapter. Avoid suggesting a
            // single take for different materials, performers or rhythms.
            var signature = need.RecordingRequest();
            if (!slots.TryAdd(slot, signature) && slots[slot] != signature) slots[slot] = null;
        }

        var eligible = slots.Where(s => s.Value != null).OrderBy(s => s.Key.Chapter).GroupBy(s => s.Value!).ToArray();
        var matches = new List<FoleyDraftMatch>();
        var shown = new Dictionary<string, int>();
        const int maxSuggestionsPerClip = 6;
        if (eligible.Length == 0) return matches;
        foreach (var pack in clips.Where(c => !c.IsTake).GroupBy(c => c.Pack))
        {
            token.ThrowIfCancellationRequested();
            var index = new FoleyLibraryIndex(pack.Select(c => new SoundClip(c.Id, c.Title,
                (c.DurationMs + 999) / 1000, c.Loop, c.Pack, false, default) { Keywords = c.Keywords })
                .ToArray(), Installed, audition: true);
            foreach (var group in eligible)
            {
                token.ThrowIfCancellationRequested();
                if (index.Choose(group.Key) is not { } clip) continue;
                // A recurring ambience may appear in hundreds of chapters.
                // Show a short list and refresh it when the draft changes.
                var count = shown.GetValueOrDefault(clip.Id);
                foreach (var (slot, _) in group.Take(maxSuggestionsPerClip - count))
                {
                    matches.Add(new(clip.Id, slot.Cue, slot.Chapter!.Value, group.Key.Description));
                    count++;
                }
                shown[clip.Id] = count;
            }
        }
        return matches;
    }
}
