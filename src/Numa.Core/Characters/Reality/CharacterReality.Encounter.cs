using System.Numerics;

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
            if (rules.Groups.Count == 0) return;
            var active = scene.At(state);
            foreach (var group in rules.Groups)
            {
                var members = group.Members.Where(Present).ToArray();
                int minimum = Math.Max(2,group.Quorum);
                if (members.Length < minimum) continue;
                var support = CouncilSupport(active,group,members,minimum);
                for (int i=0; i<members.Length; i++)
                {
                    // Someone who could not participate keeps the last result they heard.
                    if (support[i] < 0) continue;
                    bool carried = support[i] >= group.Quorum;
                    Update(Entry(members[i],group.Key,"group",carried ? "agreed" : "divided",
                        group.Interest+" "+(carried ? group.Agreed : group.Divided)) with { Level=support[i] });
                }
            }
        }

        private int[] CouncilSupport(Scene active,GroupRule group,string[] members,int minimum)
        {
            // Each language defines a possible meeting. Bilingual members cannot
            // pool votes from separate conversations or count twice in one.
            var meetings = members.SelectMany((actor,i) => CharacterDialogue.CouncilLanguages(active,actor)
                    .Select(language => (language,seat:1<<i)))
                .GroupBy(m => m.language,StringComparer.OrdinalIgnoreCase)
                .Select(g => g.Aggregate(0,(mask,m) => mask | m.seat))
                .Where(mask => BitOperations.PopCount((uint)mask) >= minimum).Distinct().ToArray();
            var heard = Enumerable.Repeat(-1,members.Length).ToArray();
            if (meetings.Length == 0) return heard;

            var inFavour = members.Select(id => Knowledge(id,group.SupportKey)?.State == "strong").ToArray();
            var inaudible = new int[members.Length];
            var conflicts = new int[members.Length];
            bool Hears(string actor,string other) => Attention.Full(active,state,other,actor,null,
                group.Interest,null,null,state.Revision,[],namedListener:true);
            for (int i=0; i<members.Length; i++)
                for (int j=0; j<i; j++)
                {
                    string a=members[i], b=members[j];
                    if (active.World?.Social?.Attention != null && (!Hears(a,b) || !Hears(b,a)))
                    {
                        inaudible[i] |= 1<<j;
                        inaudible[j] |= 1<<i;
                    }
                    else if (inFavour[i] && inFavour[j] &&
                        (!Negotiations.Willing(state,a,b) || !Negotiations.Willing(state,b,a)))
                    {
                        conflicts[i] |= 1<<j;
                        conflicts[j] |= 1<<i;
                    }
                }

            // Author validation limits a council to twelve seats. Score each set
            // once, either omitting its first supporter or including that person
            // and excluding incompatible co-sponsors. A dissenter can still hear.
            var scores = new int[1<<members.Length];
            for (int mask=1; mask<scores.Length; mask++)
            {
                int i = BitOperations.TrailingZeroCount((uint)mask);
                int rest = mask & (mask-1);
                if ((inaudible[i] & rest) != 0 || scores[rest] < 0) scores[mask] = -1;
                else scores[mask] = inFavour[i]
                    ? Math.Max(scores[rest], 1+scores[rest & ~conflicts[i]])
                    : scores[rest];
            }
            foreach (int meeting in meetings)
                for (int mask=meeting; mask!=0; mask=(mask-1)&meeting)
                {
                    if (scores[mask] < 0 || BitOperations.PopCount((uint)mask) < minimum) continue;
                    for (int i=0; i<members.Length; i++)
                        if ((mask & (1<<i)) != 0) heard[i] = Math.Max(heard[i],scores[mask]);
                    // No smaller meeting can have more compatible supporters.
                    if (mask==meeting) break;
                }
            return heard;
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
                    Minute=state.Minute, Response="reputation",
                    Attitude=prior with { Reputation=Math.Clamp(prior.Reputation+link.Reputation,-10,10) }
                });
            }
            return consequences.Count==0 ? state : state with { SocialHistory=[..state.SocialHistory,..consequences] };
        }
    }
}
