namespace Numa.Core;

public enum KnowledgeConfidence { Unknown, Established, Observed, Inferred, Reported, Believed, Disputed }

public sealed record SemanticRelation(string Subject,string Relation,string Object,KnowledgeConfidence Confidence,string Source,int Revision);

public sealed partial class SemanticGraph
{
    public IReadOnlyList<SemanticRelation> Relations { get; }
    internal SemanticGraph(IReadOnlyList<SemanticRelation> relations)=>Relations=relations;
    public KnowledgeConfidence Confidence(string subject,string relation)
    {
        var key=StoryEngine.NormalizeWords(subject);
        return Relations.FirstOrDefault(e=>StoryEngine.NormalizeWords(e.Subject)==key &&
            e.Relation.Equals(relation,StringComparison.OrdinalIgnoreCase))?.Confidence ?? KnowledgeConfidence.Unknown;
    }
}

public static partial class SemanticWorld
{
    public static SemanticGraph For(BookEdition book,Reading state,string? visiblePassage=null) =>
        Build(book, state, visiblePassage, includeReviewedAccounts: true);

    // The notebook already presents these accounts with dates and sources.
    // Keep the remaining connections without repeating or reviving testimony.
    internal static SemanticGraph NotebookConnections(BookEdition book, Reading state) =>
        Build(book, state, null, includeReviewedAccounts: false);

    private static SemanticGraph Build(BookEdition book, Reading state, string? visiblePassage, bool includeReviewedAccounts)
    {
        if(state.BookId!=book.Id || state.Edition!=book.Edition || book.FindScene(state.SceneId) is not { } current ||
            state.Branch!=null || ReadingWorld.Position(state)>=0 || state.Turns.LastOrDefault()?.ActionId=="reader-detour" ||
            current.ViewpointId=="source-narrator" || current.Id=="choose-viewpoint" || current.Interventions.Count!=0)
            return new([]);

        var scene=current.At(state);
        var viewer=scene.ViewpointId;
        var actor=string.IsNullOrWhiteSpace(scene.ViewpointName)?"Viewpoint":scene.ViewpointName;
        var baseline=SceneContinuity.Passage(scene,state);
        var records=new List<SemanticRelation>();
        var seen=new HashSet<(string,string,string)>();
        bool Permitted(string value)=>!CharacterReality.Concealed(scene,state,value,hideAbsent:false) &&
            PassageSafety.Allows(book,scene,state,value,visiblePassage:baseline);
        void Add(string subject,string relation,string value,KnowledgeConfidence confidence,string source,int revision)
        {
            if(records.Count>=96 || subject.Length is <1 or >100 || value.Length is <1 or >280 ||
                subject.Any(char.IsControl) || value.Any(char.IsControl))return;
            var key=(StoryEngine.NormalizeWords(subject),relation,StoryEngine.NormalizeWords(value));
            if(key.Item1.Length==0 || key.Item3.Length==0 || seen.Contains(key) || !Permitted(subject+" "+relation+" "+value))return;
            seen.Add(key);
            records.Add(new(subject,relation,value,confidence,source,revision));
        }

        void Read(Scene origin,string text,string source,int revision,StoryAction? choice=null)
        {
            if(text.Length==0 || choice==null && origin.Speech.Count>0 && text!=origin.Passage)return;
            foreach(var edge in choice==null ? Parse(origin,text) : Outcome(choice))
            {
                if(records.Count>=96)break;
                if(choice==null && origin.Speech.Any(s=>s.Start<edge.Start+edge.Length && s.Start+s.Length>edge.Start))continue;
                if(edge.Verb=="role" && !scene.People.Any(p=>p.Name==edge.Left && !p.Masked))continue;
                if(source=="passage" && visiblePassage!=null &&
                    !visiblePassage.Contains(text.Substring(edge.Start,edge.Length),StringComparison.Ordinal))continue;
                // Earlier physical locations and possessions can change. Only
                // stable vocabulary and explicitly disclosed links survive.
                if(source!="passage" && edge.Verb is not ("means" or "no longer means" or "term in" or "also called" or "routes" or
                    "destination" or "via" or "leads to" or "used for" or "requires" or "operates" or "opens" or "unlocks"))continue;
                if(source!="passage" && CharacterReality.Concealed(origin.At(state),state,edge.Left+" "+edge.Right))continue;
                if(edge.Verb is "in" or "on" or "under" or "inside" or "dans" or "sur" or "sous" &&
                    state.PersonalItems.Any(i=>StoryEngine.MatchText(i.Name)==StoryEngine.MatchText(edge.Left)))continue;
                Add(edge.Left,edge.Verb,edge.Right,edge.Verb=="no longer means" ? KnowledgeConfidence.Disputed :
                    KnowledgeConfidence.Inferred,source,revision);
            }
        }

        var displayed=visiblePassage ?? baseline;
        bool Displayed(string name)=>baseline.Contains(name,StringComparison.OrdinalIgnoreCase) &&
            displayed.Contains(name,StringComparison.OrdinalIgnoreCase);
        Read(scene,baseline,"passage",state.Revision);
        if(WorldRules.CanSense(scene,viewer,"sight"))
        {
            foreach(var person in scene.People.Where(p=>p.Id!=viewer && Displayed(p.Name)).Take(8))
                Add(person.Name,"at",scene.Location,KnowledgeConfidence.Observed,"encounter",state.Revision);
            foreach(var (name,where) in IncidentalActions.SurfaceObjects(scene,state).Take(8))
                Add(name,"on",where,KnowledgeConfidence.Observed,"visible surface",state.Revision);
        }
        foreach(var label in Situations.Visible(book,scene,state,limit:8))
            Add(actor,"knows",label,KnowledgeConfidence.Observed,"situation",state.Revision);
        foreach(var concept in ReadingConcepts.Visible(scene,state).Take(6))
            Add(concept.Label,"state",concept.Value,concept.Basis=="reviewed inference" ? KnowledgeConfidence.Inferred :
                KnowledgeConfidence.Observed,concept.Basis,state.Revision);
        foreach(var item in state.PersonalItems.Where(i=>!i.Consumed && i.HolderId==viewer &&
            (i.Container==null || scene.Capabilities?.CanUseStorage!=false)).Take(12))
        {
            Add(actor,"carries",item.Name,KnowledgeConfidence.Established,"inventory",state.Revision);
            if(item.Container!=null)Add(item.Name,"in",item.Container,KnowledgeConfidence.Established,"inventory",state.Revision);
        }
        foreach(var observation in WorldRules.Observations(scene,state).Take(4))
            Add(actor,"notices",observation,KnowledgeConfidence.Observed,"current perception",state.Revision);
        foreach(var detail in Embodiment.Visible(book,scene,state).Take(4))
            Add(actor,"physical state",detail,KnowledgeConfidence.Observed,"current condition",state.Revision);
        foreach(var growth in CharacterGrowth.Visible(book,scene,state).Take(4))
            Add(actor,"experience",growth,KnowledgeConfidence.Observed,"practice",state.Revision);
        foreach(var agreement in Negotiations.Visible(book,scene,state).Take(4))
            Add(actor,"agreement",agreement,KnowledgeConfidence.Observed,"conversation",state.Revision);

        // A visited location is not proof of what another actor saw there.
        // Cut passages, alternate openings, detours and changing claims cannot
        // be reconstructed from a bare scene ID.
        int contexts=0;
        var origins=new HashSet<string>(StringComparer.Ordinal){scene.Id};
        var choices=new HashSet<StoryAction>();
        foreach(var turn in state.Turns.TakeLast(256).Reverse())
        {
            if(records.Count>=64 || contexts>=24)break;
            if(turn.Revision>state.Revision || turn.ActionId=="reader-detour" ||
                book.FindScene(turn.FromSceneId) is not { } prior || prior.ViewpointId!=viewer ||
                prior.Interventions.Count!=0 || prior.Arrivals.Count!=0 || prior.Claims.Count!=0 ||
                prior.World?.Reality?.Identities.Count>0)continue;
            if(turn.Speech is not {Count:>0} && prior.Actions.Find(a=>a.Id==turn.ActionId && a.Account==null &&
                a.Speech.Count==0 && a.Passage==turn.Passage) is { } choice && choices.Add(choice) && Outcome(choice).Count>0)
            {
                contexts++;
                Read(prior,turn.Passage,"performed action",turn.Revision,choice);
            }
            if(contexts<24 && origins.Add(prior.Id) && Parse(prior,prior.Passage).Count>0)
            {
                contexts++;
                Read(prior,prior.Passage,"earlier passage",turn.Revision-1);
            }
        }

        foreach(var fact in FactVisibility.ForPrompt(book,scene,state).TakeLast(8))
            Add(actor,"knows",fact.Label,KnowledgeConfidence.Established,"current fact",state.Revision);
        foreach(var detail in state.CharacterMemories.TakeLast(96).Reverse()
            .Where(m=>m.CharacterId==viewer && m.Kind=="character-detail" && ReadingConcepts.Remembered(state,m)).Take(5))
        {
            var known=scene.People.FirstOrDefault(p=>p.Id==detail.SubjectId);
            if(known!=null && !known.Masked && Displayed(known.Name))
                Add(known.Name,"description",detail.Item,KnowledgeConfidence.Observed,"character detail",detail.Revision);
        }
        foreach(var principle in WorldLaws.Visible(book,scene,state).Take(4))
            Add(actor,"knows",principle,KnowledgeConfidence.Established,"world rule",state.Revision);
        foreach(var belief in IncidentalActions.BeliefsFor(scene,state).Take(6))
            Add(actor,"believes",belief,KnowledgeConfidence.Believed,"personal belief",state.Revision);

        // Only active observations visible under the existing viewpoint rules.
        // Status words must never expose the internal topic, motive or actor ID.
        var active=CharacterReality.Visible(book,scene,state).ToHashSet(StringComparer.Ordinal);
        foreach(var observation in state.ExperienceHistory.TakeLast(192).Reverse()
            .Where(e=>e.ActorId==viewer && e.Kind is "impression" or "deduction" or "report")
            .DistinctBy(e=>e.Key).Where(e=>e.Detail!=null && active.Contains(e.Detail)).Take(10))
        {
            var confidence=observation.Kind=="report" ? KnowledgeConfidence.Reported : observation.State switch
            {
                "observed"=>KnowledgeConfidence.Observed,
                "confirmed"=>KnowledgeConfidence.Inferred,
                "interpreted" or "tentative"=>KnowledgeConfidence.Believed,
                "refuted"=>KnowledgeConfidence.Disputed,
                _=>KnowledgeConfidence.Unknown
            };
            if(confidence!=KnowledgeConfidence.Unknown)
                Add(actor,observation.Kind,observation.Detail!,confidence,"experience",observation.Revision);
        }

        var accounts=state.CharacterMemories.TakeLast(128).Reverse().Where(m=>m.CharacterId==viewer &&
            m.Revision<=state.Revision && !m.Confidential && CharacterRecall.IsAccount(m) &&
            (!AccountReview.Covers(m) || includeReviewedAccounts && AccountReview.Visible(book,scene,state,m)) &&
            KnowledgeHistory.Current(state,m) && Permitted(m.Item)).Take(8).ToArray();
        foreach(var m in accounts)
        {
            // Different accounts of a public topic can coexist. Only receipt
            // types explicitly understood at the time qualify here.
            var confidence = CharacterRecall.AccountConfidence(m, accounts, state);
            if (confidence != KnowledgeConfidence.Unknown)
                Add(actor,"account",m.Item,confidence,"remembered account",m.Revision);
        }
        var withdrawn=records.Where(r=>r.Relation=="no longer means")
            .Select(r=>(StoryEngine.NormalizeWords(r.Subject),StoryEngine.NormalizeWords(r.Object),r.Revision)).ToArray();
        if(withdrawn.Length>0)records.RemoveAll(r=>r.Relation=="means" && withdrawn.Any(x=>x.Revision>=r.Revision &&
            x.Item1==StoryEngine.NormalizeWords(r.Subject) && x.Item2==StoryEngine.NormalizeWords(r.Object)));
        var disputed=records.Where(r=>r.Relation is "means" or "destination" or "via" or "routes")
            .GroupBy(r=>(StoryEngine.NormalizeWords(r.Subject),r.Relation))
            .Where(g=>g.DistinctBy(e=>StoryEngine.NormalizeWords(e.Object)).Skip(1).Any())
            .Select(g=>g.Key).ToHashSet();
        if(disputed.Count!=0)
            for(int i=0;i<records.Count;i++)
            {
                var e=records[i];
                if(disputed.Contains((StoryEngine.NormalizeWords(e.Subject),e.Relation)))
                    records[i]=e with {Confidence=KnowledgeConfidence.Disputed};
            }
        return new(records.AsReadOnly());
    }
}
