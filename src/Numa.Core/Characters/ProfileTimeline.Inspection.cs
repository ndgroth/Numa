namespace Numa.Core;

public sealed record ProfileEffect(string ActorId, string? TargetId, string Trait, int Revision,
    string Event, int? WithoutEvents, int? Current);

public static partial class ProfileTimeline
{
    // Compare the same moment on the same route, with identical edits.
    // A raw additive signal would overstate capped, faded or reset effects.
    public static IReadOnlyList<ProfileEffect> RecentEffects(BookEdition book, Reading state)
    {
        if (state.BookId != book.Id || state.Edition != book.Edition ||
            book.FindScene(state.SceneId) is not { } here) return [];
        var history = Experiences(book, state, here);
        var effects = new List<ProfileEffect>();
        foreach (var (key, last) in history.Changes
            .Where(pair => history.Current(pair.Key))
            .Select(pair => (pair.Key, Last: pair.Value.MaxBy(c => c.Revision)!))
            .OrderByDescending(entry => entry.Last.Revision)
            .ThenBy(entry => entry.Key.Trait, StringComparer.Ordinal).Take(12))
        {
            var (source, curve) = Project(book, here, history, key);
            var basis = Evaluate(source, here.Chapter, history.Elapsed);
            var current = Rating(curve!.At(Position(here.Chapter, history.Elapsed)));
            if (basis == current) continue;
            effects.Add(new(key.Actor, key.Target, key.Trait, last.Revision, last.Reason, basis, current));
        }
        return effects;
    }
}
