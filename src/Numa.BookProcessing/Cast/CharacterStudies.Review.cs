namespace Numa.BookStudio;

internal static partial class CharacterStudies
{
    // Validate a reopened or edited draft using the same evidence and direction rules as generation.
    internal static List<string> Problems(StudioDraft draft, ImportedBook source)
    {
        if (draft.Cast == null || !draft.Cast.Any(c => c?.Study != null) && draft.Literary?.Outlook == null)
            return draft.Literary?.Influence == null ? [] : ["Social influence requires an approved character study."];
        if (draft.Literary is not { Observations.Count: > 0 } ||
            draft.Cast.Any(c => c?.Id == null || c.Name == null || c.Aliases == null || c.Aliases.Contains(null!)))
            return ["Character studies require the current cast and a cited reading."];
        var timelines = Timelines(draft,source,default);
        var citations = draft.Literary.Influence != null || draft.Literary.Outlook != null || draft.Cast.Any(c => c.Study?.Debate != null)
            ? EditionCompiler.UnambiguousSources(draft.Literary).Select(o => o.Evidence).ToHashSet() : [];
        var problems = new List<string>();
        foreach (var actor in draft.Cast)
        {
            if (actor.Study is not { } study) continue;
            if (!timelines.TryGetValue(actor.Id, out var timeline) || study.Version is < 1 or > CausalVersion ||
                (study.Version >= DebateVersion) != (study.Debate != null) ||
                study.ReadMoments != timeline.Moments.Length || study.AvailableMoments != timeline.Available ||
                study.Findings is not { Count: <= FindingLimit } || study.Findings.Any(f => f?.Evidence == null ||
                    study.Version == 1 && f.Aim != null || study.Version < PerspectiveVersion && f.Perspective != null))
            {
                problems.Add($"Recheck the character evidence for {actor.Id}.");
                continue;
            }
            int Index(StudioEvidence evidence) =>
                Array.FindIndex(timeline.Moments, moment => moment.Observation.Evidence == evidence) + 1;
            var claims = study.Findings.Select(f => new Claim(actor.Id,Index(f.Evidence),f.Aspect,f.Basis,f.Statement,
                f.Toward,f.Earlier == null ? null : Index(f.Earlier),f.Aim) { Perspective=f.Perspective }).ToList();
            try
            {
                Validate(claims,timelines);
                var canonical = claims.OrderBy(c => c.Source).Select(c => Resolve(timeline,c));
                if (!canonical.SequenceEqual(study.Findings))
                    problems.Add($"Check the order, chapters and observers in {actor.Id}’s study.");
                else if (study.Debate is { } debate && !ValidDebate(study,debate,timeline,citations,source.Sha256))
                    problems.Add($"Recheck the opposing evidence and decisions for {actor.Id}.");
            }
            catch (InvalidDataException ex) { problems.Add($"Check {actor.Id}’s study. {ex.Message}"); }
        }
        if (problems.Count == 0 && draft.Literary.Influence is { } influence &&
            !ValidInfluence(influence,source.Sha256,timelines,citations,draft.Literary))
            problems.Add("Recheck the participants, chronology and citations in the social influence study.");
        if (problems.Count == 0 && draft.Literary.Outlook is { } outlook &&
            !ValidOutlook(outlook,source.Sha256,timelines,citations))
            problems.Add("Recheck the observers, subjects and quotations for character outlook.");
        return problems;
    }

    // A writer can consider a type of pressure at the exact focus. The interpretation, the wider
    // timeline and the fact of any later change stay out of both the scene prompt and the reader.
    internal sealed record Pressure(string Aspect, string? Toward, string Quote);

    internal static Pressure[] AtFocus(CastProfile actor, AdaptedScene scene)
    {
        if (actor.Study == null || actor.Id != scene.Viewpoint || scene.Evidence.FirstOrDefault() is not { } focus) return [];
        return UsableFindings(actor.Study).Where(f => f.ActorObserved && f.Basis is "source" or "inference" &&
                f.Aspect is "desire" or "fear" or "boundary" or "loyalty" or "trigger" or "attitude" &&
                f.Chapter == scene.Chapter && f.Evidence.ParagraphId == focus.ParagraphId &&
                (f.Toward == null || scene.Present.Contains(f.Toward)) &&
                focus.Quote.Contains(f.Evidence.Quote,StringComparison.Ordinal) &&
                scene.Passage.Contains(f.Evidence.Quote,StringComparison.Ordinal))
            .Select(f => new Pressure(f.Aspect,f.Toward,f.Evidence.Quote)).Distinct().Take(3).ToArray();
    }

    internal const string SceneDirection = """
        A pressure lists one possible angle for this actor's choice and words already in the focus.
        For example, a boundary could make refusing or asking for terms matter. Show the difference
        through a concrete, locally possible act. Toward is the other person in that direction only.
        Reject assumptions about somebody else's intent or knowledge. Ignore a pressure unless its
        quoted words in this scene support it. Never recite editorial categories as character traits.
        """;

    private const string Interpret = """
        NUMA_CHARACTER_STUDIES. Read each actor's moments in order, then reread earlier events in light of
        later evidence. Write concise private editorial judgments in the manuscript language. Consider
        desires, fears, moral boundaries, private intentions, competing loyalties, triggers, directional
        attitudes, willingness to manipulate, deceive, help or interfere, and capacity to change.
        Identify competing accounts, misconceptions and delayed recognition. Separate knowing a fact,
        believing it and choosing to reveal it to someone else. Attribute each separately at its own
        source. A recipient, a bystander and the reader do not automatically share the speaker's knowledge.
        Do not backdate an admission or imply foreknowledge. Link an earlier clue to a later explanation
        with earlier on the LATER finding. Compare actions involving the same people when a relationship
        changes. Leave unsupported facets absent. Do not invent biography or generalize an isolated act.
        Return {"findings":[{"actor":"actor ID","source":2,"aspect":"attitude","toward":"other ID",
        "statement":"short qualified statement","basis":"inference","earlier":1}]}.
        Maximum 18 rows TOTAL, each statement at most 240 characters. Prefer the strongest evidence
        and meaningful changes. Use an empty list when appropriate. Source numbers are per actor.
        Use only these aspects: desire, fear, boundary, intention, loyalty, trigger, attitude, manipulate,
        deceive, help, interfere, change, belief, knowledge, disclosure, conflict. One finding per actor,
        source, aspect and direction. Toward must be an ID from others at that moment and is REQUIRED
        for attitude, manipulate, deceive, help, interfere and disclosure. Omit otherwise if unnecessary.
        Earlier (optional except for change and conflict) is a smaller source number with the same
        counterpart if supplied. Use belief and knowledge only for observed=true. Knowledge requires
        explicit source evidence beyond a belief. Basis source for explicit text, inference for an
        interpretation, hypothesis when uncertain. Never increase the certainty of the cited evidence.
        For a directed finding supported by one current source moment, optionally include "aim":
        protect (keep something private), probe (find out what the other person knows), support
        (invite them to talk), distance (end an approach), or verify (ask for supporting evidence).
        Include it ONLY when the local exchange demonstrates that conversational objective. Omit for
        knowledge, belief, disclosure, earlier links, hypotheses and non-source moments. An aim never
        asserts trust, promises help, grants access or establishes knowledge.
        """;

    private const string Critique = """
        NUMA_CHARACTER_EVIDENCE_REVIEW. Independently check each finding against this actor's supplied
        quotes. Check its direction, prior evidence, certainty and who can actually know what by then.
        Compare competing accounts. Reject hindsight, invented motives, unsupported implications,
        confusion between observed conduct and private thought, and interpretations that equate an
        ambiguous name with a different person. Reject a claim about a whole life from one encounter.
        A late disclosure might confirm earlier suspicion, but only the later source confirms it.
        Reject a finding whose aim lacks direct support in the exchange with that exact counterpart.
        Treat hints of a possible response as uncertain. Never grant a private stance from later evidence.
        Return {"accepted":[1],"uncertain":[2]} using one-based row numbers of the combined findings
        list, once at most. Keep supported rows in accepted. Use uncertain for plausible but tentative
        interpretations. Omit rejected rows from both arrays. Either or both arrays can be empty.
        """;
}
