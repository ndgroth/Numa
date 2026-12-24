namespace Numa.Core;

// A description the viewpoint actually encounters. The classification and
// unpublished portions of the source remain in the editorial workspace.
public sealed record CharacterDetail(string CharacterId, int Start, int Length);

internal static class CharacterProfiles
{
    internal static Reading Observe(Scene scene, Reading state)
    {
        if (scene.CharacterDetails is not { Count: > 0 } details) return state;
        var opening = SceneContinuity.Passage(scene,state);
        var seen = state.CharacterMemories.Where(m => m.CharacterId == scene.ViewpointId && m.Kind == "character-detail")
            .Select(m => (m.SubjectId,m.Item)).ToHashSet();
        List<CharacterMemory>? additions = null;
        foreach (var detail in details)
        {
            var cue = scene.Passage.Substring(detail.Start,detail.Length);
            if (!opening.Contains(cue,StringComparison.Ordinal) || !seen.Add((detail.CharacterId,cue))) continue;
            (additions ??= []).Add(new(scene.ViewpointId,detail.CharacterId,"character-detail",cue,scene.Id,state.Revision));
        }
        return additions is null ? state : state with { CharacterMemories = [..state.CharacterMemories, ..additions] };
    }

    internal static void Bind(BookEdition book)
    {
        var profiles = new Dictionary<string, StoryCharacter>(StringComparer.Ordinal);
        foreach (var profile in book.Characters)
            if (profile is null || string.IsNullOrWhiteSpace(profile.Id) || !profiles.TryAdd(profile.Id, profile))
                throw new BookValidationException("Character profiles need distinct IDs.");
        foreach (var scene in book.Scenes)
        {
            if (scene?.People is null) continue;
            ResponsePolicy.Validate(book,scene);
            scene.CastProfiles = profiles;
            scene.ManuscriptLanguage = book.NarrativeStyle?.Voice?.Language;
            for (var i = 0; i < scene.People.Count; i++)
            {
                var person = scene.People[i];
                if (person is null || !profiles.TryGetValue(person.Id, out var profile)) continue;
                scene.People[i] = new ScenePerson
                {
                    Id = person.Id, Name = string.IsNullOrWhiteSpace(person.Name) ? profile.Name : person.Name,
                    SubjectName = person.SubjectName, Aliases = (person.Aliases ?? []).Concat(profile.Aliases ?? []).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                    GuardedItems = person.GuardedItems, NoticesPickup = person.NoticesPickup, ObservesActions = person.ObservesActions, HearsSpeech = person.HearsSpeech,
                    CanConverse = person.CanConverse, SpeechCue = person.SpeechCue,
                    Portrait = person.Portrait, PickupSpeech = person.PickupSpeech,
                    PickupReaction = person.PickupReaction, LaterBehavior = person.LaterBehavior, Agency = person.Agency,
                    PickupBeliefKind = person.PickupBeliefKind, PickupTraitKind = person.PickupTraitKind,
                    PickupBeliefDescription = person.PickupBeliefDescription, PickupTraitDescription = person.PickupTraitDescription
                };
            }
        }
    }
}
