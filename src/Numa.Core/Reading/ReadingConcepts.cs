using System.Text.Json.Serialization;

namespace Numa.Core;

// A reading can acquire a vocabulary and transitions that did not exist in its
// package. No field in a proposed rule is executable code or an edition mutation.
public sealed record ConceptState(string Name, string? Holder = null)
{
    public IReadOnlyList<string> Blocked { get; init; } = [];
}
public sealed record ConceptStep(string From,string Action,string To,string Outcome,int Minutes=1)
{
    public string? RequiresConcept { get; init; }
    public string? RequiresState { get; init; }
    public string? RequiresTool { get; init; }
}
public sealed record ConceptRule(string Label,string Evidence,string Initial,IReadOnlyList<ConceptState> States,
    IReadOnlyList<ConceptStep> Steps)
{
    public string? Memory { get; init; }
}
public sealed record ConceptChange(int Revision,int Origin,string ActorId,string SceneId,string Value,string Basis,
    IReadOnlyList<string> KnownTo)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public ConceptRule? Rule { get; init; }
    // Bound by the engine from a committed use, never supplied by a provider.
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? SourceItemId { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public bool Discovered { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? ItemCircumstances { get; init; }
}
public sealed record ReadingCorrection(int Revision,string ActorId,string Kind,string Key,string Previous,string Replacement);
public sealed record ConceptCard(int Id,string Label,string Value,string Evidence,string Basis,IReadOnlyList<string> Alternatives);
internal sealed record ConceptEvent(int Origin,string Target,ConceptRule? NewRule=null,bool Correction=false);

public static partial class ReadingConcepts
{
    private static bool Text(string? text,int max) => !string.IsNullOrWhiteSpace(text) && text.Trim()==text &&
        text.Length<=max && !text.Any(char.IsControl);

    private static IEnumerable<(ConceptChange Start,ConceptChange Latest)> Current(Reading state,string? viewer=null)
    {
        if (state.Concepts.Count==0) yield break;
        var last=new Dictionary<int,ConceptChange>();
        for (var i=state.Concepts.Count-1;i>=0;i--)
        {
            var change=state.Concepts[i];
            if (viewer==null || change.KnownTo.Contains(viewer)) last.TryAdd(change.Origin,change);
            if (change.Rule!=null && last.TryGetValue(change.Origin,out var latest)) yield return (change,latest);
        }
    }

    public static IReadOnlyList<ConceptCard> Visible(Scene scene, Reading state) =>
        !ReaderIntentions.Available(scene,state) ? [] : Current(state,scene.ViewpointId).Select(c=>
            new ConceptCard(c.Start.Origin,c.Start.Rule!.Label,c.Latest.Value,
                c.Start.ActorId==scene.ViewpointId ? c.Start.Rule.Evidence : "",c.Latest.Basis,
                !c.Start.Discovered && c.Start.SourceItemId==null && c.Start.ActorId==scene.ViewpointId && c.Start.SceneId==scene.Id &&
                    state.Concepts.FindLast(x=>x.Origin==c.Start.Origin)==c.Latest
                    ? c.Start.Rule.States.Where(s=>s.Holder==Holder(c.Start.Rule,c.Latest.Value) && s.Name!=c.Latest.Value)
                        .Select(s=>s.Name).ToArray() : [])).Take(32).ToArray();

    public static IEnumerable<string> Context(Scene scene,Reading state) =>
        Visible(scene,state).Select(c=>$"{c.Label} — {c.Value} ({c.Basis})");

    private static string? Holder(ConceptRule rule,string value) => rule.States.Single(s=>s.Name==value).Holder;

    internal static bool Denied(Scene scene,Reading state,StoryAction action) =>
        state.Concepts.Count>0 && Current(state).Any(c=>c.Start.SceneId==scene.Id &&
            c.Latest.KnownTo.Contains(scene.ViewpointId) && c.Start.Rule!.States.Single(s=>s.Name==c.Latest.Value)
                .Blocked.Contains(action.Label));

    public static bool Remembered(Reading state,CharacterMemory memory)
    {
        if (memory.ConceptOrigin is not int origin) return true;
        var binding=state.Concepts.Find(c=>c.Origin==origin)?.Rule;
        return binding!=null && state.Concepts.FindLast(c=>c.Origin==origin) is { } latest &&
            Holder(binding,latest.Value)==memory.CharacterId;
    }

    private static bool Here(BookEdition book,Scene scene,ConceptChange start) =>
        start.SceneId==scene.Id || scene.PlaceId!=null && book.FindScene(start.SceneId)?.PlaceId==scene.PlaceId;

    public static bool NamesStep(BookEdition book,Reading state,Scene scene,string request) =>
        Current(state,scene.ViewpointId).Any(c=>Here(book,scene,c.Start) &&
            c.Start.Rule!.Steps.Any(s=>StoryEngine.MatchText(s.Action)==StoryEngine.MatchText(request)));

    private static bool Ready(Scene scene,Reading state,ConceptStep step) =>
        (step.RequiresTool==null || state.PersonalItems.Any(i=>i.HolderId==scene.ViewpointId && i.Name==step.RequiresTool &&
            !i.Consumed && i.Container==null && i.Placement==null)) &&
        (step.RequiresConcept==null || Current(state).Any(c=>c.Start.Rule!.Label==step.RequiresConcept &&
            c.Latest.Value==step.RequiresState && c.Latest.KnownTo.Contains(scene.ViewpointId)));

    internal static IEnumerable<StoryAction> Actions(BookEdition book,Scene scene,Reading state,List<StoryAction> available)
    {
        if (state.Concepts.Count==0 || !ReaderIntentions.Available(scene,state) ||
            ReaderIntentions.Freedom(state)==NarrativeFreedom.Faithful) yield break;
        var used=available.SelectMany(a=>a.Aliases.Append(a.Label).Append(a.Id)).Select(StoryEngine.MatchText).ToHashSet();
        foreach (var (start,current) in Current(state))
        {
            var rule=start.Rule!;
            if (!Here(book,scene,start) ||
                !current.KnownTo.Contains(scene.ViewpointId) ||
                (Holder(rule,current.Value) ?? start.ActorId)!=scene.ViewpointId ||
                (start.SourceItemId != null || start.Discovered) && !CanFollowItem(book, scene, state, start)) continue;
            foreach (var (index,step) in rule.Steps.Index())
            {
                if (step.From!=current.Value || !Ready(scene,state,step) || !MayReceive(book,scene,state,rule,step.To) ||
                    WorldLaws.NamesOperation(scene,step.Action) || PhysicalItems.NamesUse(book,scene,step.Action) ||
                    ReadingWorld.NamesInteraction(state,step.Action) ||
                    !used.Add(StoryEngine.MatchText(step.Action)) || StoryEngine.NamesPreparedAction(book,state,step.Action) ||
                    !PassageSafety.Allows(book,scene,state,step.Action) || !PassageSafety.Allows(book,scene,state,step.Outcome)) continue;
                yield return Action(start.Origin,index,step);
            }
        }
    }

    private static bool MayReceive(BookEdition book,Scene scene,Reading state,ConceptRule rule,string target)
    {
        if (Holder(rule,target) is not { } receiver || receiver==scene.ViewpointId) return true;
        if (!scene.People.Any(p=>p.Id==receiver) || CharacterReality.Masked(scene,state,receiver)) return false;
        var recipient=new Scene { Id=scene.Id,ViewpointId=receiver,People=scene.Canonical.People,
            CastProfiles=scene.CastProfiles }.At(state);
        return new[]{rule.Label,target,rule.Memory}.OfType<string>()
            .All(text=>PassageSafety.Allows(book,recipient,state,text,visiblePassage:""));
    }

    private static StoryAction Action(int id,int index,ConceptStep step,ConceptRule? rule=null) => new()
    {
        Id=$"concept.{id}.{index}", Label=step.Action, Passage=step.Outcome, Minutes=step.Minutes,
        Concept=new(id,step.To,rule)
    };

    // A proposed rule can operate on its own states only. It may suppress a
    // local choice but cannot unlock a prepared gate, transfer inventory or
    // introduce another participant. The first action is revalidated here.
    public static StoryAction Propose(BookEdition book,Reading state,ConceptRule rule,string visible) =>
        ValidateProposal(book, state, rule, visible, null);

    private static StoryAction ValidateProposal(BookEdition book, Reading state, ConceptRule rule, string visible,
        StoryAction? use)
    {
        var scene=book.FindScene(state.SceneId)!.At(state);
        var existing=StoryEngine.Available(book,state);
        if (use != null) use = VerifyItem(book, scene, state, existing, use, rule);
        bool IsSelectedMethod(ConceptStep step) => use != null && ReferenceEquals(step, rule.Steps[0]);
        bool Safe(string? s,int max) => Text(s,max) && PassageSafety.Allows(book,scene,state,s!,visiblePassage:visible);
        bool ValidName(string? actor) => actor==null || actor==scene.ViewpointId ||
            scene.People.Any(p=>p.Id==actor && !CharacterReality.Masked(scene,state,actor));
        if (state.BookId!=book.Id || state.Edition!=book.Edition || !ReaderIntentions.Available(scene,state) ||
            ReaderIntentions.Freedom(state)!=NarrativeFreedom.Free || state.Concepts.Count(c=>c.Rule!=null)>=64 ||
            !Safe(rule.Label,80) || !Safe(rule.Evidence,240) || rule.Evidence.Length<6 ||
            !visible.Contains(rule.Evidence,StringComparison.Ordinal) ||
            Current(state).Any(c=>StoryEngine.MatchText(c.Start.Rule!.Label)==StoryEngine.MatchText(rule.Label)) ||
            book.Situations.Any(s=>StoryEngine.MatchText(s.Label)==StoryEngine.MatchText(rule.Label)) ||
            rule.States is not { Count:>=2 and <=8 } || rule.States.Any(s=>s==null || !Safe(s.Name,100) || !ValidName(s.Holder) ||
                s.Blocked is not { Count:<=6 } || s.Blocked.Any(label=>!scene.Actions.Any(a=>a.Label==label && a.To==null))) ||
            rule.States.DistinctBy(s=>StoryEngine.MatchText(s.Name)).Count()!=rule.States.Count ||
            !rule.States.Any(s=>s.Name==rule.Initial && (s.Holder==null || s.Holder==scene.ViewpointId)) ||
            rule.Memory!=null && (!Safe(rule.Memory,240) || rule.States.Any(s=>s.Holder==null) ||
                state.CharacterMemories.Count(m=>m.CharacterId==scene.ViewpointId && m.Item==rule.Memory &&
                    m.ConceptOrigin==null && Remembered(state,m))!=1) ||
            rule.Steps is not { Count:>=1 and <=12 } || rule.Steps.Any(s=>s==null || s.Minutes is <0 or >1440 ||
                !Safe(s.Action,140) || !Safe(s.Outcome,700) || s.From==s.To ||
                !rule.States.Any(node=>node.Name==s.From) || !rule.States.Any(node=>node.Name==s.To) ||
                !IsSelectedMethod(s) && (StoryEngine.MatchAction(existing,s.Action)!=null || PhysicalItems.NamesUse(book,scene,s.Action)) ||
                StoryEngine.NamesPreparedAction(book,state,s.Action) || WorldLaws.NamesOperation(scene,s.Action) ||
                ReaderIntentions.IsControl(s.Action) ||
                NamesStep(book,state,scene,s.Action) || ReadingWorld.NamesInteraction(state,s.Action) ||
                new[]{"track:","study:","correct:"}.Any(prefix=>s.Action.StartsWith(prefix,StringComparison.OrdinalIgnoreCase)) ||
                (s.RequiresConcept==null)!=(s.RequiresState==null) ||
                s.RequiresConcept!=null && !Current(state,scene.ViewpointId).Any(c=>c.Start.Rule!.Label==s.RequiresConcept &&
                    c.Start.Rule.States.Any(x=>x.Name==s.RequiresState)) ||
                s.RequiresTool!=null && !state.PersonalItems.Any(i=>i.Name==s.RequiresTool && i.HolderId==scene.ViewpointId)) ||
            rule.Steps.DistinctBy(s=>(s.From,StoryEngine.MatchText(s.Action))).Count()!=rule.Steps.Count ||
            rule.Steps[0].From!=rule.Initial || !Ready(scene,state,rule.Steps[0]) ||
            !MayReceive(book,scene,state,rule,rule.Steps[0].To))
            throw new InvalidOperationException("This proposed interaction lacks sufficient evidence or a valid transition.");
        var known=new HashSet<string>{rule.Initial};
        for (int i=0;i<rule.States.Count;i++)
            foreach (var step in rule.Steps.Where(s=>known.Contains(s.From))) known.Add(step.To);
        if (known.Count!=rule.States.Count) throw new InvalidOperationException("The proposal contains unreachable states.");
        return use == null ? Action(state.Revision+1,0,rule.Steps[0],rule) :
            ItemTransition(use, state.Revision + 1, rule.Steps[0], rule);
    }

    // An unsolicited observation can make a choice available, never take it.
    // The existing committed turn owns the inference. No new turn or time passes.
    public static Reading ObserveRule(BookEdition book,Reading state,StoryAction proposal,string visible) =>
        ObserveRule(book, state, proposal, visible, null);

    internal static Reading ObserveRule(BookEdition book, Reading state, StoryAction proposal, string visible,
        ActionDiscovery.Target? discovery)
    {
        if(proposal.Concept?.NewRule is not { } rule || rule.Memory!=null ||
            state.Revision<=0 || state.Concepts.Any(c=>c.Origin==state.Revision) ||
            rule.States.Any(s=>s.Holder!=null || s.Blocked.Count!=0)) return state;
        var scene=book.FindScene(state.SceneId)!.At(state);
        var verified=Propose(book,state,rule,visible);
        if(verified.Id!=proposal.Id || verified.Label!=proposal.Label)return state;
        if (discovery != null && !SupportsDiscovery(book,scene,state,rule,discovery.ItemId)) return state;
        var change=new ConceptChange(state.Revision,state.Revision,scene.ViewpointId,scene.Id,
            rule.Initial,"reviewed inference",[scene.ViewpointId])
        {
            Rule = rule, SourceItemId = discovery?.ItemId, Discovered = discovery != null,
            ItemCircumstances = discovery == null ? null : Circumstances(book, scene, state)
        };
        return state with {Concepts=[..state.Concepts,change]};
    }

    public static Reading Commit(BookEdition book,Reading state,StoryAction candidate,string visible)
    {
        if (candidate.Concept?.NewRule is not { } rule) throw new InvalidOperationException("No reviewed rule is available.");
        var verified=Propose(book,state,rule,visible);
        if (verified.Id!=candidate.Id) throw new InvalidOperationException("This request has expired.");
        return StoryEngine.ApplyResolved(book,state,verified);
    }

    internal static Reading Record(BookEdition book, Scene scene, Reading before, Reading state, StoryAction action)
    {
        if (action.Concept is not { } update) return state;
        var rule=update.NewRule ?? state.Concepts.First(c=>c.Origin==update.Origin).Rule!;
        var owner=Holder(rule,update.Target);
        var audience=new[]{scene.ViewpointId,owner}.OfType<string>().Distinct().ToArray();
        var change=new ConceptChange(state.Revision,update.Origin,scene.ViewpointId,scene.Id,update.Target,
            update.Correction ? "reader correction" : update.NewRule!=null ? "reviewed inference" : "experienced",audience)
            {
                Rule = update.NewRule, SourceItemId = update.NewRule != null ? action.SourceUse?.ItemId : null,
                ItemCircumstances = update.NewRule != null && action.SourceUse != null
                    ? Circumstances(book, scene, before) : null
            };
        var memories=state.CharacterMemories;
        if (rule.Memory!=null && owner!=null)
        {
            if (update.NewRule!=null)
            {
                var index=memories.FindIndex(m=>m.CharacterId==scene.ViewpointId && m.Item==rule.Memory && m.ConceptOrigin==null);
                if (index<0) throw new InvalidOperationException("The selected memory is no longer available.");
                memories=[..memories];
                memories[index]=memories[index] with { ConceptOrigin=update.Origin };
            }
            if (!memories.Any(m=>m.ConceptOrigin==update.Origin && m.CharacterId==owner))
                memories=[..memories,new CharacterMemory(owner,scene.ViewpointId,"observed-detail",rule.Memory,scene.Id,state.Revision)
                    { ConceptOrigin=update.Origin }];
        }
        return state with { Concepts=[..state.Concepts,change],CharacterMemories=memories };
    }
}
