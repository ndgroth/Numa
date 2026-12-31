using System.Text.Json;
using Numa.Core;

namespace Numa.BookStudio;

internal static class CompleteEditionCoverage
{
    internal static string Verify(string directory, StoryPackage package, ImportedBook source, StudioDraft draft, bool illustrated)
    {
        var book = package.Book;
        var chapters = book.Scenes.Where(s=>s.ViewpointId==FullBookCompiler.BaselineId && !s.Ending).ToDictionary(s=>s.Chapter);
        if (chapters.Count != source.Chapters.Count || source.Chapters.Any(ch=>!chapters.TryGetValue(ch.Number,out var scene) ||
            scene.Passage != string.Join("\n\n",ch.Paragraphs.Select(p=>p.Text))))
            throw new InvalidDataException("A source section is missing, incomplete or in the wrong edition.");
        var routeIds = PovChoices.ForOpening(book,book.Scenes.Single(s=>s.Id==book.StartScene)).Select(choice=>choice.Person.Id).ToHashSet();
        if (draft.Scenes.Any(s=>!routeIds.Contains(s.Viewpoint))) throw new InvalidDataException("A viewpoint has no playable entry point.");
        var narrative = book.Scenes.Where(s=>s.Id!=book.StartScene && !s.Ending).ToArray();
        var people = book.Characters.Where(c=>c.Id!=FullBookCompiler.BaselineId).ToArray();
        var withPortrait = narrative.Where(s => s.ViewpointPortrait != null).Select(s => s.ViewpointId)
            .Concat(people.Where(c => c.Portrait != null).Select(c => c.Id)).ToHashSet(StringComparer.Ordinal);
        if (illustrated && (narrative.Any(s=>s.Image is null) || people.Any(c=>!withPortrait.Contains(c.Id))))
            throw new InvalidDataException("The illustrated edition has unassigned artwork.");
        if(illustrated && book.PublicImages().Any(file=>!File.Exists(Path.Combine(directory,"assets",file))))
            throw new InvalidDataException("A referenced illustration was not written.");
        var roleScenes=narrative.Count(s=>s.ViewpointId!=FullBookCompiler.BaselineId);
        var prepared=narrative.Where(s=>s.Actions.Any(a=>a.Id==s.Id+".explored.action")).Select(s=>s.Id).ToHashSet();
        var sectionBranches=chapters.Values.Count(s=>prepared.Contains(s.Id));
        var chapterSound=chapters.OrderBy(pair=>pair.Key).Select(pair=>new
        {
            chapter=pair.Key,
            ambience=pair.Value.Ambience,
            passageCues=pair.Value.PassageSounds?.Count ?? 0
        }).ToArray();
        var report=new { sourceSections=source.Chapters.Count, sourceParagraphs=source.Chapters.Sum(c=>c.Paragraphs.Count), personas=routeIds.Count-1,
            responsiveScenes=book.Scenes.Count(s=>s.Arrivals.Count>0), sectionInterventions=chapters.Values.Sum(s=>s.Interventions.Count),
            characterScenes=roleScenes, psychologicalPhases=draft.Cast.Sum(p=>p.Phases.Count), modelRewrittenCharacterScenes=draft.Scenes.Count(s=>s.RoleEnriched), scenesWithArtwork=narrative.Count(s=>s.Image is not null),
            sourceScenesWithReviewedChoices=draft.Scenes.Count(s=>!s.RoleEnriched && s.Choices.Any(c=>c.RecoveredFromReview)),
            preparedSectionExplorations=sectionBranches, preparedCharacterExplorations=narrative.Count(s=>s.ViewpointId!=FullBookCompiler.BaselineId && prepared.Contains(s.Id)),
            portraits=people.Count(c=>withPortrait.Contains(c.Id)), uniqueSceneIllustrations=narrative.Select(s=>s.Image).OfType<string>().Distinct().Count(),
            sceneSoundDefaults=narrative.Where(s=>s.Ambience is not null).GroupBy(s=>s.Ambience!).ToDictionary(g=>g.Key,g=>g.Count()),
            chapterSound };
        File.WriteAllBytes(Path.Combine(directory,"authoring","coverage.json"),JsonSerializer.SerializeToUtf8Bytes(report,new JsonSerializerOptions{WriteIndented=true}));
        static string Count(int value, string noun) => $"{value} {noun}{(value == 1 ? "" : "s")}";
        var detail = $"{Count(source.Chapters.Count, "complete source section")}, " +
                     $"{Count(routeIds.Count - 1, "playable character")} and {Count(roleScenes, "character scene")}.";
        return draft.Voice is null ? detail :
            $"{detail} {Count(sectionBranches, "section")} {(sectionBranches == 1 ? "has" : "have")} prewritten explorations.";
    }
}
