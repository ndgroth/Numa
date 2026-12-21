using System.Text.Json.Serialization;

namespace Numa.Core;

// A role records one named contribution to a project. Several actors can
// perform separate roles and disagree about which work has actually been done.
public sealed record TeamOperation(string Project, string Role, string Kind, string Evidence)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? AvailableAfterMinutes { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Priority { get; init; }
    [JsonIgnore] public bool UsesFormat23 => AvailableAfterMinutes!=null || Priority!=null || Kind=="extend";
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? ValidForMinutes { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? UntilFact { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ResultFact { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DelegateId { get; init; }
    [JsonIgnore] public bool UsesFormat20 => ValidForMinutes != null || UntilFact != null ||
        ResultFact != null || DelegateId != null || Kind is "prevented" or "forgot" or "refuse" or "delegate" or "renew";
    public string? PartnerId { get; init; }
    public string? Task { get; init; }
    public string? Response { get; init; }
    public string? CounterTask { get; init; }
    public string? MisunderstoodAs { get; init; }
    public string? Motive { get; init; }
    public bool FromAgreement { get; init; }
}

public sealed record TeamRequirement(string Project, string Role, string Status)
{
    public IReadOnlyList<string> AlsoCompleted { get; init; } = [];
    public string? CreditId { get; init; }
}

public sealed record TeamState(string Project, string Role, string Worker, string Partner, string Task, string Status)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ExtensionRequested { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? AvailableFrom { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Priority { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Deadline { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? UntilFact { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ResultFact { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DelegatedBy { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? AgreementId { get; init; }
    public string? Motive { get; init; }
    public string? CreditId { get; init; }
    public string? ProposedBy { get; init; }
    public string? Place { get; init; }
}

public static partial class Cooperation
{
    internal static TeamState? Latest(Reading state, string actor, string project, string role) =>
        state.SocialHistory.FindLast(s => s.Revision <= state.Revision && s.Minute <= state.Minute && s.ActorId == actor &&
            s.Team?.Project == project && s.Team.Role == role)?.Team;

    public static bool Meets(Reading state, string actor, TeamRequirement required)
    {
        var current = Latest(state,actor,required.Project,required.Role);
        return current != null && current.Status == required.Status &&
            (required.CreditId == null || current.CreditId == required.CreditId) &&
            required.AlsoCompleted.All(role => Latest(state,actor,required.Project,role)?.Status == "completed");
    }

    private static bool CanDiscuss(Scene scene, Reading state, string partner, string words, string? other = null)
    {
        bool Heard(string speaker, string listener) =>
            CharacterReality.Identity(state,listener,speaker) is not { State: not "recognized" } &&
            CharacterDialogue.TryLanguage(scene,speaker,listener,out var language) &&
            Attention.Full(scene,state,speaker,listener,language,
                words,null,null,state.Revision,[],namedListener:true);
        other ??= scene.ViewpointId;
        return scene.People.Any(p => p.Id == partner && p.CanConverse && !p.Masked) &&
            Heard(other,partner) && Heard(partner,other);
    }

    internal static bool Eligible(BookEdition book, Scene scene, Reading state, StoryAction action)
    {
        var actor = scene.ViewpointId;
        if (action.TeamRequires != null && !Meets(state,actor,action.TeamRequires)) return false;
        if (action.Team is not { } op) return true;
        var current = Latest(state,actor,op.Project,op.Role);
        if (op.Kind == "offer")
        {
            if (current != null || op.UntilFact != null && state.Facts.Contains(op.UntilFact) ||
                !CanDiscuss(scene,state,op.PartnerId!,op.Evidence)) return false;
            return !op.FromAgreement || AgreementFor(state,actor,op) is { } source &&
                !((long)state.Minute+WorldRules.Duration(scene,action) > source.Deadline);
        }
        if (current == null) return false;
        bool worker = current.Worker == actor;
        string partner = worker ? current.Partner : current.Worker;
        bool Discuss() => CanDiscuss(scene,state,partner,op.Evidence);
        if (Open(current) && (Closed(state,current) ||
            (long)state.Minute+WorldRules.Duration(scene,action) > current.Deadline)) return false;
        return op.Kind switch
        {
            "accept" or "decline" or "counter" => current.Status is "offered" or "countered" &&
                current.ProposedBy != actor && Discuss(),
            "clarify" => current.Status is "accepted" or "misunderstood" && Discuss(),
            "withdraw" => current.Status is "accepted" or "offered" or "countered" && Discuss(),
            "contribute" or "shirk" or "sabotage" => worker && current.Status == "accepted" &&
                !(state.Minute<current.AvailableFrom),
            "extend" => worker && current.Status=="accepted" && !current.ExtensionRequested && current.AgreementId==null &&
                current.Deadline<=int.MaxValue-op.ValidForMinutes && Discuss(),
            "prevented" => worker && current.Status=="accepted",
            "refuse" or "forgot" => worker && current.Status=="accepted" && Discuss(),
            "delegate" => worker && current.Status=="accepted" && current.DelegatedBy==null &&
                op.DelegateId is { } replacement && Discuss() && CanDiscuss(scene,state,replacement,op.Evidence) &&
                CanDiscuss(scene,state,replacement,op.Evidence,partner) &&
                Negotiations.Willing(state,partner,actor) && Negotiations.Willing(state,replacement,actor) &&
                Negotiations.Willing(state,partner,replacement) && Negotiations.Willing(state,replacement,partner),
            "renew" => worker && current.Status is "expired" or "prevented" or "forgotten" or "refused" &&
                (current.UntilFact == null || !state.Facts.Contains(current.UntilFact)) && Discuss(),
            "inspect" => !worker && current.Status is "accepted" or "claimed" &&
                WorldRules.CanSense(scene, actor, "sight"),
            "claim" => current.Status is "completed" or "shirked" or "sabotaged" or "refused" or "forgotten" or "prevented" && Discuss() &&
                current.CreditId != actor,
            _ => false
        };
    }

    internal static Reading Record(BookEdition book, Scene scene, Reading state, StoryAction action)
    {
        if (action.Team is { } op)
        {
            state=Apply(scene,state,op,source:op.FromAgreement && book.FormatVersion>=20 ?
                AgreementFor(state,scene.ViewpointId,op) : null);
            if (op.FromAgreement && book.FormatVersion>=20)
                state=Negotiations.BindRole(state,scene,op);
            if (op.Kind=="renew")
            {
                var accepted=Latest(state,scene.ViewpointId,op.Project,op.Role)?.Status=="accepted";
                string text=StoryEnvironment.French(book)
                    ? accepted ? "La proposition est acceptée." : "La proposition est refusée."
                    : accepted ? "The new offer is accepted." : "The new offer is declined.";
                var memory=new CharacterMemory(scene.ViewpointId,scene.ViewpointId,"event-observation",text,
                    scene.Id,state.Revision);
                state=state with { CharacterMemories=[..state.CharacterMemories,memory] };
            }
        }
        if (book.FormatVersion < 20 || !state.SocialHistory.Exists(h=>h.Team!=null)) return state;
        foreach (var (actor,role) in Roles(state))
        {
            if (actor!=scene.ViewpointId || role.Worker!=actor || role.Status!="accepted" ||
                role.ResultFact is not { } result || !action.Add.Contains(result) || !state.Facts.Contains(result) ||
                state.Minute>role.Deadline || state.Minute<role.AvailableFrom || ActionTiming.WasInterrupted(state.Turns[^1])) continue;
            state=Apply(scene,state,new(role.Project,role.Role,"contribute",action.Passage));
        }
        return Expire(scene,state);
    }

    private static Agreement? AgreementFor(Reading state,string actor,TeamOperation op) =>
        Negotiations.Known(state,actor).FirstOrDefault(p => p.Debtor == actor &&
            p.Creditor == op.PartnerId && p.Status == "accepted" && !(p.Deadline < state.Minute) &&
            StoryEngine.MatchText(p.Terms) == StoryEngine.MatchText(op.Task));

    private static Reading Apply(Scene scene,Reading state,TeamOperation op,Agreement? source=null,
        string? worker=null,bool? witness=null)
    {
        var actor = worker ?? scene.ViewpointId;
        var prior = Latest(state,actor,op.Project,op.Role);
        var mine = prior ?? new(op.Project, op.Role, actor, op.PartnerId!, op.Task!, "offered");
        var partner = mine.Worker == actor ? mine.Partner : mine.Worker;
        var theirs = Latest(state,partner,op.Project,op.Role) ?? mine;
        var changes = new List<SocialChange>();
        void RecordFor(string viewer, string other, TeamState role)
        {
            changes.Add(new(state.Revision,scene.Id,role.Project,viewer,other,"team")
                { Minute = state.Minute, Team = role });
        }
        void Reaction(string viewer, string other, string result)
        {
            // An action can also fulfil a promise negotiated through dialogue.
            // Count that witnessed success once across both records.
            if (state.SocialHistory.AsEnumerable().Reverse().TakeWhile(s => s.Revision == state.Revision)
                .Any(s => s.ActorId == viewer && s.SubjectId == other && s.Kind == "reaction" &&
                    s.Key.StartsWith("agreement-",StringComparison.Ordinal) &&
                    s.Response == (result == "completed" ? "fulfilled" : result)))
                return;
            var attitude = SocialDynamics.Attitude(state,viewer,other);
            var revised = result switch
            {
                "completed" => SocialDynamics.Adjust(attitude, trust:1),
                "disputed" or "shirked" => SocialDynamics.Adjust(attitude, trust:-1, suspicion:1),
                "sabotaged" => SocialDynamics.Adjust(attitude, trust:-2, suspicion:2),
                _ => Negotiations.Judgment(attitude,result)
            };
            if (revised != attitude)
                changes.Add(new(state.Revision,scene.Id,op.Project,viewer,other,"reaction")
                    { Minute = state.Minute, Response = result, Attitude = revised });
        }
        var disclose = true;
        switch (op.Kind)
        {
            case "offer":
                var status = op.FromAgreement ? "accepted" : op.Response ?? "offered";
                int? deadline=Deadline(state,op.ValidForMinutes);
                if (deadline==null || source?.Deadline<deadline) deadline=source?.Deadline;
                mine = mine with { Status = status, ProposedBy = status == "countered" ? partner : actor,
                    Task = op.CounterTask ?? mine.Task, Motive = op.Motive, ResultFact=op.ResultFact ?? source?.ResultFact,
                    AvailableFrom=Deadline(state,op.AvailableAfterMinutes),Priority=op.Priority,
                    UntilFact=op.UntilFact,Deadline=deadline,AgreementId=source?.Origin };
                theirs = mine with { Task = op.MisunderstoodAs ?? mine.Task, Motive = null };
                break;
            case "renew":
                var agreed=Negotiations.Willing(state,partner,actor);
                mine=mine with { Status=agreed ? "accepted" : "declined", ProposedBy=actor, AgreementId=null,
                    Deadline=Deadline(state,op.ValidForMinutes), ExtensionRequested=false,CreditId=null, Place=null };
                theirs=mine with { Motive=null };
                break;
            case "extend":
                mine=mine with { ExtensionRequested=true };
                theirs=theirs with { ExtensionRequested=true };
                if (op.Response=="accepted")
                {
                    mine=mine with { Deadline=mine.Deadline+op.ValidForMinutes };
                    theirs=theirs with { Deadline=mine.Deadline };
                }
                break;
            case "delegate":
                var replacement=op.DelegateId!;
                mine=mine with { Status="delegated" };
                var accepted=Negotiations.Known(state,replacement).FirstOrDefault(p=>p.Debtor==replacement &&
                    p.Creditor==partner && p.DelegatedBy==actor && p.Created==state.Revision);
                var assigned=mine with { Worker=replacement, Status="accepted", Motive=null, DelegatedBy=actor,
                    AgreementId=accepted?.Origin };
                RecordFor(replacement,partner,assigned);
                theirs=assigned with { Task=theirs.Task };
                Reaction(partner,actor,"delegated");
                break;
            case "prevented":
            case "forgot":
            case "refuse":
                var reason=op.Kind switch { "forgot"=>"forgotten", "refuse"=>"refused", _=>"prevented" };
                mine=mine with { Status=reason, Place=IncidentalActions.Place(scene) };
                disclose=op.Kind!="prevented" || Attention.Sees(scene,actor,partner);
                if (disclose)
                {
                    theirs=theirs with { Status=reason, Place=mine.Place };
                    Reaction(partner,actor,reason);
                }
                break;
            case "withdraw":
                if (mine.AgreementId is int origin)
                    state=Negotiations.ReleaseRole(state,scene.Id,actor,origin);
                return Withdraw(state,scene.Id,actor,mine.AgreementId,mine);
            case "accept":
            case "decline":
            case "counter":
                var next = op.Kind switch
                {
                    "counter" => "countered", "decline" => "declined", _ => "accepted"
                };
                mine = mine with { Status = next, ProposedBy = actor, Task = op.CounterTask ?? mine.Task };
                theirs = theirs with { Status = next, ProposedBy = actor,
                    Task = op.Kind == "accept" ? theirs.Task : mine.Task };
                break;
            case "clarify":
                // Repair the partner's interpretation without undoing completed
                // work or silently disclosing something done out of their sight.
                if (mine.Worker == actor) theirs = theirs with { Task=mine.Task };
                else mine = mine with { Task=theirs.Task };
                if (mine.Status == "misunderstood" && theirs.Status == "completed")
                {
                    mine = mine with { Status="completed" };
                    Reaction(actor,partner,"completed");
                }
                break;
            case "contribute":
            case "shirk":
            case "sabotage":
                var result = op.Kind switch
                {
                    "contribute" => "completed", "shirk" => "shirked", _ => "sabotaged"
                };
                mine = mine with { Status = result, Place = IncidentalActions.Place(scene) };
                disclose = witness ?? Attention.Sees(scene, actor, partner);
                if (disclose)
                {
                    theirs = theirs with { Status = Observed(theirs,mine), Place = mine.Place };
                    Reaction(partner, actor, theirs.Status);
                }
                break;
            case "inspect":
                // An inspection is possible even if the worker has done
                // nothing. Failure to find evidence cannot expose a motive.
                if (theirs.Place != IncidentalActions.Place(scene) || theirs.Status is not
                    ("completed" or "sabotaged" or "shirked")) return state;
                mine = mine with { Status = Observed(mine,theirs), Place = theirs.Place,
                    CreditId = theirs.Status == "completed" ? mine.CreditId : null };
                disclose = false;
                Reaction(actor, partner, mine.Status);
                break;
            case "claim":
                mine = mine with { CreditId = actor };
                bool challenged = theirs.Status is "shirked" or "sabotaged" or "prevented" or "forgotten" or "refused" ||
                    theirs.Status == "completed" && theirs.Worker != actor;
                theirs = theirs with { Status = challenged ? "disputed" : theirs.Status == "completed" ? "completed" : "claimed",
                    CreditId = actor };
                if (challenged) Reaction(partner, actor, "false-claim");
                break;
        }
        RecordFor(actor,partner,mine);
        if (disclose) RecordFor(partner,op.DelegateId ?? actor,theirs);
        return state with { SocialHistory = [..state.SocialHistory, ..changes] };
    }

    private static string Observed(TeamState local,TeamState work) =>
        work.Status == "completed" && local.Task != work.Task ? "misunderstood" : work.Status;

    internal static IEnumerable<TeamState> KnownRoles(Reading state, string actor) =>
        state.SocialHistory.AsEnumerable().Reverse().Where(s => s.Revision <= state.Revision &&
            s.Minute <= state.Minute && s.ActorId == actor && s.Team != null)
            .Select(s => s.Team!).DistinctBy(r => (r.Project,r.Role));

    internal static IEnumerable<string> Visible(BookEdition book, Scene scene, Reading state)
    {
        if (book.FormatVersion < 18) yield break;
        foreach (var role in KnownRoles(state,scene.ViewpointId).Take(8))
        {
            var mine = role.Worker == scene.ViewpointId;
            var french = StoryEnvironment.French(book);
            var duty = french ? mine ? "Ma part" : "Sa part" : mine ? "My part" : "Their part";
            var status = french ? role.Status switch
            {
                "offered" => "proposée", "accepted" => "acceptée", "declined" => "refusée",
                "withdrawn" => "retirée", "countered" => "contre-proposition", "completed" => "terminée",
                "shirked" => "négligée", "sabotaged" => "sabotée", "claimed" => "annoncée",
                "expired" => "expirée", "prevented" => "empêchée", "forgotten" => "oubliée",
                "refused" => "refusée", "delegated" => "déléguée",
                "disputed" => "contestée", "misunderstood" => "mal comprise", _ => role.Status
            } : role.Status;
            var text = $"{duty} · {role.Task} · {status}";
            if (role.AvailableFrom is int from && role.Status=="accepted")
                text+=$" · {from}–{role.Deadline} min";
            if (role.CreditId != null)
                text += role.CreditId == scene.ViewpointId
                    ? french ? " · J’en revendique le mérite" : " · I claimed credit"
                    : french ? " · L’autre en revendique le mérite" : " · They claimed credit";
            if (PassageSafety.Allows(book,scene,state,text)) yield return text;
        }
    }
}
