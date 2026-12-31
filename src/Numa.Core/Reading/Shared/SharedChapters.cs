using System.Text.Json.Serialization;

namespace Numa.Core;

public sealed partial record PairedStory
{
    [JsonIgnore] public bool IsChapterReading { get; private init; }

    // Only the published complete-book path is shared. Never follow optional
    // character branches, reveal conditional scenes or manufacture joint choices.
    public static PairedStory? FromChapters(BookEdition book, string digest)
    {
        if (book.FindScene("choose-viewpoint") is not { } picker) return null;
        var openings = PovChoices.ForOpening(book, picker).ToArray();
        var narrator = openings.FirstOrDefault(pair => pair.Person.Id == "source-narrator");
        if (narrator.Action?.To is not { } start || book.FindScene(start) is not { Ending: false } first ||
            first.ViewpointId != "source-narrator") return null;

        var startMinute = book.Scenarios.Find(s => s.Id == "as-" + first.ViewpointId && s.Scene == first.Id)?.StartMinute;
        if (startMinute == 0 && book.Calendar is null) startMinute = null;
        var chapters = new List<(Scene Scene, int? Minute)> { (first, startMinute) };
        while (!chapters[^1].Scene.Ending)
        {
            if (chapters.Count >= 256) return null;
            var (current, minute) = chapters[^1];
            var links = current.Actions.Where(a => a.To != null && a.Requires.Count == 0 &&
                    a.Forbids.Count == 0 && !a.NeedsSituation).ToArray();
            var next = links.Select(a => a.To!).Distinct(StringComparer.Ordinal).Select(book.FindScene)
                .Where(s => s?.ViewpointId == "source-narrator").Take(2).ToArray();
            if (next.Length != 1 || next[0] is not { } chapter ||
                !chapter.Ending && chapter.Chapter != current.Chapter + 1) return null;
            // Only carry the clock across an unambiguous, dated chapter transition.
            var durations = links.Where(a => a.To == chapter.Id).Select(a => WorldRules.Duration(current, a))
                .Distinct().Take(2).ToArray();
            int? arrival = durations is [var delta] && (delta > 0 || book.Calendar != null) &&
                minute <= int.MaxValue - delta ? minute + delta : null;
            chapters.Add((chapter, arrival));
        }

        // All readers meet on page two. Offer speaking roles introduced on
        // the opening page, using exactly the same entry points as solo play.
        var speakers = chapters.SelectMany(c => c.Scene.Speech).Select(line => line.CharacterId).ToHashSet(StringComparer.Ordinal);
        var cast = new List<(string Id, int Start)>();
        var openingPages = ChapterPages(first);
        if (openingPages == null) return null;
        var openingEnd = openingPages[0].End;
        foreach (var (person, action) in openings)
        {
            if (!speakers.Contains(person.Id) || action.To is not { } id ||
                book.FindScene(id) is not { } role || role.ViewpointId != person.Id ||
                PovChoices.ChapterOpening(book, role) is not { } entry || entry.Chapter.Id != first.Id ||
                entry.Start >= openingEnd || cast.Any(c => c.Id == person.Id)) continue;
            cast.Add((person.Id, entry.Start));
            if (cast.Count == MaximumRoles) break;
        }
        if (cast.Count < 2) return null;

        var sections = new List<SharedSection>();
        foreach (var (chapter, minute) in chapters)
        {
            var text = chapter.Passage;
            var pages = chapter == first ? openingPages : ChapterPages(chapter);
            if (pages == null) return null;
            var common = pages.Select(page => text[page.Start..page.End]).ToArray();
            var views = cast.Select(member =>
            {
                var own = common;
                var entry = sections.Count == 0 ? member.Start : 0;
                if (entry > 0) own = [common[0][entry..], .. common.Skip(1)];
                var lines = chapter.Speech.Where(line => line.CharacterId == member.Id).ToArray();
                var cues = pages.Select((page, index) =>
                {
                    var offset = index == 0 ? entry : page.Start;
                    return lines.Where(line => line.Start >= offset && line.Start + line.Length <= offset + own[index].Length)
                        .Select(line => line with { Start = line.Start - offset }).ToArray();
                }).ToArray();
                return new RolePassage(own, []) { PageSpeech = cues };
            }).ToArray();
            sections.Add(new(chapter.Title, views, [], Together: false)
            {
                ChapterSceneId = chapter.Id,
                ChapterMinute = minute,
                Rules = chapter.Ending ? [] : [new(sections.Count + 1)]
            });
        }
        var story = new PairedStory(2, "Read by character", book.Title, cast.Select(c => c.Id).ToArray(),
            sections.ToArray()) { IsChapterReading = true };
        story.Validate(book, digest);
        return story;
    }

    private const int UsualPageLength = 1800;

    private static List<(int Start, int End)>? ChapterPages(Scene chapter)
    {
        var text = chapter.Passage;
        // Keep the original breaks for existing invitations and saved page positions.
        // Only retry a chapter that could not fit in the shared section.
        var pages = Split(UsualPageLength);
        if (pages != null || chapter.Ending || text.Length <= UsualPageLength * MaximumPages) return pages;
        return Split((text.Length - 1) / MaximumPages + 1);

        List<(int Start, int End)>? Split(int target)
        {
            List<(int Start, int End)> result = [];
            for (int start = 0; start < text.Length;)
            {
                var end = chapter.Ending ? text.Length : PageEnd(text, start, target);
                if (end - start > MaximumPageLength || result.Count == MaximumPages ||
                    text.AsSpan(start, end - start).IsWhiteSpace()) return null;
                result.Add((start, end));
                start = end + 2;
            }
            return result.Count == 0 ? null : result;
        }
    }

    private static int PageEnd(string text, int start, int target)
    {
        if (text.Length - start <= target) return text.Length;
        var end = text.IndexOf("\n\n", start + target, StringComparison.Ordinal);
        return end < 0 ? text.Length : end;
    }
}
