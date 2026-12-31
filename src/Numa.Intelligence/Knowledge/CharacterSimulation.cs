using Numa.Core;

namespace Numa.Intelligence;

// Private projections for a developer-authorized inspection of a single head.
// Dialogue gets only the bounded expression hint produced by Core.
internal sealed record CharacterPerspective(string Name,string Toward,CharacterConsciousness Mind);

internal static class CharacterSimulation
{
    internal static IReadOnlyList<CharacterPerspective> Inspect(BookEdition book,Reading state,CancellationToken token)
    {
        if (state.BookId!=book.Id || state.Edition!=book.Edition || state.Branch!=null ||
            state.Turns.Count!=state.Revision || book.FindScene(state.SceneId) is not { } source ||
            source.Interventions.Count!=0 || source.ViewpointId=="source-narrator") return [];
        var scene=source.At(state);
        var people=scene.People.Where(p=>SocialInteractions.Recognized(scene,state,p))
            .DistinctBy(p=>p.Id).Take(6);
        var result=new List<CharacterPerspective>();
        foreach (var person in people)
        {
            token.ThrowIfCancellationRequested();
            var actor=scene.ViewpointId;
            var name=scene.ViewpointName ?? "Viewpoint";
            if (ProfileTimeline.Consciousness(book,state,actor,person.Id) is { } own)
                result.Add(new(name,person.Name,own));
            if (ProfileTimeline.Consciousness(book,state,person.Id,actor) is { } other)
                result.Add(new(person.Name,name,other));
        }
        return result;
    }
}
