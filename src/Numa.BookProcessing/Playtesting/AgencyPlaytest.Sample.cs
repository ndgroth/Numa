using Numa.Core;

namespace Numa.BookStudio;

// Separate from the original onward comparison. A changed destination or
// visible condition does not prove that one route earned another action.
public sealed record AgencyCoverage(int Version,int CandidateScenes,int CandidateViewpoints,int Selected,
    int ComparedViewpoints,int VerifiedViewpoints,int Verified,int Suggested,int Cosmetic,int Observed,
    int Separated,int Limited,int Rejected,int Unavailable,int Unreached)
{
    public int Compared => Verified+Cosmetic+Observed+Separated+Limited;
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public InterventionCoverage? Interventions { get; init; }
}

// Counts can overlap. They measure observed differences on paired readings,
// never a model's estimate of the importance of a decision.
public sealed record InterventionCoverage(int Version,int Compared,int Personal,int Interpersonal,int Narrative,int Structural);

internal sealed partial class AgencyPlaytest
{
    // Use visits from the ordinary edition playtest. Sampling a route before
    // it has been played must not silently turn authored options into evidence.
    internal sealed class Sample
    {
        private const int PairLimit = 24;
        private sealed record Site(Scene Scene,StoryAction[] Actions,int Priority);
        private readonly BookEdition book;
        private readonly int scenes,viewpoints;
        private readonly Dictionary<string,Site> selected;
        private readonly Dictionary<string,AgencyTrial> tested = new(StringComparer.Ordinal);
        private readonly Dictionary<string,Effects> effects = new(StringComparer.Ordinal);

        internal Sample(BookEdition book,IReadOnlySet<string> required,CancellationToken token)
        {
            this.book = book;
            var choices = new List<Site>();
            foreach (var scene in book.Scenes)
            {
                token.ThrowIfCancellationRequested();
                if (scene.Ending || scene.ViewpointId == FullBookCompiler.BaselineId || PovChoices.IsPicker(book,scene))
                    continue;
                int Interest(StoryAction action) => action.Add.Any(required.Contains) ? 2 :
                    action.EmotionalEffect != null || action.SituationChanges.Count != 0 || action.Handoff != null ? 1 : 0;
                var actions = scene.Actions.Where(a => Decision(a) && !ReadingControls.AtIntervention(scene,a.Id) &&
                        (a.To == null || book.FindScene(a.To) is {} next && SameRoute(scene,next)))
                    .OrderByDescending(Interest).DistinctBy(a => a.Label.Trim(),StringComparer.OrdinalIgnoreCase).Take(16).ToArray();
                if (actions.Length >= 2) choices.Add(new(scene,actions,Interest(actions[0])));
            }
            scenes = choices.Count;
            var roles = choices.GroupBy(c => c.Scene.ViewpointId).ToArray();
            viewpoints = roles.Length;
            selected = roles.SelectMany(g => g.OrderByDescending(c => c.Priority).Take(2)
                    .Select((site,index) => (Site:site,Index:index)))
                .OrderBy(pair => pair.Index).ThenByDescending(pair => pair.Site.Priority)
                .Take(PairLimit).ToDictionary(pair => pair.Site.Scene.Id,pair => pair.Site,StringComparer.Ordinal);
        }

        internal void Observe(Scene scene,Reading before,IReadOnlyList<StoryAction> allowed,CancellationToken token)
        {
            if (!selected.TryGetValue(scene.Id,out var site) ||
                tested.TryGetValue(scene.Id,out var previous) && previous.Status != "unavailable") return;
            token.ThrowIfCancellationRequested();
            var eligible = site.Actions.Where(a => allowed.Any(b => b.Id == a.Id && b.Label == a.Label)).ToArray();
            if (eligible.Length < 2)
            {
                tested[scene.Id] = new("unavailable");
                return;
            }
            // Some local actions share their label with an unpublished
            // completion flag. Do not let an unsafe or ambiguous label
            // displace two usable choices on the same visit.
            var usable = eligible.Where(a => PassageSafety.Allows(book,scene,before,a.Label) &&
                StoryEngine.MatchAction(allowed,a.Label) == a.Id).ToArray();
            if (usable.Length < 2)
            {
                tested[scene.Id] = new("rejected");
                return;
            }
            var first = usable[0];
            var second = usable.Skip(1).FirstOrDefault(a => a.To == first.To || a.To == null || first.To == null)
                ?? usable[1];
            var trial=Compare(book,before,first.Id,second.Id,token,observe:(left,right)=>
            {
                var impact=ObserveEffects(book,scene,left,right);
                if (impact!=default && impact==ObserveEffects(book,scene,EditionPlaytest.Restore(left),EditionPlaytest.Restore(right)))
                    effects[scene.Id]=impact;
            });
            tested[scene.Id]=trial.Status=="cosmetic" && effects.ContainsKey(scene.Id) ? trial with { Status="observed" } : trial;
        }

        internal AgencyCoverage? Report()
        {
            if (selected.Count == 0) return null;
            int Count(string status) => tested.Values.Count(t => t.Status == status);
            int Roles(Func<AgencyTrial,bool> include) => tested.Where(t => include(t.Value))
                .Select(t => selected[t.Key].Scene.ViewpointId).Distinct(StringComparer.Ordinal).Count();
            var report=new AgencyCoverage(1,scenes,viewpoints,selected.Count,Roles(t => t.Status is not ("unavailable" or "rejected")),
                Roles(t => t.Verified),Count("verified"),tested.Values.Count(t => t.Verified && t.Suggested),
                Count("cosmetic"),Count("observed"),Count("separated"),Count("limited"),Count("rejected"),
                Count("unavailable"),selected.Count-tested.Count);
            var compared=effects.Where(pair=>tested[pair.Key].Status is "verified" or "cosmetic" or "observed" or
                "separated" or "limited").Select(pair=>pair.Value).ToArray();
            return report with { Interventions=new(1,report.Compared,compared.Count(c=>c.Personal),
                compared.Count(c=>c.Interpersonal),report.Verified,compared.Count(c=>c.Structural)) };
        }
    }

    internal readonly record struct Effects(bool Personal,bool Interpersonal,bool Structural);

    internal static Effects ObserveEffects(BookEdition book,Scene origin,Reading left,Reading right)
    {
        if (book.FindScene(left.SceneId) is not {} a || book.FindScene(right.SceneId) is not {} b ||
            !SameRoute(origin,a) || !SameRoute(origin,b)) return default;
        if (a.Id!=b.Id) return new(false,false,a.Ending && b.Ending &&
            StoryEngine.MatchText(a.Passage)!=StoryEngine.MatchText(b.Passage));
        // Compare only information available to this viewpoint in a shared
        // situation. Private progress markers and reordered facts do not count.
        var first=Visible(left);
        var second=Visible(right);
        return new(!first.Personal.SequenceEqual(second.Personal),!first.Social.SequenceEqual(second.Social),false);

        (string[] Personal,string[] Social) Visible(Reading state)
        {
            var scene=a.At(state);
            var facts=FactVisibility.ForPrompt(book,scene,state).ToArray();
            var personal=facts.Where(f=>f.Kind is "item" or "knowledge" or "clue").Select(f=>f.Label)
                .Concat(SceneObservation.VisibleInventory(scene,state))
                .Concat(CharacterReality.Visible(book,scene,state));
            var social=facts.Where(f=>f.Relationship is {} r && !CharacterReality.Masked(scene,state,r.To)).Select(f=>f.Label)
                .Concat(SocialDynamics.Visible(book,scene,state))
                .Concat(EmotionalContinuity.ObservableBehavior(book,scene,state));
            string[] Labels(IEnumerable<string> lines)=>lines.Where(line=>PassageSafety.Allows(book,scene,state,line))
                .Order(StringComparer.Ordinal).ToArray();
            return (Labels(personal),Labels(social));
        }
    }
}
