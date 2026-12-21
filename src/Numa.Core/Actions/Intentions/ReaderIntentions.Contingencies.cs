using System.Text.RegularExpressions;

namespace Numa.Core;

// The confirmed command is always checked again against the current scene.
// No background task may speak, transfer an item or commit a destination.
public sealed record FollowUpPlan(string SceneId,string Label,string? ActionId=null,string? Contact=null,string? Words=null)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Prospective { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Speaker { get; init; }
}

public static partial class ReaderIntentions
{
    [GeneratedRegex(@"^(?:if|when) (?<when>.+?)(?:, *(?:then +)?| +then +)(?<next>.+)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex ConditionalRequest();

    private static (StoryAction Action,Reading State)? ConditionalPlan(BookEdition book,Scene scene,Reading state,
        string input,IReadOnlyList<StoryAction> pool)
    {
        if (ConditionalRequest().Match(input) is not { Success:true } plan) return null;
        if (input.StartsWith("when ",StringComparison.OrdinalIgnoreCase) && (book.FormatVersion < 21 || input.EndsWith('?')))
            return null;
        var clause = StoryEngine.MatchText(plan.Groups["when"].Value);
        if (clause.StartsWith("nobody calls by ",StringComparison.Ordinal) ||
            clause.StartsWith("no one calls by ",StringComparison.Ordinal)) return null;
        var request = plan.Groups["next"].Value.Trim();
        if (request.Length is 0 or > 200 || IsControl(request))
            throw new InvalidOperationException("Choose a single follow-up action.");
        WatchCondition condition;
        FollowUpPlan follow;
        if (clause.EndsWith(" refuses",StringComparison.Ordinal) || clause.EndsWith(" declines",StringComparison.Ordinal))
        {
            var name = clause[..clause.LastIndexOf(' ')];
            var partners = CharacterDialogue.Partners(scene).Where(p => !p.Masked &&
                CharacterReality.ActorPresent(scene,state,p.Id) && CharacterDialogue.CanConvey(scene,scene.ViewpointId,p.Id));
            var matches = (name is "he" or "she" or "they" ? partners : partners.Where(p =>
                p.Aliases.Append(p.Name).Any(alias => StoryEngine.MatchText(alias) == name))).Take(4).ToArray();
            if (matches.Length > 1)
                throw new ClarificationNeeded(matches.Select(p => $"If {p.Name} refuses, {request}").ToArray(),"Whose refusal?");
            if (matches is not [var person])
                throw new InvalidOperationException("Name a current conversation partner.");
            condition = new("refusal",person.Id);
            if (StoryEngine.MatchText(request) is "ask when he ll return" or "ask when she ll return" or
                "ask when they ll return" or "ask when he will return" or "ask when she will return" or
                "ask when they will return" or "ask when he ll be back" or "ask when she ll be back" or
                "ask when they ll be back" or "ask when to come back")
            {
                string words = StoryEngine.MatchText(request) == "ask when to come back"
                    ? "When should I come back?" : "When will you return?";
                follow = new(scene.Id,$"Ask {person.Name}, “{words}”",Contact:person.Id,Words:words);
                return Arm(book,scene,state,condition with { Fallback=follow },input);
            }
        }
        else
        {
            if (book.FormatVersion >= 21 && FutureCondition(scene,state,clause,request) is { } prospective)
                return Arm(book,scene,state,prospective,input);
            condition = ParseConditions(book,scene,state,clause) ??
                throw new InvalidOperationException("Choose an observable condition.");
        }
        if (book.FormatVersion >= 21 && condition.Kind == "reply")
            return Arm(book,scene,state,condition with { Fallback=FutureAction(scene,request) },input);
        if (StoryEngine.MatchAction(pool,request) is not { } id ||
            pool.FirstOrDefault(a => a.Id == id && !a.IsReaderControl && !a.IsIncidental) is not { } action)
            throw new InvalidOperationException("Name a currently available action for confirmation.");
        follow = new(scene.Id,action.Label,id);
        return Arm(book,scene,state,condition with { Fallback=follow },input);
    }

    private static bool Ready(Reading state,ReaderDirective instruction) =>
        instruction.Watch?.Fallback != null && state.Directives.Exists(d => d.Kind == "ready" &&
            d.ActorId == instruction.ActorId && d.Reference == instruction.Revision && d.Revision <= state.Revision);

    private static bool Refused(Scene scene,Reading before,Reading after,string actor)
    {
        if (before.SceneId != scene.Id || after.SceneId != scene.Id) return false;
        var heard = after.CharacterMemories.Skip(before.CharacterMemories.Count).Where(m => m.CharacterId == scene.ViewpointId &&
            m.SceneId == scene.Id && m.SubjectId == actor && m.Kind == "heard-from").ToArray();
        if (heard.Any(m => StoryEngine.MatchText(m.Item) is "i refuse" or "i decline" or "no deal" or "no" or
            "i won t" or "i decline your offer" or "i refuse to answer")) return true;
        return after.SocialHistory.Skip(before.SocialHistory.Count).Any(s => s.SceneId == scene.Id &&
            (s.ActorId == scene.ViewpointId && s.SubjectId == actor && s.Kind == "question" && s.Response == "refused" &&
                heard.Length > 0 ||
            s.Promise is { Status:"declined" } agreement && agreement.Proposer == scene.ViewpointId &&
                agreement.Audience.Contains(actor) && agreement.Audience.Contains(scene.ViewpointId) &&
                (agreement.Debtor == actor || agreement.Creditor == actor) ||
            s.ActorId == scene.ViewpointId && s.SubjectId == actor && s.Team is { Status:"declined",ProposedBy:var proposer } &&
                proposer == scene.ViewpointId));
    }

    private static string? Confirmable(Scene scene,Reading state,IReadOnlyList<StoryAction> pool,ReaderDirective order)
    {
        if (order.Watch?.Fallback is not { } follow || !follow.Prospective && follow.SceneId != scene.Id) return null;
        if (follow.Contact is { } partner)
            return CharacterDialogue.Partners(scene).Any(p => p.Id == partner && !p.Masked &&
                CharacterReality.ActorPresent(scene,state,p.Id) && CharacterDialogue.CanConvey(scene,scene.ViewpointId,p.Id))
                ? "reader:confirm-speech" : null;
        if (follow.Prospective) return FutureMatch(scene,state,pool,order.Watch)?.Id;
        return pool.FirstOrDefault(a => a.Id == follow.ActionId && a.Label == follow.Label)?.Id;
    }

    internal static Reading AfterSpeech(BookEdition book,Scene scene,Reading before,Reading after)
    {
        if (book.FormatVersion < 20 || before.Directives.Count == 0) return after;
        foreach (var order in Pending(scene,before).Where(d => d.Watch?.Kind is "refusal" or "mention" && !Ready(after,d)))
        {
            if (!Observed(book,scene,before,after,order.Watch!)) continue;
            after = Alert(book,scene,after,Notice(order.Watch!) + " A follow-up is ready for confirmation.");
            after = after with { Directives=[..after.Directives,
                new(after.Revision,order.ActorId,"ready",order.Text) { Reference=order.Revision }] };
        }
        return after;
    }
}
