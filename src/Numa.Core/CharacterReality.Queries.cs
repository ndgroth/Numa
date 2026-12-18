namespace Numa.Core;

public static partial class CharacterReality
{
    // Explain the route that actually established the conclusion. A disproved
    // route and an alternative the actor did not see stay outside this set.
    public static IReadOnlyList<string> EvidenceKeys(Scene scene,Reading state,string actor,string key)
    {
        if (scene.World?.Reality is not { } rules) return [];
        var conclusions=ResolveDeductions(rules,state,actor);
        var findings=ReasoningFindings(scene,state,actor).ToDictionary(f=>f.Key,StringComparer.Ordinal);
        var traversed=new HashSet<string>();
        var evidence=new List<string>();
        void Add(string id)
        {
            if (!traversed.Add(id)) return;
            if (findings.TryGetValue(id,out var item))
                foreach (var source in item.Sources) Add(source);
            else if (conclusions.TryGetValue(id,out var inference))
            {
                for (int i=0;i<rules.Impressions.Count;i++)
                    if ((inference.Evidence & (1UL<<i))!=0) Add(rules.Impressions[i].Key);
                for (int i=0;i<rules.Reports.Count;i++)
                    if ((inference.Evidence & (1UL<<(rules.Impressions.Count+i)))!=0) Add(rules.Reports[i].Key);
            }
            else if (SourceReceipt(scene,state,actor,id)!=null ||
                Latest(state,actor,id) is { State:"observed",Kind:"impression" } replacement &&
                rules.Impressions.Any(c=>c.ObserverId==actor && MeasurementReceipt(scene,state,actor,c.Key)==replacement))
                evidence.Add(id);
        }
        Add(key);
        return evidence.ToArray();
    }

    private sealed partial class Encounter
    {
        public void Calculate(string? revising=null)
        {
            var goals=(rules.Calculations ?? []).Select(c=>(Actor:c.ActorId,c.Key,Kind:"calculation"))
                .Concat((rules.Claims ?? []).SelectMany(c=>c.Assertions.Select(a=>(Actor:c.ActorId,a.Key,Kind:"assertion"))
                    .Append((Actor:c.ActorId,c.Key,Kind:"claim"))))
                .Concat((rules.Investigations ?? []).SelectMany(q=>q.Alternatives.Select(a=>
                    (Actor:q.ActorId,a.Key,Kind:"explanation")).Append((Actor:q.ActorId,q.Key,Kind:"investigation"))));
            foreach (var group in goals.GroupBy(g=>g.Actor).Where(g=>revising==null ? Present(g.Key) : g.Key==revising))
            {
                var computed=ReasoningFindings(scene,state,group.Key).ToDictionary(f=>f.Key);
                foreach (var goal in group)
                {
                    if (revising!=null && Latest(state,group.Key,goal.Key)?.SceneId!=scene.Id) continue;
                    if (computed.TryGetValue(goal.Key,out var value))
                        Update(Entry(group.Key,value.Key,value.Kind,value.State,value.Text) with
                        {
                            Number=value.Value,Unit=value.Unit,Expires=value.Expires,
                            Minimum=value.Minimum,Maximum=value.Maximum,Estimate=value.Estimate,Level=value.Score
                        });
                    else if (Latest(state,group.Key,goal.Key) is { State:not "unknown" })
                        Update(Entry(group.Key,goal.Key,goal.Kind,"unknown",null));
                }
            }
        }
    }

    public static (StoryAction Action,Reading State)? Query(BookEdition book,Reading state,string request)
    {
        if (book.FormatVersion<21 || state.BookId!=book.Id || state.Edition!=book.Edition ||
            request.Length is 0 or > 200 || request.Any(char.IsControl) ||
            book.FindScene(state.SceneId)?.At(state) is not { } scene ||
            !ReaderIntentions.Available(scene,state)) return null;
        var actor=scene.ViewpointId;
        string input=StoryEngine.MatchText(request);
        bool Asked(IReadOnlyList<string> words) => words.Any(q=>StoryEngine.MatchText(q)==input);
        string? Question(Scene site) => site.World?.Reality?.Calculations?
            .FirstOrDefault(c=>c.ActorId==actor && Asked(c.Queries))?.Key ??
            site.World?.Reality?.Claims?.FirstOrDefault(c=>c.ActorId==actor && Asked(c.Queries))?.Key;
        var context=scene;
        var key=Question(scene);
        string? answer=null;
        if (book.FormatVersion>=23)
        {
            answer=ClockAnswer(book,scene,state,request,out var clock);
            if (clock!=null) key=clock;
            if (key==null && answer==null) answer=InvestigationAnswer(book,scene,state,input,out key);
        }
        if (key==null && answer==null && book.FormatVersion>=22)
        {
            answer=OriginAnswer(scene,state,input);
            if (answer==null)
                foreach (var item in Recent(state,actor).Where(e=>e.SceneId!=scene.Id &&
                    e.Kind is "calculation" or "claim").DistinctBy(e=>(e.SceneId,e.Key)))
                {
                    if (book.FindScene(item.SceneId) is not { } site || Question(site)!=item.Key) continue;
                    context=site;
                    key=item.Key;
                    break;
                }
        }
        if (key==null && answer==null) return null;
        answer??=ReasoningFindings(context,state,actor).FirstOrDefault(f=>f.Key==key)?.Text;
        if (book.FormatVersion>=23 && answer==null && context==scene && key!=null)
            answer=MissingMeasurement(book,scene,state,key);
        bool french=StoryEnvironment.French(book) || ReaderIntentions.InFrench(request);
        if (answer==null || !PassageSafety.Allows(book,scene,state,answer))
            answer=french ? "Je n’ai pas encore assez d’éléments." : "There is not enough evidence yet.";
        var focus=book.FormatVersion>=22 && key!=null ? Latest(state,actor,key) : null;
        var action=new StoryAction
        {
            Id=CharacterRecall.ActionId,Label=french ? "Vérifier les indices" : "Check the evidence",
            ReviewFocus=focus?.Revision,
            ReviewKey=book.FormatVersion>=22 && key!=null ? focus?.Key ?? "" : null,
            Passage=answer,IsReaderControl=true
        };
        return (action,StoryEngine.ApplyResolved(book,state,action));
    }
}
