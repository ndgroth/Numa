using Numa.Core;

namespace Numa.BookStudio;

// Different route labels can refer to the same person in this chapter. Collapse only
// bindings established by the cast register. A shared spelling stays ambiguous otherwise.
internal sealed class DialogueIdentityIndex
{
    private readonly SpeakerCandidate[] profiles;
    private readonly Dictionary<string, CastRoleBinding> bindings;
    private readonly CastRoleBinding[] scoped;
    private readonly Dictionary<string, SpeechAttribution.SpeakerIndex> indexes = [];

    internal DialogueIdentityIndex(StudioDraft draft)
    {
        bindings = (draft.CastIdentities?.Roles ?? []).ToDictionary(r => r.RoleId);
        scoped = bindings.Values.Where(r => r.Status == "scoped").ToArray();
        profiles = draft.Cast.Where(c => c != null && c.Id != FullBookCompiler.BaselineId &&
            bindings.GetValueOrDefault(c.Id)?.Status != "quarantined")
            .Select(c => new SpeakerCandidate(c.Id, c.Name, c.Aliases)).ToArray();
    }

    internal SpeechAttribution.SpeakerIndex At(int chapter)
    {
        string? Actor(CastRoleBinding role) => role.ActorId ?? role.ByChapter?.GetValueOrDefault(chapter);
        var key = scoped.Length == 0 ? "" : string.Join('\n', scoped.Select(Actor));
        if (indexes.TryGetValue(key, out var existing)) return existing;
        var canonical = new Dictionary<string, string>();
        var literal = new HashSet<string>();
        var candidates = new List<SpeakerCandidate>();
        foreach (var profile in profiles.OrderByDescending(c => bindings.GetValueOrDefault(c.Id)?.Status == "bound"))
        {
            if (bindings.GetValueOrDefault(profile.Id) is not { } role) candidates.Add(profile);
            else if (Actor(role) is { } actor)
            {
                canonical.TryAdd(actor, profile.Id);
                candidates.Add(profile with { Id = canonical[actor] });
            }
            else
            {
                // A generated title such as "Captain Lane" cannot reserve "Lane" without
                // an identity binding. Keep genuine competing names in disambiguation.
                if (role.Status == "unmatched" && profile.Name.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                    is [var title, _] && SpeechAttribution.SpeakerIndex.IsTitle(title)) literal.Add(profile.Id);
                candidates.Add(profile);
            }
        }
        if (indexes.Count >= 16) indexes.Clear();
        return indexes[key] = new(candidates, literal);
    }
}
