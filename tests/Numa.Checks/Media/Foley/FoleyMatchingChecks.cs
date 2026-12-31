using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class FoleyMatchingChecks
{
    internal static void CheckReusedSceneIds()
    {
        const string closing = "closed the gate";
        const string name = "Mira";
        const string phrase = "He was waiting";
        const string original = "Mira packed the skiff and closed the gate before the wind rose. He was waiting outside the harbour office.";
        const string other = "Mira called from the hill. The guard closed the gate after lunch. He was waiting near the ruined tower.";
        static BookEdition Edition(string text, int chapter) => new()
        {
            Id = "harbour",
            Scenes = [new Scene
            {
                Id = "crossing", Chapter = chapter, ViewpointId = "pilot", Passage = text,
                PassageSounds = [new PassageSound(text.IndexOf(closing, StringComparison.Ordinal), closing.Length, "door")]
            }]
        };
        SoundPart[] parts = [new(0, 0, new string('a', 64), .65, 1, 0, 0, 1, 1, "wood")];
        var source = Edition(original, 3);
        SoundPerformance[] events =
        [
            new("crossing", $"room:0:{name.Length}", parts),
            new("crossing", $"door:{original.IndexOf(closing, StringComparison.Ordinal)}", parts),
            new("crossing", $"custom:{original.IndexOf(phrase, StringComparison.Ordinal)}:{phrase.Length}", parts)
        ];
        foreach (var chapter in new[] { 3, 5 })
        {
            var reused = SoundCarryover.Match(source, Edition(other, chapter), events);
            Check.That(reused.Matched.Length == 0 && reused.Unresolved.Select(r => r.Event).SequenceEqual(events),
                "A reused scene ID, shared name and short recurring actions do not identify the original encounter.");
        }

        const string prefix = "⚓\U0001F30A\n\n";
        var shifted = Edition(prefix + original.Replace("office.", "office, alone."), 6);
        var carried = SoundCarryover.Match(source, shifted, events);
        Check.That(carried.Unresolved.Length == 0 && carried.Matched.Length == events.Length &&
            carried.Matched.Zip(events).All(pair => pair.First.Parts.SequenceEqual(pair.Second.Parts) &&
                int.Parse(pair.First.Key.Split(':')[1]) == prefix.Length + int.Parse(pair.Second.Key.Split(':')[1])),
            "Revised chapters keep a unique local context and use UTF-16 offsets after a supplementary character.");
        var shortScene = Edition(closing, 1);
        var single = new SoundPerformance("crossing", "door:0", parts);
        var longer = Edition(prefix + closing, 2);
        var moved = SoundCarryover.Match(shortScene, longer, [single]);
        Check.That(moved.Matched.Single().Key == $"door:{prefix.Length}" &&
            SoundCarryover.Match(longer, shortScene, moved.Matched).Matched.Single().Key == single.Key,
            "A complete short paragraph can gain and lose a preceding paragraph without losing its sound.");
    }

    internal static async Task RunAsync(string folder,string sheetPath,string previousFolder)
    {
        CheckReusedSceneIds();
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
