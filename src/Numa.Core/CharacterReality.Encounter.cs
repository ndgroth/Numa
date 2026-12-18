namespace Numa.Core;

public static partial class CharacterReality
{
    internal static int NextEncounter(Scene scene, Reading state, int limit)
    {
        if (scene.World?.Reality is not { Encounters.Count: > 0 } rules) return limit;
        var arrival = state.ExperienceHistory.FindLast(e => e.SceneId == scene.Id && e.Kind == "arrival");
        foreach (var movement in rules.Encounters)
        {
            if (movement.AfterMinutes is not int delay) continue;
            var previous = state.ExperienceHistory.FindLast(e => e.SceneId == scene.Id &&
                e.Kind == "encounter" && e.Key == movement.Key);
            if (previous != null && !movement.Repeat) continue;
            var due = (long)Math.Max(arrival?.Minute ?? 0, previous?.Minute ?? 0) + delay;
            if (due > state.Minute && due < limit) limit = (int)due;
        }
        return limit;
    }

    internal static Reading StageElapsed(Scene scene, Reading state)
    {
        if (scene.World?.Reality is not { Encounters.Count: > 0 } rules) return state;
        var next = state with { ExperienceHistory = [..state.ExperienceHistory] };
        new Encounter(scene.Canonical, next, rules, state.Turns[^1].ActionId).Stage();
        return next;
    }

    private sealed partial class Encounter
    {
        public void Stage()
        {
            if (rules.Encounters.Count==0) return;
            if (action==null)
            {
                state.ExperienceHistory.Add(Entry(scene.ViewpointId,scene.Id,"arrival","present",null));
                return;
            }
            var arrival = state.ExperienceHistory.FindLast(e=>e.SceneId==scene.Id && e.Kind=="arrival");
            foreach (var movement in rules.Encounters)
            {
                if (movement.ActionId!=null ? movement.ActionId!=action :
                    state.Minute-(arrival?.Minute ?? 0)<movement.AfterMinutes) continue;
                if (movement.Kind=="enter" ? Present(movement.ActorId) : !Present(movement.ActorId)) continue;
                var previous = state.ExperienceHistory.FindLast(e=>e.SceneId==scene.Id && e.Kind=="encounter" && e.Key==movement.Key);
                if (previous!=null && (!movement.Repeat || movement.AfterMinutes is int delay &&
                    state.Minute-previous.Minute<delay)) continue;
                var observed = WorldRules.CanSense(scene,scene.ViewpointId,movement.Sense);
                state.ExperienceHistory.Add(Entry(scene.ViewpointId,movement.Key,"encounter",movement.Kind,
                    observed ? movement.Description : null) with { SubjectId=movement.ActorId });
            }
        }

        public void Meet()
        {
            var active = scene.At(state);
            foreach (var group in rules.Groups)
            {
                // A vote needs common speech and enough members physically present.
                // Absent members keep the last outcome they heard.
                var members = group.Members.Where(Present).ToArray();
                if (members.Length<Math.Max(2,group.Quorum) || !CharacterDialogue.SharedLanguage(active,members)) continue;
                var support = members.Count(id=>Knowledge(id,group.SupportKey)?.State=="strong");
                var carried = support>=group.Quorum;
                foreach (var actor in members)
                    Update(Entry(actor,group.Key,"group",carried ? "agreed" : "divided",
                        group.Interest+" "+(carried ? group.Agreed : group.Divided)) with { Level=support });
            }
        }

        public Reading Report()
        {
            if (rules.Reports.Count==0 || action==null) return state;
            var active = scene.At(state);
            var consequences = new List<SocialChange>();
            foreach (var link in rules.Reports)
            {
                if (!Present(link.FromId) || !Present(link.ToId) ||
                    Knowledge(link.FromId,link.Key) is not { Shareable:true,SourceRevision: { } source } original ||
                    original.Hops>=4 || original.Revision>=state.Revision || state.Minute-original.Minute<link.Delay ||
                    !CharacterDialogue.CanConvey(active,link.FromId,link.ToId)) continue;
                var known = Knowledge(link.ToId,link.Key);
                // Reporting back cannot improve a report's credibility, overwrite a
                // direct observation or send the same claim round a cycle.
                if (known is { Kind:not "report" } || state.ExperienceHistory.Exists(e=>e.ActorId==link.ToId &&
                    e.Key==link.Key && e.SourceRevision==source)) continue;
                var trust = SocialDynamics.Attitude(state,link.ToId,link.FromId);
                int threshold = rules.Reasoning.FirstOrDefault(r=>r.ActorId==link.ToId)?.Caution ?? 0;
                var accuracy = KnowledgeHistory.Reliability(state,link.ToId,link.FromId,link.Key,
                    KnowledgeHistory.InCompany(active,state,link.ToId,link.FromId));
                bool believed = trust.Trust + trust.Reputation - trust.Suspicion + accuracy >= threshold;
                var reporter=original.OriginId==null ? null : active.People.Find(p=>p.Id==link.FromId)?.Name;
                var attribution=Attribution(state,original);
                if (attribution!=reporter && attribution!=null &&
                    !link.Report.Contains(attribution,StringComparison.OrdinalIgnoreCase)) attribution=null;
                bool repeated=original.OriginId!=null && state.ExperienceHistory.Exists(e=>e.ActorId==link.ToId &&
                    e.Kind=="report" && e.State=="reported" && e.OriginId==original.OriginId &&
                    e.Revision<=state.Revision && e.Minute<=state.Minute);
                Update(Entry(link.ToId,link.Key,"report",believed ? "reported" : "doubted",link.Report) with
                {
                    OriginId=original.OriginId,OriginLabel=attribution,ReportedBy=reporter,
                    SourceRevision=source,SubjectId=link.FromId,Hops=original.Hops+1,
                    Shareable=believed,Expires=original.Expires
                });
                if (link.AboutId is not { } target || !believed || repeated || link.Reputation==0) continue;
                var prior = consequences.FindLast(e=>e.ActorId==link.ToId && e.SubjectId==target)?.Attitude ??
                    SocialDynamics.Attitude(state,link.ToId,target);
                consequences.Add(new(state.Revision,scene.Id,link.Key,link.ToId,target,"reaction")
                {
                    Response="reputation", Attitude=prior with { Reputation=Math.Clamp(prior.Reputation+link.Reputation,-10,10) }
                });
            }
            return consequences.Count==0 ? state : state with { SocialHistory=[..state.SocialHistory,..consequences] };
        }
    }
}
