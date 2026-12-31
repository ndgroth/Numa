using System.Text.Json;
using Numa.Core;
using Numa.Intelligence;

namespace Numa.Checks;

internal static class ChapterWeavingChecks
{
    private const string Tank = "The gauge reads four litres.";
    private const string Low = "Only one litre remains in the tank.";
    private const string Tag = "A brass tag lies on the shelf.";
    private const string Bare = "The shelf is empty.";
    private const string Call = "“Keep watch.”";
    private const string Dusk = "The lamps are lit.";
    private static readonly string Middle = string.Concat(Enumerable.Repeat("Waves break across the rocks. ", 120));

    internal static BookEdition Edition(string heading = "The old shed", string viewpoint = "protagonist")
    {
        var book = new BookEdition
        {
            Id = "watch", Title = "The Watch", Author = "Fixture", Description = "A light on the coast.",
            FormatVersion = BookEdition.DeliberationFormat, Edition = "1.0", Cover = "cover.png",
            StartScene = "start", IncidentalPolicy = new(),
            NarrativeStyle = new() { Tense = "Present", Perspective = "Third", Tone = "Quiet" },
            Situations = [new("fuel","protagonist","Fuel") { InitialValue = 4, Minimum = 0, Maximum = 4 }],
            Facts = [new() { Id = "night", Kind = "event", Label = "Night watch", ReaderVisible = true,
                KnownTo = ["protagonist","observer"] }],
            Scenes = [new()
            {
                Id = "start", Chapter = 1, Title = "First watch", Location = "Shed", PlaceId = "yard",
                ViewpointName = "Pip", Passage = Tag, AllowIncidentalItems = true,
                Surfaces = ["shelf"], InitialPlacements = [new("key-tag","brass tag","shelf")],
                Actions = [
                    new() { Id = "drain", Label = "Fill the lamp", Passage = "Pip fills the lamp.",
                        SituationChanges = [new("fuel") { Set = 1 }] },
                    new() { Id = "refill", Label = "Refill the tank", Passage = "Pip fills the tank.",
                        SituationChanges = [new("fuel") { Set = 4 }] },
                    new() { Id = "late", Label = "Take the night watch", Passage = "Pip volunteers.", Add = ["night"] },
                    new() { Id = "next", Label = "Head for the cliffs", Passage = "Pip sets out.", To = "watch-2" }
                ]
            }]
        };
        for (int chapter = 2; chapter <= 7; chapter++)
        {
            bool future = chapter >= 6;
            var text = $"{heading} {chapter}.\n\n{Tank}\n\n{Middle}\n\n{Call}\n\n{Tag}";
            var alternate = chapter == 6 ? $"{Dusk}\n\n{Tag}\n\n{Tank}" : $"{Dusk}\n\n{Tank}";
            book.Scenes.Add(new()
            {
                Id = $"watch-{chapter}", Chapter = chapter, Title = $"Day {chapter}", Location = "Shed",
                ViewpointId = future ? viewpoint : "protagonist", ViewpointName = "Pip", PlaceId = "yard",
                Passage = future ? text : "Pip checks the tide.", Ending = chapter == 7,
                Actions = chapter == 7 ? [] :
                    [new() { Id = "next", Label = "Continue the watch", Passage = "Pip moves on.", To = $"watch-{chapter+1}" }],
                Speech = future ? [new(text.IndexOf(Call,StringComparison.Ordinal),Call.Length,viewpoint)] : [],
                // Persisted order differs from display order deliberately.
                LocationClaims = future ?
                    [new("key-tag","yard","shelf","label",text.IndexOf(Tag,StringComparison.Ordinal),Tag,Bare)] : [],
                SituationClaims = future ? [new("fuel",4,text.IndexOf(Tank,StringComparison.Ordinal),Tank,Low)] : [],
                Arrivals = future ? [new() { Requires = ["night"], Passage = alternate }] : []
            });
        }
        book.Validate();
        return book;
    }

    private static WovenScene Reload(WovenScene woven)
    {
        var json = JsonSerializer.Serialize(woven,JsonSerializerOptions.Web);
        Check.That(json.Length < 1000 && !json.Contains("litre",StringComparison.Ordinal) &&
            !json.Contains("shelf",StringComparison.Ordinal) && !json.Contains("Waves",StringComparison.Ordinal),
            "The projection stored authored prose instead of anchored changes.");
        return JsonSerializer.Deserialize<WovenScene>(json,JsonSerializerOptions.Web)!;
    }

    private static WovenScene Update(Scene scene, Reading state, WovenScene? previous)
    {
        var before = JsonSerializer.Serialize(state);
        var result = ChapterWeaving.Update(scene,state,previous) ?? throw new InvalidOperationException("Missing projected scene.");
        Check.That(result.Passage == SceneContinuity.Passage(scene,state) &&
            ChapterWeaving.Read(scene,state,Reload(result)) == result.Passage && JsonSerializer.Serialize(state) == before,
            "Future projection changed a reading or diverged from the authoritative opening.");
        return result;
    }

    internal static Task RunAsync()
    {
        var book = Edition();
        var first = StoryEngine.Start(book);
        var six = book.FindScene("watch-6")!;
        var seven = book.FindScene("watch-7")!;
        var original = six.Passage;
        var low = StoryEngine.Apply(book,first,"drain");
        var a = Update(six,low,null);
        var laterA = Update(seven,low,null);
        Check.That(a.Patches is [{ ClaimIndex:1, AppliedRevision:1 }] && a.Passage.Contains(Low) &&
            a.Passage.Contains(Tag) && a.Passage.Contains(Call) && a.Passage.Length > 2400,
            "The first choice must affect only the fuel claim five chapters ahead.");
        var taken = IncidentalActions.PickUp(book,low,IncidentalActions.ParsePickup("take the brass tag")!).State;
        Check.That(ChapterWeaving.Read(six,taken,a) == null, "Old text survived an item change.");
        var both = Update(six,taken,a);
        var laterBoth = Update(seven,taken,Reload(laterA));
        Check.That(both.Passage.Contains(Bare) && both.Passage.Contains(Low) &&
            ReferenceEquals(a.Patches[0],both.Patches[1]) && laterBoth.Patches[1].AppliedRevision == low.Revision,
            "The added item change must preserve the first patch across both warm and persisted updates.");
        var restored = StoryEngine.Apply(book,taken,"refill");
        var b = Update(six,restored,Reload(both));
        Check.That(b.Patches is [{ ClaimIndex:0, AppliedRevision:2 }] && b.Passage == original.Replace(Tag,Bare) &&
            both.Passage.Contains(Low) && six.Passage == original && ChapterWeaving.Read(six,restored,both) == null,
            "Reversing the earlier claim erased a later change or modified an earlier version.");

        var night = StoryEngine.Apply(book,taken,"late");
        var rebound = Update(six,night,Reload(both));
        var omitted = Update(seven,night,laterBoth);
        Check.That(rebound.Passage == $"{Dusk}\n\n{Bare}\n\n{Low}" &&
            rebound.Patches.Select(p => p.AppliedRevision).SequenceEqual([2,1]) &&
            omitted.Patches is [{ ClaimIndex:1 }] && omitted.Passage == $"{Dusk}\n\n{Low}" &&
            ChapterWeaving.Read(six,night,both) == null, "An alternate arrival failed to rebind or omit claims.");

        var replaced = IncidentalActions.TryPlace(book,book.Scenes[0],restored,"leave the brass tag on the shelf")!.Value.State;
        Check.That(ChapterWeaving.Update(six,replaced,b) == null && ChapterWeaving.Read(six,replaced,b) == null &&
            SceneContinuity.Passage(six,replaced) == original, "Restoring both conditions left a stale adjustment.");
        var arrival = restored;
        for (int step = 0; step < 5; step++) arrival = StoryEngine.Apply(book,arrival,"next");
        Check.That(arrival.SceneId == six.Id && ChapterWeaving.Read(six,arrival,Reload(b)) == SceneContinuity.Passage(six,arrival),
            "An unchanged dependency was lost when the reader reached the prepared chapter.");

        var changed = Edition("A different shed").FindScene(six.Id)!;
        var wrongRole = Edition(viewpoint:"observer").FindScene(six.Id)!;
        Check.That(ChapterWeaving.Read(changed,restored,b) == null && ChapterWeaving.Update(changed,restored,b) == null &&
            ChapterWeaving.Read(wrongRole,restored,b) == null && ChapterWeaving.Read(seven,restored,b) == null &&
            ChapterWeaving.Read(six,restored with { Id = Guid.NewGuid() },b) == null &&
            ChapterWeaving.Read(six,restored with { Edition = "2.0" },b) == null &&
            ChapterWeaving.Read(six,restored with { Branch = new(1,"Another course.") },b) == null &&
            ChapterWeaving.Read(six,restored,b with { Version = 2 }) == null &&
            ChapterWeaving.Read(six,restored,b with { Passage = "Untrusted prose." }) == null &&
            ChapterWeaving.Read(six,restored,b with { Patches = [b.Patches[0] with { Start = 0 }] }) == null &&
            ChapterWeaving.Update(six,restored,b with { Patches = [b.Patches[0],b.Patches[0]] }) == null &&
            ChapterWeaving.Read(six,restored,b with { ResultHash = "mismatch" }) == null,
            "A different source, role, reading, route or invalid patch supplied text.");
        return Task.CompletedTask;
    }
}
