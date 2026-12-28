using Numa.Core;

namespace Numa.BookStudio;

public sealed partial record CitedSceneWorld
{
    internal const string RealityInstructions = """

        Optionally supply ONE world.reality entry {"basis":"inferred","evidence":{"paragraphId":"...","quote":"..."},
        "rule":{...}} for a connected set of effects supported by the SAME local quotation. Omit unsupported arrays,
        later facts and private information in outward gestures. Use only supplied participant IDs. For actionId use
        an exact existing choice label that keeps the reader here. At most five effects, each text under 180 characters,
        written in the manuscript language. If unclear omit reality. Available rule arrays:
        - identities: {"observerId":"...","subjectId":"...","name":"known as","mode":"uncertain"}.
          Use mistaken, uncertain, disguised or transformed for an evidenced alternate appearance. Include only names
          this observer could use. A second entry can replace it with mode recognized and when:{key,state:"confirmed"}.
        - impressions: {"key":"...","observerId":"...","kind":"clue","text":"what this observer notices",
          "actionId":"...","sense":"sight","retentionMinutes":5}. Omit action for first arrival, retention if unknown.
          Other kinds are dream, illusion, recollection and impression. Optional interpretation records a misreading.
          A correctionKey points to another observed clue. Set shareable only for a public clue that can be reported.
        - deductions: {"key":"...","actorId":"...","clues":["...","..."],"hypothesis":"tentative wording",
          "conclusion":"substantiated wording"}. Require two independent observed clues for proof. A premise can
          use an earlier deduction by the same actor. Optional alternativeClues gives other sufficient sets of
          independent clues. Never reuse the same underlying evidence to support itself.
        - dispositions: {"actorId":"...","key":"...","kind":"fear","quiet":"...","strong":"...","threshold":2,
          "experiences":[{"actionId":"...","delta":1}],"decayMinutes":5}. Use emotion, attachment, interest, aversion,
          boundary or preference for other changes. Infer no fixed decay without evidence. Use a scale of zero to ten.
        - gates: {"actionId":"...","requires":{"key":"...","state":"strong"}} checks this viewpoint's evidence
          (observed, tentative, confirmed, quiet, strong, agreed or divided). Preserve an unguarded path.
        - groups: {"key":"...","interest":"shared aim","members":["...","..."],"supportKey":"...","quorum":2,
          "agreed":"...","divided":"..."}. Each member needs their own disposition with supportKey.
        - reports: {"key":"shareable clue key","fromId":"...","toId":"...","delay":2,"report":"attributed report"}.
          Never initiate a report for the viewpoint. Use the same key for each link. Omit unsupported timings.
        - reasoning: {"actorId":"...","approach":"private approach","speech":"audible style","emotionalVocabulary":["..."]}.
        - subtext: {"conversation":"existing social conversation key","intention":"hidden purpose","cue":"observable gesture"}.
          A when condition belongs to the first speaker. To let the viewpoint notice or misread a gesture,
          set observation to a viewpoint clue key with the exact cue as text and matching sense. Omit its
          actionId. This clue requires the actual exchange. Give a mistaken interpretation independent
          evidence for a correction. Never equate a gesture or a listener's guess with the hidden purpose.
        - encounters: {"key":"...","actorId":"...","kind":"interrupt","description":"visible result","actionId":"..."}.
          Use enter, exit, background or interrupt. The first enter implies absence until that event. A supported
          afterMinutes can replace actionId. Do not speak or act for the reader, or add new people.
        """;

    internal const string RealityReview = """

        Check the character experience rules against the single cited instant. Verify each perspective, appearance,
        access to evidence, inference, memory duration, emotional change, audience, speech, private intention and
        movement. Reject disclosures in labels, descriptions, responses and gestures. Dreams, reports and opinions
        cannot independently prove an inference. Reject speculative identities, motives, group membership and timing.
        """;

    private CharacterRealityRules? PublishReality(Func<string,string> action)
    {
        if (Reality?.Rule is not { } r) return null;
        return r with
        {
            Impressions=r.Impressions.Select(i=>i.ActionId==null ? i : i with { ActionId=action(i.ActionId) }).ToArray(),
            Dispositions=r.Dispositions.Select(d=>d with { Experiences=d.Experiences.Select(e=>
                e with { ActionId=action(e.ActionId) }).ToArray() }).ToArray(),
            Gates=r.Gates.Select(g=>g with { ActionId=action(g.ActionId) }).ToArray(),
            Encounters=r.Encounters.Select(e=>e.ActionId==null ? e : e with { ActionId=action(e.ActionId) }).ToArray()
        };
    }

    private bool RetainReality(Func<string,bool> exists) => Reality?.Rule is { } r &&
        r.Impressions.All(i=>i.ActionId==null || exists(i.ActionId)) &&
        r.Dispositions.All(d=>d.Experiences.All(e=>exists(e.ActionId))) &&
        r.Gates.All(g=>exists(g.ActionId)) && r.Encounters.All(e=>e.ActionId==null || exists(e.ActionId)) &&
        (r.Subtext.Count==0 || Social?.Retain(exists)==true);

    internal IEnumerable<(string Label,string Description)> ReviewReality(IReadOnlyDictionary<string,string>? names=null)
    {
        if (Reality?.Rule is not { } r) yield break;
        string Name(string id) => names?.GetValueOrDefault(id) ?? id;
        foreach (var i in r.Identities) yield return ($"{Name(i.ObserverId)} sees {Name(i.SubjectId)} · {i.Mode}",i.Name);
        foreach (var i in r.Impressions) yield return ($"{Name(i.ObserverId)} · {i.Kind} · {i.Key}",
            string.Join(" · ",new[]{ i.ActionId,i.Text,i.Interpretation,i.RetentionMinutes is int minutes ? $"{minutes} min" : null }.OfType<string>()));
        foreach (var d in r.Deductions) yield return ($"{Name(d.ActorId)} · {d.Key} · " +
            string.Join(" / ", (d.AlternativeClues ?? []).Prepend(d.Clues).Select(route=>string.Join(", ",route))),
            string.Join(" → ",new[]{ d.Hypothesis,d.Conclusion,d.Refutation }.OfType<string>()));
        foreach (var d in r.Dispositions) yield return ($"{Name(d.ActorId)} · {d.Kind} · {d.Key}",
            $"{d.Quiet} → {d.Strong} · {string.Join(", ",d.Experiences.Select(e=>$"{e.ActionId} ({e.Delta:+0;-0})"))}");
        foreach (var c in r.Calculations ?? []) yield return ($"{Name(c.ActorId)} · {c.Key}",
            $"{c.Left.Clue} ({c.Left.Unit}) · {c.Operation} · {c.Right.Clue} ({c.Right.Unit}) → {c.Result}");
        foreach (var claim in r.Claims ?? []) yield return ($"{Name(claim.ActorId)} · {claim.Source}",
            string.Join(" · ",claim.Assertions.Select(a=>a.Text)));
        foreach (var g in r.Groups) yield return ($"{g.Key} · {string.Join(", ",g.Members.Select(Name))}",
            $"{g.Interest} · {g.Quorum} · {g.Agreed} / {g.Divided}");
        foreach (var l in r.Reports) yield return ($"{Name(l.FromId)} → {Name(l.ToId)} · {l.Delay} min",l.Report);
        foreach (var m in r.Reasoning) yield return (Name(m.ActorId),
            string.Join(" · ",new[]{m.Approach,m.Speech,m.FavouredHypothesis}.OfType<string>().Concat(m.EmotionalVocabulary)));
        foreach (var s in r.Subtext)
            yield return (s.Conversation,$"Private purpose · {s.Intention} · {s.Sense} cue · {s.Cue}"+
                (s.Observation==null ? "" : $" · On delivery · {s.Observation}"));
        foreach (var e in r.Encounters) yield return ($"{Name(e.ActorId)} · {e.Kind} · {e.ActionId ?? $"{e.AfterMinutes} min"}",e.Description);
        foreach (var g in r.Gates) yield return (g.ActionId,$"{g.Requires.Key} · {g.Requires.State}");
    }
}
