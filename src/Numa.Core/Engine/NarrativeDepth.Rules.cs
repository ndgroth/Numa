namespace Numa.Core;

// A rule binds an authored choice to a consequence of a detail already seen.
// The short text is local to the acting viewpoint. Keys never enter a prompt.
public sealed record NarrativeRule(string Key,string ActionId,string Kind,string Evidence,string Text)
{
    public int? WithinMinutes { get; init; }
    public string? OnExpiry { get; init; }
    public int MinimumCosts { get; init; }
    public string? RequiresStatus { get; init; }
    public string? Sense { get; init; }
}

public sealed record ThreadRecord(string Title,string Line,int Opened)
{
    public string[] Costs { get; init; }=[];
    public int? Due { get; init; }
    public string? OnExpiry { get; init; }
    public bool Automatic { get; init; }
    public bool VisibleToReader { get; init; }
}

public static partial class NarrativeDepth
{
    internal static void Validate(BookEdition book,IReadOnlyDictionary<string,Scene> scenes)
    {
        static bool Text(string? text,int length)=>!string.IsNullOrWhiteSpace(text) && text.Length<=length &&
            text.Trim()==text && !text.Any(char.IsControl) && text.Any(char.IsLetterOrDigit);
        static BookValidationException Bad(Scene at)=>new($"'{at.Id}' needs a cited viewpoint-specific narrative rule or perception in format 12.");
        var seeds=new HashSet<(string Actor,string Key)>();
        var obligations=new List<(Scene Scene,NarrativeRule Rule)>();
        var experience=new Dictionary<(string Actor,string Key),HashSet<string>>();
        void Register(string actor,string key,string kind)
        {
            if(!experience.TryGetValue((actor,key),out var values))experience[(actor,key)]=values=[];
            values.Add(kind);
        }
        var perceptions=new List<(Scene Scene,ExperienceRequirement Requirement)>();
        foreach(var scene in scenes.Values)
        {
            if(scene.World is not { } world)continue;
            if(world.Reality is { } r)
            {
                foreach(var e in r.Impressions)Register(e.ObserverId,e.Key,"impression");
                foreach(var e in r.Dispositions)Register(e.ActorId,e.Key,"disposition");
                foreach(var e in r.Deductions)Register(e.ActorId,e.Key,"deduction");
                foreach(var e in r.Reports)Register(e.ToId,e.Key,"report");
                foreach(var e in r.Groups)foreach(var member in e.Members)Register(member,e.Key,"group");
            }
            foreach(var article in world.Body?.Wardrobe ?? [])
            {
                if (article.Sound?.When is { } audible) perceptions.Add((scene,audible));
                if (article.Association?.When is { } meaning) perceptions.Add((scene,meaning));
                foreach (var detail in article.Sensations ?? [])
                    if (detail.When is {} condition) perceptions.Add((scene,condition));
                foreach (var reminder in article.Reminders ?? [])
                {
                    if (reminder.Cue.When is { } other) perceptions.Add((scene,other));
                    foreach (var variant in reminder.Associations ?? [])
                        if (variant.Cue.When is {} memory) perceptions.Add((scene,memory));
                }
            }
            foreach(var cue in world.Perceptions)
            {
                if(cue.When==null && cue.Evidence==null)continue;
                if(book.FormatVersion<12 || cue.When==null || !Text(cue.When.Key,80) || !Text(cue.When.State,80) ||
                    !Text(cue.Evidence,300) || !scene.Passage.Contains(cue.Evidence!,StringComparison.Ordinal))throw Bad(scene);
                perceptions.Add((scene,cue.When));
            }
            if(world.Narrative==null)continue;
            if(book.FormatVersion<12 || scene.Ending || world.Narrative.Count is <1 or >32)throw Bad(scene);
            var local=new HashSet<(string,string)>();
            foreach(var rule in world.Narrative)
            {
                if(rule==null || !Text(rule.Key,80) || rule.Key.StartsWith("automatic/",StringComparison.Ordinal) ||
                    !Text(rule.Text,240) || !Text(rule.Evidence,300) ||
                    !local.Add((rule.ActionId,rule.Key)) || !scene.Passage.Contains(rule.Evidence,StringComparison.Ordinal) ||
                    scene.Actions.Find(a=>a.Id==rule.ActionId) is not { } action ||
                    action.To!=null && (scenes[action.To].ViewpointId!=scene.ViewpointId || scenes[action.To].Interventions.Count!=0) ||
                    rule.Kind is not ("seed" or "cost" or "remind" or "resolve" or "abandon" or "ending") ||
                    (rule.Kind=="ending")!=(action.To!=null && scenes[action.To].Ending) ||
                    rule.WithinMinutes is <1 or >525600 || (rule.WithinMinutes==null)!=(rule.OnExpiry==null) ||
                    rule.WithinMinutes!=null && (rule.Kind!="seed" || !Text(rule.OnExpiry,240)) ||
                    rule.MinimumCosts is <0 or >16 || rule.MinimumCosts!=0 && rule.Kind is "cost" or "seed" ||
                    rule.Sense!=null && !Text(rule.Sense,40) ||
                    rule.RequiresStatus!=null && (rule.Kind!="ending" || rule.RequiresStatus is not ("open" or "resolved" or "abandoned" or "expired")))
                    throw Bad(scene);
                if(rule.Kind=="cost" && action.Exchange==null && action.Handoff?.FromId!=scene.ViewpointId &&
                    !action.SituationChanges.Any(s=>s.Delta is <0 &&
                        book.Situations.Any(t=>t.Id==s.SituationId && t.SubjectId==scene.ViewpointId)))throw Bad(scene);
                if(rule.Kind=="seed") seeds.Add((scene.ViewpointId,rule.Key));
                else obligations.Add((scene,rule));
            }
        }
        foreach(var (scene,r) in obligations)
            if(!seeds.Contains((scene.ViewpointId,r.Key)) &&
                !(book.Volumes?.Previous!=null && book.Volumes.Threads.Contains(r.Key))) throw Bad(scene);
        foreach(var (scene,e) in perceptions)
            if(!experience.TryGetValue((scene.ViewpointId,e.Key),out var kinds) ||
                !kinds.Any(kind=>CharacterReality.ValidState(kind,e.State)))throw Bad(scene);
    }

    internal static bool Eligible(Scene scene,Reading state,StoryAction action)
    {
        if(scene.World?.Narrative==null)return true;
        foreach(var rule in scene.World.Narrative)
        {
            if(rule.ActionId!=action.Id)continue;
            if(rule.Sense!=null && !WorldRules.CanSense(scene,scene.ViewpointId,rule.Sense))return false;
            var prior=Latest(state,scene.ViewpointId,rule.Key);
            if(rule.Kind=="seed")
            {
                if(prior!=null || rule.WithinMinutes is int limit &&
                    (long)state.Minute+WorldRules.Duration(scene,action)+limit>int.MaxValue)return false;
                continue;
            }
            if(prior?.Narrative is not { } record || prior.State!=(rule.RequiresStatus ?? "open") ||
                rule.MinimumCosts>record.Costs.Length || prior.State=="open" && record.Due is int due &&
                (long)state.Minute+WorldRules.Duration(scene,action)>=due)return false;
            if(rule.Kind=="cost" && record.Costs.Contains(CostId(state,scene,action)))return false;
        }
        return true;
    }

    private static string CostId(Reading state,Scene scene,StoryAction action)=>$"{state.BookId}/{scene.Id}/{action.Id}";
}
