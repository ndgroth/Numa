namespace Numa.BookStudio;

internal static partial class LiterarySpecialists
{
    private sealed record Contact(string Id,string Name);
    private sealed partial class Participants
    {
        private readonly StudioDraft draft;
        private readonly Dictionary<string,CastProfile> cast;
        private readonly Dictionary<string,CastProfile> names;
        private readonly ParticipationImport people;
        private readonly ILookup<(string,int),AdaptedScene> sites;

        internal Participants(StudioDraft draft,ImportedBook source)
        {
            this.draft=draft;
            cast=draft.Cast.Where(c=>c.Id!=FullBookCompiler.BaselineId).ToDictionary(c=>c.Id);
            names=ManuscriptCast.UniqueNames(cast.Values);
            people=new(draft,source);
            sites=draft.Scenes.Where(s=>s!=null).ToLookup(s=>(s.Viewpoint,s.Order));
        }

        internal AdaptedScene At(string actor,int order) => sites[(actor,order)].Single();

        internal IEnumerable<Contact> Common(string actor,LiteraryDirection.RouteMoment first,
            LiteraryDirection.RouteMoment last)
        {
            var here=At(actor,last.Order);
            if (here.Participants==null || here.Present==null) yield break;
            foreach (var person in here.Participants.Where(p=>p is {CanConverse:true}).Take(20))
            {
                var id=person.PersonId;
                if (id==null || !here.Present.Contains(id) ||
                    !cast.TryGetValue(id,out var profile) || !people.DistinctPeople(first.Chapter,actor,id) ||
                    !people.DistinctPeople(last.Chapter,actor,id) ||
                    draft.CastIdentities?.ActorFor(id,first.Chapter)!=draft.CastIdentities?.ActorFor(id,last.Chapter))
                    continue;
                var name=profile.Aliases.Prepend(profile.Name).FirstOrDefault(n=>StudioSource.Short(n,120) &&
                    Named(first.Evidence.Quote,n) && Named(last.Evidence.Quote,n) &&
                    names.GetValueOrDefault(StudioSource.Key(n))?.Id==id &&
                    people.Speakers.At(first.Chapter).Identify(n)==id && people.Speakers.At(last.Chapter).Identify(n)==id);
                if (name!=null) yield return new(id,name);
            }
        }
    }

    private sealed record Focus(string Area,string Viewpoint,string Name,Contact? Other,
        LiteraryDirection.RouteMoment Earlier,LiteraryDirection.RouteMoment Later,
        IReadOnlyList<string> First,IReadOnlyList<string> Last,bool SourceOnly=false,ThemePair? Pair=null);

    private static bool Exchange(LiteraryDirection.RouteMoment moment,string phrase,string actor,string other)
    {
        // A selected fragment can start within a quotation. Check names
        // against the enclosing text so reported actions stay reported.
        var text=moment.Evidence.Quote;
        int start=text.IndexOf(phrase,StringComparison.Ordinal);
        if (start<0) return false;
        var narration=SceneEvidenceIndex.Narration(text,0,text.Length).Substring(start,phrase.Length);
        return Named(narration,actor) && Named(narration,other);
    }

    // Reserve room for both ends of a recurring encounter. Visiting only
    // the first few conversations can miss a returning partner.
    private static LiteraryDirection.RouteMoment[] Sample(Participants people,string role,
        LiteraryDirection.RouteMoment[] moments)
    {
        var conversations=moments.SelectMany(m=>people.At(role,m.Order).Participants
                .Where(p=>p is {CanConverse:true}).Take(20).Select(p=>(p.PersonId,Moment:m)))
            .GroupBy(p=>p.PersonId).Where(g=>g.Count()>1)
            .OrderByDescending(g=>g.Any(p=>p.Moment.Order<moments[^1].Order &&
                SpecialistPlay.CanAnswer(people.At(role,p.Moment.Order),p.PersonId)))
            .ThenByDescending(g=>g.Count()).Take(4)
            .SelectMany(g=>new[]{g.First().Moment,g.Last().Moment,
                g.LastOrDefault(p=>p.Moment.Order<moments[^1].Order).Moment ?? g.Last().Moment});
        return StudioSource.Sample(moments,8).Concat(conversations)
            .Concat(moments.Where(m=>people.At(role,m.Order).Participants.Any(p=>p is {CanConverse:true})))
            .DistinctBy(m=>m.Order).Take(20).OrderBy(m=>m.Order).ToArray();
    }

    private static Focus[] Select(StudioDraft draft,ImportedBook source,CancellationToken token)
    {
        var people=new Participants(draft,source);
        var candidates=new List<(Focus Focus,int Rank)>();
        var index=new SceneEvidenceIndex(source);
        var scenes=LiteraryDirection.RouteEvidence(draft,source,index,null,token);
        var visits=scenes.GroupBy(m=>m.Actor).Where(g=>g.Count()>1)
            .OrderByDescending(g=>g.Count()).ThenBy(g=>g.Key,StringComparer.Ordinal).Take(256);
        var gaps=(draft.Direction?.Targets??[]).Select(t=>(t.ActorId,t.EarlierOrder,t.Order)).ToHashSet();
        var issues=(draft.Literary?.Observations??[]).Where(o=>o.Basis=="source")
            .ToLookup(o=>o.Evidence.ParagraphId,o=>o.Kind);
        var challenges=LiteraryDirection.ChallengedScenes(draft,source);
        foreach (var route in visits)
        {
            token.ThrowIfCancellationRequested();
            var moments=route.Select(p=>p.Moment).OrderBy(m=>m.Order).ToArray();
            var sample=Sample(people,route.Key,moments);
            var options=sample.ToDictionary(m=>m.Order,m=>PassageIndex.Phrases(m.Evidence.Quote));
            var choices=sample.ToDictionary(m=>m.Order,m=>
            {
                var scene=people.At(route.Key,m.Order);
                return scene.Choices.Count(c=>ConsequenceEditing.Eligible(scene,c))>=2;
            });
            var local=new List<(Focus Focus,int Rank)>();
            for (int i=0;i<sample.Length-1;i++)
            for (int j=i+1;j<sample.Length;j++)
            {
                var a=sample[i];
                var b=sample[j];
                if (LiteraryDirection.CommonLabel(a,b) is not {} name ||
                    options[a.Order].Count==0 || options[b.Order].Count==0) continue;
                var left=people.At(route.Key,a.Order);
                var right=people.At(route.Key,b.Order);
                var contact=people.Common(route.Key,a,b)
                    .OrderByDescending(c=>SpecialistPlay.CanAnswer(right,c.Id)).FirstOrDefault(c=>
                    options[a.Order].Any(s=>Exchange(a,s,name,c.Name)) &&
                    options[b.Order].Any(s=>Exchange(b,s,name,c.Name)));
                // A short reverse route may span a larger fraction of its
                // story while ending at the very encounter under review.
                // Prefer a listener and a subsequent scene for the replay.
                bool playable=contact!=null && b.Order<moments[^1].Order && SpecialistPlay.CanAnswer(right,contact.Id);
                int breadth=(j-i)*4/(sample.Length-1);
                int priority=gaps.Contains((route.Key,a.Order,b.Order)) ? 2 : 0;
                var cues=issues[a.Evidence.ParagraphId].Concat(issues[b.Evidence.ParagraphId]).ToHashSet();
                bool challenged=challenges.Contains((route.Key,a.Order)) || challenges.Contains((route.Key,b.Order));
                bool place=AlternativeHistories.SameSite(left,right);
                var key=StudioSource.Key(name);
                int shared=a.Key.Split(' ').Intersect(b.Key.Split(' ')).Count(w=>w.Length>=5 &&
                    !key.Contains(w,StringComparison.Ordinal));
                foreach (var (area,_) in Areas)
                {
                    if (area=="relationships" && contact==null) continue;
                    if (area=="psychology" && (!options[a.Order].Any(s=>Named(s,name)) ||
                        !options[b.Order].Any(s=>Named(s,name)))) continue;
                    int rank=priority+breadth+(area switch
                    {
                        "psychology"=>(right.Choices.Count>1 ? 3 : 0)+(cues.Overlaps(["belief","motive"]) ? 6 : 0),
                        "relationships"=>(playable ? 8 : 0)+(contact!=null && left.Present.Contains(contact.Id) ? 5 : 0),
                        "structure"=>(i==0 && j==sample.Length-1 ? 5 : 0)+(cues.Contains("revelation") ? 4 : 0),
                        "world"=>(place?5:0)+(left.Details.Count+right.Details.Count>0 ? 2 : 0),
                        "literary"=>Math.Min(6,shared*2)+(cues.Contains("clue") ? 3 : 0),
                        "causality"=>(cues.Overlaps(["choice","promise","consequence"]) ? 7 : 0)+Math.Min(3,shared),
                        "continuity"=>(challenged ? 12 : 0)+(cues.Overlaps(["belief","constraint"]) ? 5 : 0),
                        _=>(choices[a.Order] ? 12 : 0)+(playable ? 4 : 0)+(cues.Contains("choice") ? 4 : 0)
                    });
                    local.Add((new(area,route.Key,name,area=="relationships" ? contact : null,a,b,
                        options[a.Order],options[b.Order]),rank));
                }
            }
            candidates.AddRange(local.GroupBy(c=>c.Focus.Area).SelectMany(g=>g.OrderByDescending(c=>c.Rank).Take(8)));
        }
        SourceCandidates(draft,source,index,people,candidates,token);
        var result=new List<Focus>();
        var used=new HashSet<(string,string)>();
        var subjects=new HashSet<string>();
        bool compact=source.Chapters.Count<8 && draft.Literary?.Characters<30_000 && draft.Cast.Count<=5 &&
            draft.Literary?.WholeBook?.Hierarchy?.Depth is not ("advanced" or "comprehensive");
        foreach (var (area,_) in Areas)
        {
            token.ThrowIfCancellationRequested();
            if (compact && result.Count>=4) break;
            var selected=candidates.Where(c=>c.Focus.Area==area)
                .OrderByDescending(c=>c.Rank-(used.Contains((c.Focus.Earlier.Key,c.Focus.Later.Key)) ? 6 : 0)
                    -(subjects.Contains(c.Focus.Viewpoint) ? 2 : 0)).FirstOrDefault().Focus;
            if (selected==null) continue;
            used.Add((selected.Earlier.Key,selected.Later.Key));
            subjects.Add(selected.Viewpoint);
            result.Add(selected);
        }
        return result.ToArray();
    }
}
