using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class SemanticFoleyChecks
{
    private sealed class Edition : ISoundEdition
    {
        public string Digest => new('a',64);
        public BookEdition Book { get; init; } = new()
        {
            Id = "regatta", Edition = "1.0", Scenes = [new()
            {
                Id = "dock", Chapter = 1, Passage = "Eve opened the door. She opened the door again.",
                PassageSounds = [new(4,15,"door"), new(25,15,"door")]
            }]
        };
    }

    private sealed class Fixture : IFoleyPreparationStore, IFoleySemanticSearch, ISoundRenderer
    {
        public bool Configured => false;
        public Task<byte[]> PrepareAsync(string prompt, SoundFormat format, CancellationToken token, bool automatic = false)
            => throw new InvalidOperationException("No generation during matching.");
        public Task<int> AppendAsync(ISoundEdition edition,IReadOnlyList<SoundPerformance> additions,CancellationToken token)
            => throw new InvalidOperationException("A preview cannot save placements.");
        public List<SoundClip> Clips { get; } = [];
        public int Calls { get; private set; }
        public Task<FoleyInventory> InventoryAsync(ISoundEdition edition,CancellationToken token) =>
            Task.FromResult(new FoleyInventory(Clips, [], new HashSet<(string,string)>(), false));
        public Task<IReadOnlyDictionary<string,IReadOnlyList<FoleyMatch>>> SearchAsync(
            IReadOnlyList<string> descriptions, CancellationToken token)
        {
            Calls++;
            Check.That(descriptions is ["door opening"], "query deduplication and passage privacy");
            return Task.FromResult<IReadOnlyDictionary<string,IReadOnlyList<FoleyMatch>>>(
                new Dictionary<string,IReadOnlyList<FoleyMatch>>
                {
                    [descriptions[0]] = [new(Id('c'),1), new(Id('d'),.99), new(Id('e'),.95), new(Id('b'),.8)]
                });
        }
    }

    private static string Id(char c) => new(c,64);
    internal static async Task RunAsync()
    {
        await FoleyGapReviewChecks.RunAsync();
        static SoundClip Clip(char id,string title) => new(Id(id),title,2,false,"library",true,DateTime.UnixEpoch);
        var fixture = new Fixture();
        fixture.Clips.AddRange([Clip('a',"Door opening softly"), Clip('b',"Door opening quietly"),
            Clip('c',"Microwave door opening"), Clip('d',"Door opening") with { Approved = false },
            Clip('e',"Door opening") with { Loop = true }]);
        var need = new FoleyNeed("dock","door:4","door","door opening",2,false);
        var requests = new[] { need, need with { Key = "door:25" } };
        var edition = new Edition();
        var catalogue = new SoundCatalogue(fixture, null!);
        var fallback = await new FoleyPreparation(fixture,catalogue).PlanAsync(edition,requests,0,default);
        var planner = new FoleyPreparation(fixture,catalogue,fixture);
        var plan = await planner.PlanAsync(edition,requests,0,default);
        Check.That(fallback.Additions.First().Parts[0].RecordingId == Id('a') && plan.SemanticMatches == 2 &&
            plan.Additions.All(e=>e.Parts.Single().RecordingId==Id('b')) && fixture.Calls == 1,
            "semantic selection after source, approval, context and format validation");
        fixture.Clips.RemoveAt(1);
        var refreshed = await planner.PlanAsync(edition,requests,0,default);
        Check.That(refreshed.SemanticMatches == 0 && refreshed.Additions.Count == 2 &&
            refreshed.Additions.All(e => e.Parts.Single().RecordingId == Id('a')) && fixture.Calls == 2,
            "stale vector hits cannot override a catalogue change");
        var blocked = new FoleyLibraryIndex([Clip('f',"heavy bell impact"),Clip('a',"cloth gear velcro"),
            Clip('b',"footsteps mud steps"),Clip('c',"footsteps reverb step")]);
        foreach (var (source,description) in new[] { ("fabric","soft fabric rustle"), ("bell","single bell chime"),
            ("footsteps","footsteps") })
            Check.That(blocked.Choose(need with { Source = source, Description = description }) is null,
                "generic cues cannot reuse a recording with unsupported audible details");
        await CheckContactPlacementAsync();
        Console.WriteLine("Passed semantic Foley selection, exclusions, stale tags, offline fallback and query privacy.");
    }

    private static async Task CheckContactPlacementAsync()
    {
        var fixture = new Fixture();
        fixture.Clips.AddRange([
            new(Id('a'), "Single heel tap on wood.", 1, false, "local", true, DateTime.UnixEpoch),
            new(Id('b'), "Single soft door knock.", 1, false, "local", true, DateTime.UnixEpoch),
            new(Id('c'), "Three rapid heel taps on wood.", 1, false, "local", true, DateTime.UnixEpoch)
        ]);
        var edition = new Edition { Book = new BookEdition
        {
            Id = "regatta", Edition = "1.0", Scenes = [new()
            {
                Id = "dock", Chapter = 1,
                Passage = "A distant heel tapped three times quickly on wood. Nearby, Jo knocked softly twice on the door."
            }]
        } };
        var requests = SoundDirector.ImportNeeds(edition.Book, default);
        var planned = await new FoleyPreparation(fixture, new SoundCatalogue(fixture, null!))
            .PlanAsync(edition, requests, 0, default);
        Check.That(planned.Additions.ToArray() is [{ Parts: var taps }, { Parts: var knocks }] &&
            taps.Length == 3 && knocks.Length == 2 && taps.All(p => p.RecordingId == Id('a') && p.Material == "wood") &&
            knocks.All(p => p.RecordingId == Id('b')) && taps[0].Distance > knocks[0].Distance &&
            taps[0].AtMs == 0 && taps[1].AtMs < knocks[1].AtMs && taps[2].AtMs == 2 * taps[1].AtMs,
            "preparation schedules the requested number of isolated contacts at each source's distance and pace");
    }
}
