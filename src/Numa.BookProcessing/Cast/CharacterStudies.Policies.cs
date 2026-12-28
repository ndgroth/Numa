using Numa.Core;

namespace Numa.BookStudio;

internal static partial class CharacterStudies
{
    // Only the response tendency crosses the publication boundary. A change to
    // scene evidence, an absent speaker or competing aims restores the default.
    internal static IReadOnlyList<ResponsePolicy>? Policies(AdaptedScene scene, IReadOnlyDictionary<string,CastProfile> cast)
    {
        if (scene.Viewpoint == FullBookCompiler.BaselineId || scene.Participants.Count == 0) return null;
        var available = scene.Participants.Where(p => p.CanConverse && p.PersonId != scene.Viewpoint &&
            scene.Present.Contains(p.PersonId)).Select(p => p.PersonId).ToHashSet(StringComparer.Ordinal);
        List<ResponsePolicy>? policies = null;
        foreach (var actor in available.Order(StringComparer.Ordinal))
        {
            if (cast[actor].Study is not { Version:>=PolicyVersion and <=CausalVersion } study) continue;
            var local = UsableFindings(study).Where(f => f.Aim != null && f.Toward != null &&
                f.Basis is "source" or "inference" && f.Earlier == null && f.Chapter == scene.Chapter &&
                (f.Toward == scene.Viewpoint || available.Contains(f.Toward)) &&
                scene.Evidence.Any(e => e.ParagraphId == f.Evidence.ParagraphId &&
                    e.Quote.Contains(f.Evidence.Quote,StringComparison.Ordinal)));
            foreach (var directed in local.GroupBy(f => f.Toward!))
            {
                if (directed.Select(f => f.Aim).Distinct().Take(2).ToArray() is not [string aim]) continue;
                (policies ??= []).Add(new(actor,directed.Key,aim));
                if (policies.Count == 16) return policies;
            }
        }
        return policies;
    }
}
