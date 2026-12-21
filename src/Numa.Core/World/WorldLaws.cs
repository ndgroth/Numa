using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Numa.Core;

// Principles are local to the observer and the instant represented by the scene.
// The principle is public. The target IDs, prerequisites and results stay server-side.
public sealed record WorldLaw(string Key, string Principle)
{
    public IReadOnlyList<string> Governs { get; init; } = [];
    public string? RequiresTool { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? RequiresFunction { get; init; }
    public string? RequiresSense { get; init; }
    public string? RequiresSkill { get; init; }
    public string? RequiresFact { get; init; }
    public SituationRequirement? RequiresSituation { get; init; }
    public string? BlockedBy { get; init; }
    public LawOperation? Operation { get; init; }
    public LawAdjustment? Adjustment { get; init; }

    internal bool HasTool(BookEdition book, Scene scene, Reading state) =>
        (RequiresFunction == null || PhysicalItems.Tools(book, scene, state, RequiresFunction).Any()) &&
        (RequiresTool == null || state.PersonalItems.Any(i => i.SourceId==RequiresTool && i.HolderId==scene.ViewpointId &&
            i.Container==null && i.Placement==null && !i.Consumed));

    internal bool Permits(BookEdition book, Scene scene, Reading state) =>
        (RequiresSense == null || WorldRules.CanSense(scene,scene.ViewpointId,RequiresSense)) &&
        HasTool(book, scene, state) &&
        (RequiresSkill == null || WorldLaws.Skilled(scene,state,RequiresSkill)) &&
        (RequiresFact == null || state.Facts.Contains(RequiresFact)) &&
        (RequiresSituation == null || Situations.Meets(state,RequiresSituation,scene.ViewpointId)) &&
        (BlockedBy == null || !WorldRules.Active(state,BlockedBy));
}

// The manuscript defines the permitted change, not an exhaustive set of methods.
// Command is optional. A method discovered during play must still use this operation.
public sealed record LawOperation(IReadOnlyList<string> Targets, string Condition, string Passage)
{
    public string? Command { get; init; }
    public string? From { get; init; }
    public int Minutes { get; init; } = 1;
    public LawTrial? Trial { get; init; }
}

public sealed record LawAdjustment(string SituationId,decimal Delta,string Passage,int Minutes=1,string? Command=null)
{
    internal SituationChange Change(Scene scene) => new(SituationId) { Delta=Delta,KnownTo=[scene.ViewpointId] };
}

public sealed record LawTrial(int Chance, int PartialChance, string PartialCondition, string PartialPassage, string FailurePassage)
{
    public string? HelpfulSkill { get; init; }
    public string? AdverseEnvironment { get; init; }
}

public sealed record LawAttempt(string Key,string Target,string Result,int Chance,int? Roll,string? Condition)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? ToolId { get; init; }
}
public sealed record LawOpportunity(string Key,string Principle,string TargetId,string Target,string? Condition);

public static class WorldLaws
{
    internal static bool Skilled(Scene scene, Reading state, string key) =>
        scene.World?.Development?.Any(t=>t.Key==key && t.Actor(scene)==scene.ViewpointId &&
            CharacterGrowth.Known(scene,state,t) && CharacterGrowth.Meets(scene,state,t)) == true;

    public static IEnumerable<string> Visible(BookEdition book,Scene scene,Reading state) =>
        scene.World?.Laws?.Where(l=>PassageSafety.Allows(book,scene,state,l.Principle)).Select(l=>l.Principle) ?? [];

    // Methods using interchangeable tools must bind an actual item through the
    // prepared command. The provider cannot select another item by inference.
    public static IEnumerable<LawOpportunity> Opportunities(BookEdition book, Reading state) =>
        Candidates(book, state, includeTools: false);

    private static IEnumerable<LawOpportunity> Candidates(BookEdition book, Reading state, bool includeTools)
    {
        if (state.BookId!=book.Id || state.Edition!=book.Edition || state.Branch != null || ReadingWorld.Position(state) >= 0 ||
            book.FindScene(state.SceneId) is not { Ending:false, World.Laws: { } laws } current) yield break;
        var scene = current.At(state);
        var local=scene.InitialPlacements.Select(i=>(i.Id,i.Name)).Concat(scene.Possessions.Select(i=>(i.Id,i.Name)))
            .Concat(state.PersonalItems.Where(i=>i.SourceId!=null).Select(i=>(Id:i.SourceId!,i.Name))).DistinctBy(i=>i.Id)
            .Where(i=>IncidentalActions.VisibleInScene(scene,state,i.Id)).ToLookup(i=>StoryEngine.MatchText(i.Name));
        foreach (var law in laws)
        {
            if (!includeTools && law.RequiresFunction != null || !law.Permits(book,scene,state) ||
                !PassageSafety.Allows(book,scene,state,law.Principle)) continue;
            if (law.Adjustment is { } adjustment)
            {
                var definition=book.SituationsById[adjustment.SituationId];
                if (Situations.Eligible(book,scene,state,new() { SituationChanges=[adjustment.Change(scene)] }) &&
                    PassageSafety.Allows(book,scene,state,definition.Label))
                    yield return new(law.Key,law.Principle,definition.Id,definition.Label,null);
            }
            if (law.Operation is not { } op) continue;
            foreach (var id in op.Targets)
            {
                if (!WorldRules.CanReach(scene,state,id) || !IncidentalActions.VisibleInScene(scene,state,id) ||
                    WorldRules.UnderExposure(scene,state,id)) continue;
                var condition = WorldRules.ItemCondition(state,id);
                if (condition!=null && (!WorldRules.CanSense(scene,scene.ViewpointId,"sight") ||
                    !PassageSafety.Allows(book,scene,state,condition))) continue;
                if (condition!=op.From && (op.Trial==null || condition!=op.Trial.PartialCondition)) continue;
                var name = state.PersonalItems.Find(i=>i.SourceId==id)?.Name ??
                    scene.InitialPlacements.Find(i=>i.Id==id)?.Name ?? scene.Possessions.Find(i=>i.Id==id)?.Name;
                if (name==null || local[StoryEngine.MatchText(name)].Count()!=1 ||
                    state.PersonalItems.Any(i=>i.SourceId==null && IncidentalActions.VisibleInScene(scene,i) &&
                        StoryEngine.MatchText(i.Name)==StoryEngine.MatchText(name)) ||
                    !PassageSafety.Allows(book,scene,state,name)) continue;
                yield return new(law.Key,law.Principle,id,name,condition);
            }
        }
    }

    internal static IEnumerable<StoryAction> Discover(BookEdition book,Scene scene,Reading state,List<StoryAction> available)
    {
        if (scene.World?.Laws == null) yield break;
        var names = available.SelectMany(a=>a.Aliases.Append(a.Label).Append(a.Id)).Select(StoryEngine.MatchText)
            .ToHashSet(StringComparer.Ordinal);
        var proposals=new List<(LawOpportunity Opportunity,string Label,PersonalItem? Tool)>();
        foreach (var entry in Candidates(book,state,includeTools: true))
        {
            var rule = scene.World.Laws.Single(l=>l.Key==entry.Key);
            var label = rule.Operation?.Command?.Replace("{item}",entry.Target,StringComparison.Ordinal) ?? rule.Adjustment?.Command;
            if (label==null) continue;
            void Offer(string command, PersonalItem? tool)
            {
                if ((tool == null || command.Length <= 160) && !names.Contains(StoryEngine.MatchText(command)) &&
                    !StoryEngine.NamesPreparedAction(book,state,command))
                    proposals.Add((entry,command,tool));
            }
            if (rule.RequiresFunction is not { } function)
            {
                Offer(label, null);
                continue;
            }
            var target = rule.Operation == null ? null : entry.TargetId;
            foreach (var tool in PhysicalItems.Tools(book, scene, state, function, target))
                Offer(label.Replace("{tool}", tool.Name, StringComparison.Ordinal), tool);
        }
        foreach (var group in proposals.GroupBy(p=>StoryEngine.MatchText(p.Label)))
        {
            if (group.Count()!=1) continue;
            var proposal=group.Single();
            if (Build(book,scene,state,proposal.Opportunity,proposal.Label,proposal.Tool) is { } action) yield return action;
        }
    }

    public static bool NamesOperation(Scene scene, string request)
    {
        if (scene.World?.Laws == null) return false;
        var text = StoryEngine.MatchText(request);
        bool Matches(string template)
        {
            var split = template.IndexOf("{tool}", StringComparison.Ordinal);
            if (split < 0) return StoryEngine.MatchText(template) == text;
            // Reserve the method even if the named implement is unavailable.
            var start = StoryEngine.MatchText(template[..split]);
            var end = StoryEngine.MatchText(template[(split + 6)..]);
            return text.Length > start.Length + end.Length &&
                (start.Length == 0 || text.StartsWith(start + " ", StringComparison.Ordinal)) &&
                (end.Length == 0 || text.EndsWith(" " + end, StringComparison.Ordinal));
        }
        foreach (var law in scene.World.Laws)
        {
            if (law.Adjustment?.Command is { } change && Matches(change)) return true;
            if (law.Operation is not { Command: { } command } op) continue;
            foreach (var target in op.Targets)
            {
                var name = scene.InitialPlacements.Find(i=>i.Id==target)?.Name ?? scene.Possessions.Find(i=>i.Id==target)?.Name;
                if (name != null && Matches(command.Replace("{item}",name,StringComparison.Ordinal))) return true;
            }
        }
        return false;
    }

    // Only a reviewed method can reach this boundary. Never trust a model-supplied
    // target, amount, success flag, condition, narration or eligibility decision.
    public static StoryAction Prepare(BookEdition book, Reading state, LawOpportunity entry, string label)
    {
        if (book.Id!=state.BookId || book.Edition!=state.Edition || label.Length is 0 or > 160 || label.Any(char.IsControl) ||
            !Opportunities(book,state).Contains(entry) || book.FindScene(state.SceneId) is not { } scene ||
            StoryEngine.NamesPreparedAction(book,state,label) || NamesOperation(scene,label) ||
            PhysicalItems.NamesUse(book,scene,label) || ReadingWorld.NamesInteraction(state,label) ||
            StoryEngine.ResolveCustom(book,state,label)!=null || !label.Contains(entry.Target,StringComparison.OrdinalIgnoreCase) ||
            Build(book,scene.At(state),state,entry,label) is not { } action)
            throw new InvalidOperationException("That method is unavailable in the current situation.");
        return action;
    }

    internal static IEnumerable<string> OutcomeClaims(Scene scene)
    {
        foreach (var law in scene.World?.Laws ?? [])
        {
            if (law.Adjustment is { } delta) yield return delta.Passage;
            if (law.Operation is not { } op) continue;
            foreach (var target in op.Targets)
            {
                var name=scene.InitialPlacements.Find(i=>i.Id==target)?.Name ?? scene.Possessions.Find(i=>i.Id==target)?.Name;
                if (name==null) continue;
                yield return op.Passage.Replace("{item}",name,StringComparison.Ordinal);
                if (op.Trial is not { } trial) continue;
                yield return trial.PartialPassage.Replace("{item}",name,StringComparison.Ordinal);
                yield return trial.FailurePassage.Replace("{item}",name,StringComparison.Ordinal);
            }
        }
    }

    public static Reading Commit(BookEdition book, Reading state, StoryAction proposed)
    {
        if (proposed.Attempt is not { } expected ||
            Opportunities(book,state).FirstOrDefault(o=>o.Key==expected.Key && o.TargetId==expected.Target) is not { } entry)
            throw new InvalidOperationException("The opportunity is no longer available.");
        var checkedAction = Prepare(book,state,entry,proposed.Label);
        if (checkedAction.Attempt!=expected || checkedAction.Passage!=proposed.Passage || checkedAction.Id!=proposed.Id)
            throw new InvalidOperationException("The circumstances of this attempt changed.");
        return StoryEngine.ApplyResolved(book,state,checkedAction);
    }

    private static StoryAction? Build(BookEdition book, Scene scene, Reading state, LawOpportunity entry, string label,
        PersonalItem? tool = null)
    {
        var index = scene.World!.Laws!.ToList().FindIndex(l=>l.Key==entry.Key);
        var law = scene.World.Laws![index];
        var toolId = tool?.SourceId ?? tool?.Id.ToString("N");
        // A saved command must not silently switch to a different copy of the
        // same implement. Keep the edition's private source ID out of the menu.
        var suffix = toolId == null ? "" : ".tool." +
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(toolId)).AsSpan(0, 16));
        if (law.Adjustment is { } change)
        {
            if (!PassageSafety.Allows(book,scene,state,label) || !PassageSafety.Allows(book,scene,state,change.Passage))
                return null;
            return new StoryAction
            {
                Id=$"law.{index}.0{suffix}",Label=label,Passage=change.Passage,Minutes=change.Minutes,
                SituationChanges=[change.Change(scene)],Attempt=new(entry.Key,entry.TargetId,"success",100,null,null) { ToolId=toolId }
            };
        }
        var op = law.Operation!;
        var target = op.Targets.ToList().IndexOf(entry.TargetId);
        var id = $"law.{index}.{target}{suffix}";
        int chance=100;
        int? roll=null;
        string result="success", passage=op.Passage;
        string? condition=op.Condition;
        if (op.Trial is { } trial)
        {
            var boost = trial.HelpfulSkill is { } key && Skilled(scene,state,key) ? 20 : 0;
            var penalty = trial.AdverseEnvironment is { } kind && WorldRules.Active(state,kind) ? 20 : 0;
            chance = Math.Clamp(trial.Chance+boost-penalty+(entry.Condition==trial.PartialCondition ? 15 : 0),0,100);
            // Stable across preview, resubmission, replay and a fork at this instant.
            var seed = FormattableString.Invariant($"{book.Id}|{book.Edition}|{scene.Id}|{state.Revision}|{entry.Key}|{entry.TargetId}");
            roll = (int)(BinaryPrimitives.ReadUInt32LittleEndian(SHA256.HashData(Encoding.UTF8.GetBytes(seed))) % 100);
            if (roll>=chance)
            {
                var partial = roll < chance + trial.PartialChance && entry.Condition!=trial.PartialCondition;
                condition = partial ? trial.PartialCondition : null;
                passage = partial ? trial.PartialPassage : trial.FailurePassage;
                result = partial ? "partial" : "failure";
            }
        }
        var text = passage.Replace("{item}",entry.Target,StringComparison.Ordinal);
        if (!PassageSafety.Allows(book,scene,state,label) || !PassageSafety.Allows(book,scene,state,text) ||
            condition!=null && !PassageSafety.Allows(book,scene,state,condition)) return null;
        return new StoryAction
        {
            Id=id,Label=label,Passage=text,Minutes=op.Minutes,
            Attempt=new(entry.Key,entry.TargetId,result,chance,roll,condition) { ToolId=toolId }
        };
    }

    internal static bool Valid(IReadOnlyList<WorldLaw> laws)
    {
        static bool Text(string? s,int size) => !string.IsNullOrWhiteSpace(s) && s.Length<=size && !s.Any(char.IsControl) && s.Trim()==s;
        static bool Template(string? s,int size) => Text(s,size) && s!.Contains("{item}",StringComparison.Ordinal) &&
            s.IndexOf("{item}",StringComparison.Ordinal)==s.LastIndexOf("{item}",StringComparison.Ordinal) &&
            !s.Replace("{item}","",StringComparison.Ordinal).Any(c=>c is '{' or '}');
        static bool Group(IReadOnlyList<string>? ids) => ids is { Count: <= 12 } && ids.All(id=>Text(id,200)) &&
            ids.Distinct(StringComparer.Ordinal).Count()==ids.Count;
        static bool ValidCommand(WorldLaw law)
        {
            var command = law.Operation?.Command ?? law.Adjustment?.Command;
            if (law.RequiresFunction == null) return command?.Contains("{tool}",StringComparison.Ordinal) != true;
            if (!Text(law.RequiresFunction,60) || law.RequiresTool != null) return false;
            if (law.Operation == null && law.Adjustment == null) return law.Governs.Count > 0;
            if (command == null || !Text(command,100)) return false;
            var parts = command.Split("{tool}", StringSplitOptions.None);
            return parts.Length == 2 && parts.Any(part => part.Any(char.IsLetterOrDigit)) &&
                (parts[0].Length == 0 || parts[0].EndsWith(' ')) &&
                (parts[1].Length == 0 || parts[1].StartsWith(' '));
        }
        return laws.Count is >0 and <=8 && laws.All(l=>l!=null && Text(l.Key,80) && Text(l.Principle,300) && Group(l.Governs) &&
            ValidCommand(l) &&
            (l.BlockedBy==null || EnvironmentCondition.KnownKind(l.BlockedBy)) &&
            (l.RequiresSense==null || Text(l.RequiresSense,40)) &&
            (l.Adjustment is not { } update || l.Operation==null && Text(update.SituationId,200) && update.Delta!=0 &&
                Text(update.Passage,600) && update.Minutes is >0 and <=1440 && (update.Command==null || Text(update.Command,160))) &&
            (l.Operation is not { } op || Group(op.Targets) && op.Targets.Count>0 && Text(op.Condition,60) && op.Condition!=op.From &&
                (op.From==null || Text(op.From,60)) && op.Minutes is >0 and <=1440 && Template(op.Passage,600) &&
                (op.Command==null || Template(op.Command.Replace("{tool}","tool",StringComparison.Ordinal),100)) &&
                (op.Trial is not { } t || t.Chance is >0 and <100 && t.PartialChance is >0 and <100 &&
                    t.Chance+t.PartialChance<100 && Text(t.PartialCondition,60) &&
                    t.PartialCondition!=op.Condition && t.PartialCondition!=op.From &&
                    Template(t.PartialPassage,600) && Template(t.FailurePassage,600) &&
                    (t.AdverseEnvironment==null || EnvironmentCondition.KnownKind(t.AdverseEnvironment))))) &&
            laws.DistinctBy(l=>l.Key).Count()==laws.Count;
    }
}
