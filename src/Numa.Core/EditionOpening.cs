namespace Numa.Core;

internal sealed class EditionOpening
{
    private readonly string bookId;
    private readonly BookEdition book;
    private readonly string edition;
    private readonly Dictionary<string, Scene> scenes;
    private readonly StartPoint defaultStart;
    private readonly Dictionary<string, StartPoint> scenarios;

    internal EditionOpening(BookEdition book)
    {
        this.book=book;
        bookId = book.Id;
        edition = book.Edition;
        scenes = book.Scenes.ToDictionary(s => s.Id, StringComparer.Ordinal);
        scenarios = book.Scenarios.ToDictionary(s => s.Id,
            s => new StartPoint(s.Id, s.Scene, s.StartMinute, s.InitialFacts.Order(StringComparer.Ordinal).ToArray()),
            StringComparer.Ordinal);
        var first = book.Scenarios.Find(s => s.Scene == book.StartScene);
        defaultStart = first is null ? new(null, book.StartScene, 0, []) : scenarios[first.Id];
    }

    internal Reading Start(string? scenarioId, Func<Reading, Reading>? restore = null)
    {
        var start = scenarioId is null ? defaultStart : scenarios.GetValueOrDefault(scenarioId)
            ?? throw new InvalidOperationException($"Unknown scenario '{scenarioId}' for '{bookId}'.");
        var scene = scenes[start.Scene];
        var reading = new Reading
        {
            Id = Guid.NewGuid(), BookId = bookId, Edition = edition, SceneId = start.Scene,
            ScenarioId = start.Id, Minute = start.Minute, Facts = [.. start.Facts]
        };
        if (restore != null) reading = restore(reading);
        reading = Situations.Start(book,scene,reading,book.Scenarios.Find(s => s.Id == start.Id));
        reading = SceneContinuity.Enter(book,scene,StoryEvents.Advance(book,scene,scene,reading,starting:true));
        reading = CharacterGrowth.Observe(scene,scene,reading);
        reading = OpportunityWindows.Advance(book, scene, reading, reading, null);
        return SocialDynamics.Advance(book,scene,CharacterReality.Advance(scene,reading));
    }

    private sealed record StartPoint(string? Id, string Scene, int Minute, string[] Facts);
}
