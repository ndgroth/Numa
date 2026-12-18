namespace Numa.Core;

// A format 1 package without a policy inherits a small set of legacy permissions.
// Make these explicit on upgrade without granting other scenes the same objects.
public sealed record LegacyUpgrade(IncidentalPolicy Policy, IReadOnlyDictionary<string,string> SceneEnvironments)
{
    public static LegacyUpgrade? For(BookEdition book)
    {
        if (book.IncidentalPolicy != null) return null;
        var policy = new IncidentalPolicy
        {
            ProtectedTerms = [..LegacyIncidentalPolicy.ProtectedTerms],
            CommonObjects = [..LegacyIncidentalPolicy.CommonObjects]
        };
        var environments = new Dictionary<string,string>(StringComparer.Ordinal);
        foreach (var scene in book.Scenes)
        {
            if (scene.Ending || !book.AllowIncidentalItems && !scene.AllowIncidentalItems) continue;
            var objects = policy.CommonObjects.Where(name => LegacyIncidentalPolicy.FitsEnvironment(scene,name)).ToList();
            if (objects.Count == 0) continue;
            var setting = policy.Environments.Find(e => e.Objects.SequenceEqual(objects));
            if (setting == null)
            {
                setting = new() { Id = $"legacy-{policy.Environments.Count + 1}", Objects = objects };
                policy.Environments.Add(setting);
            }
            environments.Add(scene.Id,setting.Id);
        }
        return new(policy,environments);
    }
}
