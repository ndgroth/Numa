namespace Numa.Core;

internal static partial class BookValidator
{
    private static void ValidateProgress(BookEdition book, IReadOnlyDictionary<string, StoryArc> arcs)
    {
        var all = book.Scenes.SelectMany(s => s.Actions).Concat(book.Rules.Select(r => r.Action)).ToArray();
        var stages = arcs.Values.SelectMany(a => a.Beats.Select(b => (a.Id,b.Id)))
            .Concat(all.SelectMany(a => a.ArcChanges).Select(p => (p.ArcId,p.Stage))).ToHashSet();
        var cast = book.Scenes.Select(s => s.ViewpointId).Concat(book.Scenes.SelectMany(s => s.People.Select(p => p.Id)))
            .Concat(book.Characters.Select(c => c.Id)).ToHashSet(StringComparer.Ordinal);
        var objects = book.Scenes.SelectMany(s => s.InitialPlacements.Select(p => p.Id).Concat(s.Possessions.Select(p => p.Id)))
            .ToHashSet(StringComparer.Ordinal);
        var eventEffects = StoryReachability.DynamicFacts(book);
        if(book.Rules.Any(r=>r.Action.Pursuit!=null))
            throw new BookValidationException("A pursuit outcome needs a specific viewpoint and scene.");
        var topics=book.Scenes.Where(s=>s.Interventions.Count==0 && s.ViewpointId!="source-narrator" && s.Id!="choose-viewpoint")
            .SelectMany(s=>s.Actions.Where(a=>a.Topic!=null && a.Pursuit==null).Select(a=>(s.ViewpointId,s.Id,a.Topic)))
            .ToLookup(x=>(x.ViewpointId,x.Topic));
        bool Valid(ArcRequirement r) => stages.Contains((r.ArcId,r.Stage));
        foreach (var scene in book.Scenes)
        {
            var local = scene.Actions.Concat(book.Rules.Where(r => r.AppliesTo(scene)).Select(r => r.Action)).ToArray();
            var scheduleGates = scene.ScheduleDependentActions();
            bool WorldGate(string id) => scheduleGates?.Contains(id) == true ||
                scene.World is { } world && (world.Development?.Any(t=>t.Gates(id)) == true ||
                world.Opportunities?.Any(o => o.Controls(id)) == true ||
                world.Contexts?.Any(c => c.ActionId == id) == true ||
                world.Reality?.Gates.Any(g=>g.ActionId==id)==true || world.Narrative?.Any(g=>g.ActionId==id)==true ||
                world.Body?.Demands.Any(d=>d.ActionId==id)==true ||
                world.Social?.Requirements.Any(r=>r.ActionId == id) == true ||
                world.Social?.Profiles.Any(p=>p.Communication!=null) == true &&
                    local.Any(a=>a.Id==id && (a.Speech.Count>0 || a.Account!=null)) ||
                world.Laws?.Any(l=>l.Governs.Contains(id)) == true ||
                world.Requirements.Any(r=>r.ActionId==id) ||
                world.Routes.Any(r=>r.ActionId==id && (r.RequiresFact!=null || r.BlockedBy.Count>0)));
            var needsBackup = scene.Actions.Any(a=>WorldGate(a.Id));
            bool Present(string id) => id == scene.ViewpointId || scene.People.Any(p => p.Id == id);
            foreach (var action in local)
            {
                if(action.Pursuit is { } pursuit)
                {
                    if(book.FormatVersion<12 || scene.Interventions.Count>0 || scene.Id=="choose-viewpoint" ||
                        scene.ViewpointId=="source-narrator" || action.To==null || action.To==scene.Id ||
                        string.IsNullOrWhiteSpace(pursuit.Topic) || pursuit.DistinctActions is <2 or >16 ||
                        pursuit.DistinctScenes<1 || pursuit.DistinctScenes>pursuit.DistinctActions ||
                        topics[(scene.ViewpointId,pursuit.Topic)].Count()<pursuit.DistinctActions ||
                        topics[(scene.ViewpointId,pursuit.Topic)].DistinctBy(x=>x.Id).Count()<pursuit.DistinctScenes)
                        throw new BookValidationException($"'{action.Id}' needs a supported pursuit with distinct choices by this viewpoint.");
                    needsBackup=true;
                }
                if (action.Topic is { } topic && (string.IsNullOrWhiteSpace(topic) || topic.Length > 120 || topic.Any(char.IsControl)) ||
                    action.Object is { } item && (!objects.Contains(item.ItemId) || item.Access is not ("visible" or "carried") ||
                        item.MinimumValue < 0) ||
                    action.ArcRequires.Count > 8 || action.ArcRequires.Any(r => !Valid(r)))
                    throw new BookValidationException($"'{action.Id}' has an invalid topic, object or arc prerequisite.");
                if (action.Account is { } account && (!Present(account.SpeakerId) || account.HeardBy.Count > 16 ||
                    account.Language is { } language && (book.FormatVersion < 6 ||
                        !scene.CanEverSpeak(account.SpeakerId,language)) ||
                    account.HeardBy.Any(id => !Present(id)) || string.IsNullOrWhiteSpace(account.Topic) || account.Topic.Length > 80 ||
                    string.IsNullOrWhiteSpace(account.Text) || account.Text.Length > 600 ||
                    account.Basis is not ("observed" or "inferred" or "mistaken" or "correction" or "cover")))
                    throw new BookValidationException($"'{action.Id}' has an invalid character account.");
                if (action.BeliefRequires is { } belief && (belief.CharacterId != scene.ViewpointId ||
                    string.IsNullOrWhiteSpace(belief.Topic) || string.IsNullOrWhiteSpace(belief.Text)))
                    throw new BookValidationException($"'{action.Id}' must gate an action on the viewpoint's own belief.");
                if (action.ArcChanges.Count > 8 || action.ArcChanges.Select(p => p.ArcId).Distinct().Count() != action.ArcChanges.Count ||
                    action.ArcChanges.Any(p => !arcs.ContainsKey(p.ArcId) || string.IsNullOrWhiteSpace(p.Stage) || p.Stage.Length > 100 ||
                        p.Status is not ("progress" or "setback" or "resolved" or "abandoned") ||
                        p.ReaderLabel?.Length > 300 || p.KnownTo.Any(id => !cast.Contains(id) || !Present(id)) ||
                        p.DependsOn.Count > 8 || p.DependsOn.Any(r => !Valid(r))))
                    throw new BookValidationException($"'{action.Id}' contains an invalid arc change.");
                if (action.Hearing?.Lines is {Count:>0} || action.Inspection != null || book.FormatVersion >= 20 && action.Timing?.Activity != null ||
                    action.Carrier != null || action.Team != null || action.TeamRequires != null || action.KnowledgeRequires != null ||
                    action.AfterInterior != null || action.AfterReaction != null || action.ExchangeRequires!=null || action.CapabilityRule!=null ||
                    action.PerspectiveRequires != null || action.Participation != null || action.ParticipationRequires != null ||
                    EvidenceHistory.Gated(action) || Correspondence.Gated(action) || action.Object is not null || action.BeliefRequires is not null || action.ArcRequires.Count > 0 || action.NeedsSituation ||
                    action.Requires.Concat(action.Forbids).Any(eventEffects.Contains)) needsBackup = true;
            }
            bool Unconditional(StoryAction action) => action.Pursuit==null && !WorldGate(action.Id) && action.Requires.Count == 0 && action.Forbids.Count == 0 &&
                action.Hearing?.Lines is not {Count:>0} && action.Held is null && action.Exchange is null && action.Handoff is null && action.Inspection == null &&
                (book.FormatVersion < 20 || action.Timing?.Activity == null) &&
                action.Carrier == null && action.Team == null && action.TeamRequires == null && action.KnowledgeRequires == null &&
                action.AfterInterior == null && action.AfterReaction == null && action.ExchangeRequires==null && action.CapabilityRule==null &&
                action.PerspectiveRequires == null && action.Participation == null && action.ParticipationRequires == null &&
                !EvidenceHistory.Gated(action) && !Correspondence.Gated(action) && action.BeliefRequires is null && action.ArcRequires.Count == 0 && !action.NeedsSituation;
            // The state-space check handles ordinary facts. Dynamic conditions also need a safe
            // route under every inventory or viewpoint projection.
            if (needsBackup && !scene.Actions.Any(a => a.Object is null && Unconditional(a)) &&
                !scene.Actions.Any(a => a.Object is { } item && Unconditional(a) && scene.Actions.Any(other =>
                    other.Object == item with { Missing = !item.Missing } && Unconditional(other))))
                throw new BookValidationException($"'{scene.Id}' needs a route when its dynamic prerequisites fail.");
        }
    }
}
