namespace Numa.Core;

public static class PovChoices
{
    // A compiled focus sentence identifies an encounter, not necessarily
    // the paragraph where the reader first meets the character.
    public static (Scene Chapter, int Start, int End)? ChapterOpening(BookEdition book, Scene role)
    {
        if (role.Ending || role.Interventions.Count != 0 || role.ViewpointId == "source-narrator" ||
            role.Passage.Length == 0) return null;
        var section = book.Chapters?[role.Chapter] ?? book.Scenes.Where(s => s.Chapter == role.Chapter);
        var chapter = section.FirstOrDefault(s => !s.Ending && s.ViewpointId == "source-narrator" &&
            s.Actions.Any(a => a.Id == "enter-" + role.Id && a.To == role.Id &&
                a.Requires.Count == 0 && a.Forbids.Count == 0 && !a.NeedsSituation));
        var person = book.CastById?.GetValueOrDefault(role.ViewpointId) ??
            book.Characters.Find(c => c.Id == role.ViewpointId);
        if (chapter is null || person is null) return null;
        var text = chapter.Passage;
        // Earlier editions have no offsets. Accept only one exact match in
        // the section that explicitly links to this character's encounter.
        var anchor = role.SourceEntryOffset ?? text.IndexOf(role.Passage, StringComparison.Ordinal);
        if (anchor < 0 || anchor >= text.Length ||
            !text.AsSpan(anchor).StartsWith(role.Passage, StringComparison.Ordinal) ||
            role.SourceEntryOffset is null && anchor != text.LastIndexOf(role.Passage, StringComparison.Ordinal)) return null;

        var boundary = text.LastIndexOf("\n\n", FirstMention(text, person, anchor), StringComparison.Ordinal);
        var start = boundary < 0 ? 0 : boundary + 2;
        var end = text.Length;
        foreach (var cut in chapter.Interventions)
        {
            if (cut.Offset <= anchor) start = Math.Max(start, cut.Offset);
            else end = Math.Min(end, cut.Offset);
        }
        while (start < end && char.IsWhiteSpace(text[start])) start++;
        if (start >= end || end < anchor + role.Passage.Length) return null;
        return (chapter, start, end);
    }

    private static int FirstMention(string text, StoryCharacter person, int anchor)
    {
        var first = anchor;
        foreach (var name in person.Aliases.Prepend(person.Name))
        {
            if (string.IsNullOrWhiteSpace(name)) continue;
            for (var from = 0; from < first;)
            {
                var match = text.IndexOf(name, from, StringComparison.OrdinalIgnoreCase);
                if (match < 0 || match >= first) break;
                var end = match + name.Length;
                if ((match == 0 || !char.IsLetterOrDigit(text[match - 1])) &&
                    (end == text.Length || !char.IsLetterOrDigit(text[end])))
                {
                    first = match;
                    break;
                }
                from = match + 1;
            }
        }
        return first;
    }

    public static string? OpeningPortrait(BookEdition book, StoryCharacter person, StoryAction action) =>
        action.To is { } id && book.FindScene(id) is { } scene
            ? scene.ReviewedPortrait(person.Id,scene.ViewpointPortrait ?? person.Portrait) : person.Portrait;

    // Editions can offer a picker alongside a direct opening used by existing readings and playtests.
    public static string? PickerScenario(BookEdition book) =>
        book.StartScene == "choose-viewpoint" ? null :
        book.Scenarios.FirstOrDefault(s => s.Id == "choose-viewpoint" && s.Scene == s.Id)?.Id;

    public static bool IsPicker(BookEdition book, Scene scene) =>
        scene.Id == "choose-viewpoint" && (scene.Id == book.StartScene || PickerScenario(book) != null);

    public static IEnumerable<(StoryCharacter Person, StoryAction Action)> InSection(BookEdition book, Scene scene)
    {
        if (scene.Ending) yield break;
        foreach (var role in StoryTime.Perspectives(book,scene)) yield return role;
        foreach (var role in ChapterPeers(book, scene)) yield return role;
        var prefix = scene.ViewpointId == "source-narrator" ? "enter-" : "switch-role-";
        var destinations = scene.Actions.Where(a => a.Id.StartsWith(prefix,StringComparison.Ordinal) && a.To is not null &&
            a.Requires.Count==0 && (a.Forbids.Count==0 || book.FindScene(a.To)?.ReplyReturn?.EntryAction == a.Id) &&
            !a.NeedsSituation).ToLookup(a=>a.To!,StringComparer.Ordinal);
        if (destinations.Count==0) yield break;
        var people = book.CastById ?? book.Characters.ToDictionary(p=>p.Id,StringComparer.Ordinal);
        var section = book.Chapters?[scene.Chapter] ?? book.Scenes.Where(s=>s.Chapter==scene.Chapter);
        foreach (var target in section)
            if (destinations.Contains(target.Id) && people.TryGetValue(target.ViewpointId,out var person) &&
                (!scene.Canonical.People.Any(p=>p.Id==target.ViewpointId) ||
                    scene.People.Any(p=>p.Id==target.ViewpointId && !p.Masked)))
                foreach (var choice in destinations[target.Id])
                    yield return (person,choice);
    }

    // A compiled character route can share the narrator's explicit entry
    // links. Carry only the new role's opening facts and retire the old focus.
    internal static IEnumerable<(StoryCharacter Person, StoryAction Action)> ChapterPeers(BookEdition book, Scene scene)
    {
        if (scene.Ending || !scene.Id.StartsWith("role.", StringComparison.Ordinal) ||
            scene.ViewpointId == "source-narrator" || scene.Interventions.Count != 0 ||
            scene.Actions.Any(a => a.Id.StartsWith("switch-role-", StringComparison.Ordinal))) yield break;
        var section = book.Chapters?[scene.Chapter] ?? book.Scenes.Where(s => s.Chapter == scene.Chapter);
        var source = section.FirstOrDefault(s => s.ViewpointId == "source-narrator" && s.Interventions.Count == 0 &&
            s.Actions.Any(a => a.Id == "enter-" + scene.Id && a.To == scene.Id));
        if (source is null) yield break;
        var exit = scene.Actions.FirstOrDefault(ReadingControls.Rejoin) ?? scene.Actions.FirstOrDefault(ReadingControls.Continue);
        if (exit is null) yield break;
        foreach (var (person, entry) in InSection(book, source))
        {
            if (person.Id == scene.ViewpointId || entry.To is null || entry.Minutes != 0 ||
                entry.Id != "enter-" + entry.To ||
                scene.Canonical.People.Any(p => p.Id == person.Id) && !scene.People.Any(p => p.Id == person.Id && !p.Masked))
                continue;
            yield return (person, new StoryAction
            {
                Id = "at-role.chapter." + entry.To, Label = entry.Label, To = entry.To,
                Passage = entry.Passage, Add = entry.Add,
                Remove = exit.Remove.Where(id => id.StartsWith(scene.Id + ".mind.", StringComparison.Ordinal)).ToList(),
                IsReaderControl = true
            });
        }
    }

    // Character selection is a navigation screen. Only unconditional, authored
    // opening actions with a corresponding playable scenario can appear here.
    public static IEnumerable<(StoryCharacter Person, StoryAction Action)> ForOpening(BookEdition book, Scene scene)
    {
        if (!IsPicker(book, scene)) yield break;
        var destinations = book.Scenarios.ToDictionary(s => s.Id,s => s.Scene,StringComparer.Ordinal);
        var people = book.Characters.ToDictionary(c=>c.Id,StringComparer.Ordinal);
        foreach (var action in scene.Actions)
        {
            if (!action.Id.StartsWith("follow-",StringComparison.Ordinal) || action.Requires.Count!=0 ||
                action.Forbids.Count!=0 || action.NeedsSituation) continue;
            var id=action.Id["follow-".Length..];
            if (people.TryGetValue(id,out var person) && destinations.TryGetValue("as-"+id,out var target) && target==action.To)
                yield return (person,action);
        }
    }
}
