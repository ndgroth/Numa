using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class FoleyMatchingChecks
{
    internal static async Task RunAsync(string folder,string sheetPath,string previousFolder)
    {
        var source=BookCatalog.LoadEditionFolder(folder).Edition;
        var sheet=await SoundPerformanceSheet.ReadAsync(sheetPath,default);
        sheet.Validate(source);
        var book=source.Book;
        // Include a supplementary character to exercise UTF-16 offsets, and
        // renumber sections independently of stable scene and viewpoint IDs.
        const string prefix="\U0001F3B5\n\n";
        BookEdition Changed(IEnumerable<Scene> scenes) => new() { Id=book.Id, Scenes=[..scenes] };
        var revised=Changed(book.Scenes.Select(s=>new Scene
        {
            Id=s.Id, Chapter=s.Chapter+1, ViewpointId=s.ViewpointId, Passage=prefix+s.Passage,
            PassageSounds=s.PassageSounds?.Select(c=>c with { Start=c.Start+prefix.Length }).ToArray()
        }));
        var moved=SoundCarryover.Match(book,revised,sheet.Events);
        var lookup=moved.Matched.ToDictionary(e=>(e.SceneId,e.Key));
        Check.That(moved.Unresolved.Length==0 && lookup.Count==sheet.Events.Length,
            "revised passage offsets retain all sound placements");
        foreach (var original in sheet.Events)
        {
            var key=original.Key.Split(':');
            key[1]=(int.Parse(key[1])+prefix.Length).ToString();
            Check.That(lookup[(original.SceneId,string.Join(':',key))].Parts.SequenceEqual(original.Parts),
                "every shifted performance retains its tracks, timing and spatial settings");
        }

        var extra=sheet.Events.First(e=>e.AdditionalSound()!=null);
        var scene=source.Scene(extra.SceneId);
        var duplicate=Changed([new Scene { Id=scene.Id,ViewpointId=scene.ViewpointId,Passage=scene.Passage+" "+scene.Passage }]);
        var uncertain=SoundCarryover.Match(book,duplicate,[extra]);
        Check.That(uncertain.Matched.Length==0 && uncertain.Unresolved.Single().Event==extra,
            "a repeated action cannot inherit the original performance by position alone");
        var renamed=Changed([new Scene { Id=scene.Id+"-renamed",ViewpointId=scene.ViewpointId,Passage=scene.Passage }]);
        Check.That(SoundCarryover.Match(book,renamed,[extra]).Matched.Single().SceneId==renamed.Scenes.Single().Id,
            "a renamed scene with unique matching text and viewpoint can retain a performance");
        var other=Changed([new Scene { Id=scene.Id,ViewpointId=scene.ViewpointId+"-other",Passage=scene.Passage }]);
        Check.That(SoundCarryover.Match(book,other,[extra]).Unresolved.Single().Event==extra,
            "identical prose does not move an effect to another listener");

        var archived=BookCatalog.LoadEditionFolder(previousFolder).Edition;
        var mapped=SoundCarryover.Match(book,archived.Book,sheet.Events);
        var restored=SoundCarryover.Match(archived.Book,book,mapped.Matched);
        var originals=sheet.Events.ToDictionary(e=>(e.SceneId,e.Key));
        Check.That(mapped.Matched.Length>0 && mapped.Matched.Length+mapped.Unresolved.Length==sheet.Events.Length &&
            restored.Unresolved.Length==0 && restored.Matched.Length==mapped.Matched.Length &&
            restored.Matched.All(e=>originals[(e.SceneId,e.Key)].Parts.SequenceEqual(e.Parts)),
            "round-tripping real edited passages restores original offsets, takes and performance details");
        Console.WriteLine($"Passed {book.Title} shift of {lookup.Count} cues. " +
            $"{mapped.Matched.Length} matched the archived text, {mapped.Unresolved.Length} required review.");
    }
}
