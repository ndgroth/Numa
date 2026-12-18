namespace Numa.Core;

public sealed record SceneSpeaker(string Id, string Name, string? Portrait = null);

public static class DialogueCast
{
    public static string? Portrait(Scene scene,Reading state,string characterId,string? original) =>
        !WorldRules.CanSense(scene,scene.ViewpointId,"sight") || CharacterReality.Masked(scene,state,characterId) ? null :
        scene.Media is null ? original : scene.Media.Image(scene,state,characterId,original);

    public static SpeakerCandidate[] Candidates(BookEdition book, Scene scene, IEnumerable<SceneSpeaker> cast) =>
        cast.Select(p => new SpeakerCandidate(p.Id, p.Name,
            scene.People.Find(a => a.Id == p.Id)?.Aliases ?? scene.CastProfiles?.GetValueOrDefault(p.Id)?.Aliases ??
            book.Characters.Find(c => c.Id == p.Id)?.Aliases ?? [])).ToArray();

    public static SceneSpeaker? Viewpoint(BookEdition book, Scene scene)
    {
        var profile = book.Characters.Find(c => c.Id == scene.ViewpointId);
        var name = string.IsNullOrWhiteSpace(scene.ViewpointName) ? profile?.Name : scene.ViewpointName;
        if (scene.ViewpointId == "source-narrator" || string.IsNullOrWhiteSpace(name)) return null;
        return new(scene.ViewpointId, name, scene.ViewpointPortrait ?? profile?.Portrait);
    }

    // A name or appearance specific to this scene takes precedence over a cast profile.
    // An attributed voice can belong to someone on the telephone, outside scene.People.
    public static IReadOnlyList<SceneSpeaker> For(BookEdition book, Scene scene, IReadOnlyList<SpokenSpan>? speech = null)
    {
        var people = new Dictionary<string, SceneSpeaker>(StringComparer.Ordinal);
        if (Viewpoint(book,scene) is { } actor) people.Add(actor.Id,actor);
        foreach (var p in scene.People)
            people.TryAdd(p.Id,new(p.Id,p.Name,p.Masked ? null : p.Portrait ?? book.Characters.Find(c=>c.Id==p.Id)?.Portrait));
        foreach (var p in scene.Speakers)
            if (speech?.Any(s => s.CharacterId == p.Id) == true &&
                (!scene.Canonical.People.Any(person=>person.Id==p.Id) || scene.People.Any(person=>person.Id==p.Id && !person.Masked)))
                people[p.Id] = p with { Portrait = p.Portrait ?? people.GetValueOrDefault(p.Id)?.Portrait ??
                    book.Characters.Find(c=>c.Id==p.Id)?.Portrait };
        foreach (var (person,action) in PovChoices.InSection(book,scene))
        {
            if (people.ContainsKey(person.Id) || scene.Canonical.People.Any(p=>p.Id==person.Id)) continue;
            var other = book.Scenes.Find(s => s.Id == action.To);
            if (other is not null && Viewpoint(book,other) is { } visible) people.TryAdd(visible.Id,visible);
        }
        return people.Values.ToArray();
    }
}
