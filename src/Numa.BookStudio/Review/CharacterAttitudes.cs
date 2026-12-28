using Numa.Core;

namespace Numa.BookStudio;

// A directed attitude belongs to its source profile. It is not a dated
// assessment. Sharing a chapter does not make the people witnesses.
internal sealed record CharacterAttitude(string FromId,string ToId,string From,string To,string Text,
    string? Reverse,int[] ParallelChapters,Scene[] Encounters,CastDisclosure? Disclosure)
{
    internal static CharacterAttitude[] Read(CastRelationshipReport? profiles,CastIdentityReview? identities,
        ThematicSite[] sites,CancellationToken token)
    {
        if (profiles?.Psychology==null || identities is not {Version:1}) return [];
        var actors=identities.People.GroupBy(a=>a.Name,StringComparer.Ordinal).Where(g=>g.Count()==1)
            .ToDictionary(g=>g.Key,g=>g.Single().ActorId,StringComparer.Ordinal);
        var names=identities.People.GroupBy(a=>a.ActorId,StringComparer.Ordinal).Where(g=>g.Count()==1)
            .ToDictionary(g=>g.Key,g=>g.Single().Name,StringComparer.Ordinal);
        var links=new Dictionary<(string From,string To),string>();
        foreach(var (name,aspects) in profiles.Psychology)
        {
            token.ThrowIfCancellationRequested();
            if (!actors.TryGetValue(name,out var id) || !names.ContainsKey(id)) continue;
            foreach (var note in aspects.Take(64))
                if (note is {Name:"attitudes",Target:{} other,Valid:true} && other!=id && names.ContainsKey(other))
                    links.TryAdd((id,other),note.Text);
        }
        var roles=new Dictionary<string,HashSet<int>>();
        var contacts=new Dictionary<(string,string),List<Scene>>();
        foreach(var site in sites)
        {
            token.ThrowIfCancellationRequested();
            var scene=site.Scene;
            if (site.Decisions==0 || identities.ActorFor(scene.ViewpointId,scene.Chapter) is not {} id) continue;
            if (!roles.TryGetValue(id,out var chapters)) roles[id]=chapters=[];
            chapters.Add(scene.Chapter);
            foreach(var person in scene.People)
            {
                if (identities.ActorFor(person.Id,scene.Chapter) is not {} actor || !links.ContainsKey((actor,id))) continue;
                if (!contacts.TryGetValue((actor,id),out var list)) contacts[(actor,id)]=list=[];
                if (list.Count==0 || list[^1]!=scene) list.Add(scene);
            }
        }
        var disclosure=identities.Disclosures.ToLookup(d=>(d.ObserverId,d.ActorId));
        return links.Select(p=>
        {
            var (from,to)=p.Key;
            var shared=roles.TryGetValue(from,out var a) && roles.TryGetValue(to,out var b)
                ? a.Intersect(b).Order().ToArray() : [];
            return new CharacterAttitude(from,to,names[from],names[to],p.Value,links.GetValueOrDefault((to,from)),
                shared,contacts.GetValueOrDefault(p.Key)?.ToArray() ?? [],disclosure[p.Key].FirstOrDefault());
        }).OrderBy(p=>p.From).ThenBy(p=>p.To).ToArray();
    }
}
