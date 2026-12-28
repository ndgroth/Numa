using Numa.Core;

namespace Numa.BookStudio;

// A joint appearance is an editorial lead only. Even a playable decision
// there is no proof that an observer saw it or a specific response occurred.
internal sealed record RelationshipOpportunity(CastRelationship Period,Scene Scene)
{
    internal static IEnumerable<RelationshipOpportunity> Find(BookEdition book,CastIdentityReview identities,
        CastRelationshipReport report,CancellationToken token=default)
    {
        foreach (var scene in book.Scenes)
        {
            token.ThrowIfCancellationRequested();
            if (scene.Ending || scene.Chapter<1 || identities.ActorFor(scene.ViewpointId,scene.Chapter) is not {} subject ||
                !scene.Actions.Any(RouteReview.IsSceneChoice)) continue;
            foreach (var person in scene.People)
            {
                if (identities.ActorFor(person.Id,scene.Chapter) is not {} actor || actor==subject ||
                    report.RelationshipAt(actor,subject,scene.Chapter) is not {} record) continue;
                yield return new(record,scene);
            }
        }
    }
}
