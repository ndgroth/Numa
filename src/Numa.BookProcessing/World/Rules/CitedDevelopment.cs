using System.Text.Json.Serialization;
using Numa.Core;

namespace Numa.BookStudio;

public sealed record ScenePlan(string ActorId, int Delay, IReadOnlyList<PlanOption> Options);
public sealed record PlanOption(string Intention, string Observation, string? WhenEnvironment = null,
    string? AfterDevelopment = null)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Initiative? Initiative { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public StrategyStep? Strategy { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PlanForecast? Forecast { get; init; }
}

public sealed partial record CitedSceneWorld
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<CitedWorldRule<DevelopmentTrack>>? Development { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<CitedWorldRule<ScenePlan>>? Plans { get; init; }
    [JsonIgnore]
    public bool HasDevelopment => Development is { Count: > 0 } || Plans is { Count: > 0 };
    [JsonIgnore]
    public bool HasForecast => Plans?.Any(plan => plan.Rule.Options.Any(option => option.Forecast != null)) == true;
    [JsonIgnore]
    public bool HasInitiatives => Plans?.Any(plan => plan.Rule.Options.Any(option => option.Initiative != null)) == true;
    [JsonIgnore]
    public bool HasMotiveRules => Plans?.Any(plan => plan.Rule.Options.Any(option => option.Forecast?.Interprets == true)) == true ||
        Social?.Conversations.Any(c => c.Rule.Motive != null) == true;
    internal bool OnlyPlans => NoWorld && Development == null && Plans is { Count: > 0 };

    internal const string DevelopmentInstructions = """

        Two more optional arrays inside world use the same local citation, basis and eight-entry budget.
        * development: a rule is {"key":"short stable subject","kind":"ability","initial":0,"threshold":2,
          "experiences":[{"actionId":"exact local choice label","delta":1}],"before":[],"after":[],
          "below":"what the actor can or expects to do now","atOrAbove":"what changes after enough experience"}.
          Choose the subject and both short, private responses in the manuscript's language from evidence here.
          Use ability for instruction, practice, gains or losses. For confidence, expectation or habit use only
          steps of 1 or -1 and require repeated experiences for a new pattern. Levels range from 0 to 10.
          Learned routines never establish desire, permission or identity. Do not equate compliance or
          pressure with confidence. Keep separate keys for different subjects or circumstances.
          For an established subject in developmentContext.previous, reuse its exact key, kind, initial level
          and threshold. A later scene may check that subject without offering more experiences.
          before and after contain exact existing choice labels feasible only below or at/above the threshold.
          Do not block the experience needed to learn. Keep an unguarded way forward.
          For an ability that depends entirely on holding specific equipment, set equipmentId to its local
          ID, initial to 0 and omit experiences. Never propose condition. Omit actorId for the viewpoint.
          Only use a different actorId for one of the listed observers who receives a direct account or witnesses
          the choice, and omit before and after for that observer.
        * plans: a rule is {"actorId":"another present participant","delay":5,"options":[
          {"intention":"private reason for the action","whenEnvironment":"fog","observation":"observable result"},
          {"intention":"private reason for the fallback","observation":"observable result"}]}.
          An independent actor chooses the first feasible option after this many story minutes from arrival.
          Use 2 to 4 distinct alternatives, one plan per actor. Require a supported local contingency for
          each except the final fallback, either whenEnvironment as in blockedBy, or afterDevelopment naming
          a development key for this actor here. Report only outward evidence left at this site, never a thought,
          private cause, conversation or untracked change of ownership. Use only a source-backed duration,
          goal and feasible actions. Omit when unsupported.
          If the cited passage explicitly supports competing priorities, each option may instead include
          "forecast":{"outcomes":[{"priority":"a named motive","weight":2,"value":3,"likelihood":75}]}.
          Use only when the exact evidence quote also appears in the displayed scene. Give all options
          forecasts, using a consistent importance from 1 to 10 for each priority, a signed benefit or
          cost from -100 to 100 excluding zero and the actor's estimated chance from 1 to 100. One may
          include "reaction":{"subjectId":"another local participant","response":"expected response",
          "trustEffect":2} on an outcome when this actor's trust affects the prediction. Keep the impact
          per unit of trust between -10 and 10. Several options can then be feasible at once. Omit
          conditional beliefs, waitMinutes and situation tests on generated forecasts.
        """;

    internal const string DevelopmentReview = """

        Verify the cited learning, loss, actor, equipment and each feasible choice. Check the actor
        actually receives the experiences, a pattern takes repetition, and the threshold is attainable.
        Distinguish noticing a gesture from hearing its words. A fragment cannot establish the whole event.
        Check each independent plan's timing, conditions, private motives and different observable results
        at this site. Check that forecast priorities and relative values suit this actor's own evidence.
        Treat predictions as fallible. Reject unsupported skills, invented conditions and private disclosures.
        """;

    internal IEnumerable<StoryEventRule> Events(AdaptedScene scene,string sceneId)
    {
        foreach (var (index,cited) in (Plans ?? []).Index())
        {
            var plan = cited.Rule;
            var id = $"{sceneId}.plan.{index+1}";
            if (!scene.Present.Contains(plan.ActorId))
                throw new InvalidDataException($"The actor in '{id}' must be present.");
            foreach (var (i,option) in plan.Options.Index())
                yield return new($"{id}.{i+1}",null,plan.ActorId,sceneId,option.Intention)
                {
                    PlanId=id, OnEntry=[sceneId], Delay=plan.Delay, WhenEnvironment=option.WhenEnvironment,
                    AfterDevelopment=option.AfterDevelopment, Discoveries=[new(sceneId,option.Observation)],
                    Forecast=option.Forecast, Strategy=option.Strategy, Initiative=option.Initiative,
                    Evidence=option.Forecast == null && option.Strategy == null && option.Initiative == null ? null : cited.Evidence.Quote
                };
        }
    }

    internal IEnumerable<string> DevelopmentText() => (Development ?? [])
        .SelectMany(c=>new[] { c.Rule.Below,c.Rule.AtOrAbove })
        .Concat((Plans ?? []).SelectMany(c=>c.Rule.Options.SelectMany(o=>new[] { o.Intention,o.Observation })))
        .Concat((Plans ?? []).SelectMany(c => c.Rule.Options).SelectMany(o => o.Forecast?.Outcomes ?? [])
            .SelectMany(effect => new[] { effect.Priority, effect.Reaction?.Response }).OfType<string>());

    internal string? DevelopmentProblem(AdaptedScene scene, IEnumerable<SceneChoice> choices,
        Func<string,bool> localItem, bool proposal)
    {
        if (Development is { Count: 0 or > 12 } || Plans is { Count: 0 or > 4 })
            return "Use at most twelve development tracks and four plans, omitting empty arrays.";
        if (!HasDevelopment) return null;
        var labels = choices.Select(c=>c.Label).ToHashSet(StringComparer.Ordinal);
        var keys = new HashSet<(string,string)>();
        foreach (var (track,_,_) in Development ?? [])
        {
            var actor = track.ActorId ?? scene.Viewpoint;
            if (!track.IsValid || !keys.Add((actor,track.Key)) ||
                actor != scene.Viewpoint && (!scene.Present.Contains(actor) || track.Before.Count + track.After.Count != 0) ||
                !track.Before.Concat(track.After).Concat(track.Experiences.Select(e=>e.ActionId)).All(labels.Contains) ||
                track.EquipmentId is { } id && (!localItem(id) || proposal && track.BlockedCondition is { } blocked &&
                    !Exposures.Any(e=>e.Rule.ItemId == id && e.Rule.Condition == blocked)) ||
                proposal && (track.Condition != null || actor != scene.Viewpoint &&
                    !scene.Participants.Any(p=>p.PersonId == actor && p.ObservesActions)))
                return "Development needs a distinct local subject, known experiences, a supported dependency and exact choice labels.";
            if (CharacterGrowth.PracticeProblem(track,scene.Viewpoint,scene.Passage,
                id=>choices.FirstOrDefault(c=>c.Label==id)?.Outcome) is {} problem) return problem;
        }
        var actors = new HashSet<string>();
        foreach (var (plan,_,evidence) in Plans ?? [])
        {
            if (plan.ActorId == scene.Viewpoint || !scene.Present.Contains(plan.ActorId) || !actors.Add(plan.ActorId) ||
                plan.Delay is < 1 or > 525600 || plan.Options is not { Count: >= 2 and <= 4 } ||
                plan.Options.Any(o => o == null || !StudioSource.Short(o.Intention,300) ||
                    !StudioSource.Short(o.Observation,300) || o.Intention == o.Observation ||
                    o.Intention.Any(char.IsControl) || o.Observation.Any(char.IsControl) ||
                    o.WhenEnvironment != null && !EnvironmentCondition.KnownKind(o.WhenEnvironment) ||
                    o.AfterDevelopment != null && !keys.Contains((plan.ActorId,o.AfterDevelopment))) ||
                plan.Options.All(o => o.Forecast == null && o.Strategy == null && o.Initiative == null) &&
                    plan.Options.DistinctBy(o=>(o.WhenEnvironment,o.AfterDevelopment)).Count() != plan.Options.Count ||
                plan.Options.DistinctBy(o=>o.Observation).Count() != plan.Options.Count ||
                plan.Options[^1] is not { WhenEnvironment:null, AfterDevelopment:null })
                return "Each independent plan needs a different present actor, a delay, distinct feasible responses and a final fallback.";
            if (plan.Options.Any(o => o.Initiative != null) &&
                (proposal || !scene.Passage.Contains(evidence.Quote, StringComparison.Ordinal) ||
                    plan.Options.Any(o => o.Initiative == null || o.Initiative.MessageId != null)))
                return "An autonomous plan needs reviewed evidence and a supported opportunity for each option.";
            if (plan.Options.Any(o => o.Strategy != null) &&
                (proposal || evidence.Quote.Length < 3 || !scene.Passage.Contains(evidence.Quote, StringComparison.Ordinal) ||
                    plan.Options.Any(o => o.Strategy?.DelegateTo != null)))
                return "A strategy needs a reviewed local citation. Delegation requires an authored exchange.";
            if (plan.Options.All(o => o.Forecast == null)) continue;
            if (PlanForecast.Problem(plan.Options.Select(o => o.Forecast), plan.ActorId,
                    id => id == scene.Viewpoint || scene.Present.Contains(id)) is { } problem) return problem;
            if (evidence.Quote.Length < 3 || !scene.Passage.Contains(evidence.Quote, StringComparison.Ordinal) ||
                plan.Options.Any(o => o.Forecast!.WaitMinutes != null || o.Forecast.Evidence != null ||
                    proposal && o.Forecast.Outcomes.Any(effect => effect.Learning != null || effect.Motive != null || effect.Belief != null ||
                        effect.Estimate != null || effect.Situation != null)))
                return "A forecast needs a citation in the played scene and locally supported priorities.";
        }
        return null;
    }

    private IEnumerable<(string Label,string Description,string Basis,StudioEvidence Evidence)> ReviewDevelopment(
        AdaptedScene scene, Func<string,string> item, IReadOnlyDictionary<string,string>? names)
    {
        string Name(string id) => names?.GetValueOrDefault(id) ?? id;
        foreach (var (track,basis,evidence) in Development ?? [])
        {
            var parts = new List<string> { $"{track.Initial} → {track.Threshold}",track.Below,track.AtOrAbove };
            parts.AddRange(track.Experiences.Select(e=>$"{e.ActionId} ({e.Delta:+0;-0})"));
            if (track.Adaptation is {} schedule)
            {
                parts.Add($"Practice at least {schedule.MinimumSpacing} minutes apart");
                parts.Add($"One step fades every {schedule.RelaxEvery} min · retain {schedule.Retained}");
                if (schedule.Encounter!=null) parts.Add($"Once in {schedule.Encounter}");
                if (schedule.Cue!=null) parts.Add($"{schedule.Sense ?? "Personal action"} · {schedule.Cue}");
                parts.Add(schedule.Evidence);
            }
            if (track.EquipmentId is { } id) parts.Add(item(id));
            if (track.BlockedCondition is { } condition) parts.Add($"Blocked when {condition}");
            if (track.Condition is { } required) parts.Add(required.SituationId);
            parts.AddRange(track.Before.Select(s=>$"Before · {s}"));
            parts.AddRange(track.After.Select(s=>$"After · {s}"));
            yield return ($"{Name(track.ActorId ?? scene.Viewpoint)} · {track.Kind} · {track.Key}",
                string.Join(" · ",parts),basis,evidence);
        }
        foreach (var (plan,basis,evidence) in Plans ?? [])
        foreach (var option in plan.Options)
        {
            var priorities = option.Forecast == null ? "" : " · " + string.Join(", ", option.Forecast.Outcomes.Select(
                effect => $"{effect.Priority} × {effect.Weight} ({effect.Value:+0;-0} at {effect.Likelihood}%)"));
            if (option.Strategy is { } step)
                priorities += $" · {step.Key} · {step.From} → {step.To} · cost {step.Cost} of {step.Budget}";
            if (option.Initiative is { } initiative)
            {
                priorities += $" · value {initiative.Value}, cost {initiative.Cost}, disclosure {initiative.DisclosureCost}";
                if (initiative.Inquiry is { } inquiry)
                    priorities += $" · {inquiry.Question} · " + (inquiry.SourceId is { } contact ?
                        $"ask {Name(contact)}" : $"{inquiry.Sense} · {inquiry.Observation}");
            }
            yield return ($"{Name(plan.ActorId)} · {plan.Delay} min · {option.WhenEnvironment ?? option.AfterDevelopment ?? "fallback"}",
                $"{option.Intention} → {option.Observation}{priorities}",basis,evidence);
        }
    }
}
