using Numa.Core;

namespace Numa.BookStudio;

// Evidence counts rather than a model's opinion of its own work. Keep source
// text, draft IDs and private interpretations out of the reader summary.
public sealed record IntelligenceMeasure(string Dimension, int Passed, int Total, string Evidence, string NextCheck,
    bool Sample = false)
{
    public int? Percent => Total == 0 ? null : (int)Math.Round(100d*Passed/Total);
    public string Confidence => Total==0 ? "Unmeasured" : !Sample ? "Full count" :
        Total<5 ? "Small sample" : Total<25 ? "Limited sample" : "Larger sample";
}

public sealed record IntelligenceReport(int Version, IReadOnlyList<IntelligenceMeasure> Measures,
    IReadOnlyList<ReaderTrial> Trials, int CosmeticPairs, int InconclusivePairs)
{
    public int UnverifiedGroups { get; init; }
    public int UnverifiedReadings { get; init; }
    public int UnverifiedHistories { get; init; }
    public int PartialGroups { get; init; }
    public int RejectedLinks { get; init; }
    public int PartialPasses { get; init; }
    public int RejectedFindings { get; init; }
    public int InvalidContinuations { get; init; }

    internal static async Task<IntelligenceReport> MeasureAsync(StoryPackage package, StudioDraft draft,
        EditionPlaytestReport report, CancellationToken token)
    {
        var trials = await VirtualReaders.TryApproachesAsync(package,token);
        var reading = draft.Literary!;
        var cast = draft.Cast.Where(c=>c.Id!=FullBookCompiler.BaselineId).ToArray();
        var usable = cast.Select(c => CharacterStudies.UsableFindings(c.Study).ToArray()).ToArray();
        var observations = reading.Observations.Where(o=>o.Kind is "belief" or "revelation").ToArray();
        var reviewed = usable.SelectMany(rows => rows).Where(f=>f.Aspect is "knowledge" or "disclosure" or "belief")
            .Select(f=>f.Evidence).ToHashSet();
        var perspectives = PerspectiveCoverage(package.Book,cast);
        var characterScenes = draft.Scenes.Where(s=>s.Viewpoint!=FullBookCompiler.BaselineId).ToArray();
        var changes = report.ChoiceComparisons;
        int cosmetic = changes.Count(c=>c.Effect is "same ending" or "no observed difference");
        int inconclusive = changes.Count(c=>c.Effect=="no common onward choice");
        var threads = report.ThreadDecisions;
        var active = trials.Where(t=>t.Turns>0 || t.Failure!=null).ToArray();
        var paths = report.VirtualReaders?.Paths.Where(p=>p.Mode=="offline" && p.Status!="skipped").ToArray() ?? [];
        var exercised = paths.SelectMany(p=>p.Steps).Select(s=>s.SceneId).ToHashSet(StringComparer.Ordinal);
        var voice = paths.Select(p=>p.Evaluation?.Voice).OfType<VoiceReview>().ToArray();
        var narrative = package.Book.Scenes.Where(s=>!s.Ending && !PovChoices.IsPicker(package.Book,s)).ToArray();
        var relationshipEvidence = reading.Observations.Where(o=>o.Kind=="relationship").Select(o=>o.Evidence).Distinct().ToArray();
        var directed = usable.SelectMany(rows => rows).Where(f=>f.Toward!=null).Select(f=>f.Evidence).ToHashSet();
        var measures = new List<IntelligenceMeasure>
        {
            new("Manuscript coverage",reading.ReviewedWindows,reading.Windows,"Text windows read",
                "Resume missing passages and inspect rejected quotations."),
            new("Cast identification",cast.Count(c=>c.CastObservations.Count>0),cast.Length,"Cast profiles with attributed observations",
                "Resolve unlinked roles against the manuscript."),
            new("Character psychology",usable.Count(rows => rows.Length > 0),cast.Length,"Profiles with independently reviewed findings",
                "Check the motives of characters with little direct evidence."),
            DebateCoverage(cast),
            new("Relationships",relationshipEvidence.Count(directed.Contains),relationshipEvidence.Length,"Relationship passages with directed findings",
                "Check who acted toward whom and whether the feeling was mutual."),
            new("Knowledge and disclosure",observations.Count(o=>reviewed.Contains(o.Evidence)),
                observations.Length,"Belief and revelation passages linked to a character study",
                "Distinguish a private discovery from a later disclosure."),
            AttributedCoverage(reading,cast),
            perspectives,
            new("World preparation",draft.Scenes.Count(s=>s.WorldPrepared && string.IsNullOrEmpty(s.WorldPreparationNote)),
                draft.Scenes.Count,"Scenes with a prepared world and no review note",
                "Inspect uncertain places, resources and schedules."),
            new("Consequences",threads?.Trials.Count(t=>t.Result=="verified") ?? 0,threads?.Trials.Count ?? 0,
                "Sampled follow-ups verified after pursuing and skipping a decision",
                "Check the causal link and whether the route was reached.",true),
            new("Alternative routes",characterScenes.Count(s=>s.Choices.Count(c=>!c.Local && !c.OptionalInteraction)>=2),
                characterScenes.Length,"Character scenes with two or more authored onward options",
                "Check both choices at the same visit in Play edition."),
            new("Alternative histories",report.Histories?.Verified ?? 0,report.Histories?.Proposed ?? 0,
                "Proposed histories whose commitment, withdrawal and conditional endings played correctly",
                "Check whether the chosen viewpoint can reach the original decision.",true),
            new("Reconstruction coverage",(report.Histories?.PlannedSections ?? 0)-(report.Histories?.UnresolvedSections ?? 0),
                report.Histories?.PlannedSections ?? 0,"Later sections with an approved encounter on the changed path",
                "Check the outline for unsupported viewpoints, skipped groups and unresolved travel."),
            new("Meaningful decisions",changes.Count-cosmetic-inconclusive,changes.Count-inconclusive,
                "Compared pairs changing a route, eligibility, visible conditions or ending",
                "Inspect pairs with only wording changes and try a longer horizon.",true),
            new("Narrative voice",voice.Sum(v=>v.Windows-v.ChangedWindows),voice.Sum(v=>v.Windows),
                "Compared prose windows without a measured style shift",
                "Review cadence and perspective beside the source.",true),
            new("Sensory coverage",narrative.Count(s=>s.Ambience!=null || s.PassageSounds?.Count>0 || s.Image!=null),
                narrative.Length,"Narrative scenes with an image, sound direction or deliberate silence",
                "Check scene-specific sound and artwork placements."),
            new("Replay integrity",active.Count(t=>t.Failure==null),active.Length,"Reader strategies with matching replay and no detected violations",
                "Inspect unavailable choices and lost or invented effects.",true),
            new("Route exploration",narrative.Count(s=>exercised.Contains(s.Id)),narrative.Length,
                "Narrative scenes exercised by offline virtual readers","Try underexplored viewpoints and decisions.",true)
        };
        if (report.Agency is { Version:1 } agency)
            measures.Add(new("Earned decisions",agency.Verified,agency.Compared,
                $"After reloading, one path alone could take a later action. {agency.Suggested} appeared among suggestions. " +
                $"{agency.VerifiedViewpoints} of {agency.ComparedViewpoints} tested viewpoints earned an action.",
                "Play both options from the same visit and check which later action is actually possible.",true));
        if (reading.Influence is { } influence) measures.Add(InfluenceCoverage(influence));
        if (reading.Outlook is { } outlook) measures.Add(OutlookCoverage(outlook));
        if (draft.Initiatives is { } initiatives) measures.Add(InitiativeCoverage(initiatives));
        return new(1,measures,trials,cosmetic,inconclusive)
        {
            UnverifiedGroups=reading.UnverifiedGroups, UnverifiedReadings=reading.Assessment?.Unverified ?? 0,
            UnverifiedHistories=draft.Histories?.InvalidReplies ?? 0,
            PartialGroups=reading.PartialGroups,RejectedLinks=reading.RejectedLinks,
            PartialPasses=reading.Assessment?.PartialPasses ?? 0,RejectedFindings=reading.Assessment?.RejectedFindings ?? 0,
            InvalidContinuations=draft.Histories?.InvalidContinuations ?? 0
        };
    }

    // The report measures the review, not whether a character acted during play.
    internal static IntelligenceMeasure InitiativeCoverage(InitiativeStudy study)
    {
        var evidence = $"Incomplete checks · {study.Incomplete}. Proposed goals · {study.Goals.Count}. " +
            $"Decision makers · {study.Goals.DistinctBy(g => g.ActorId).Count()}. " +
            $"Goals with another contact · {study.Goals.Count(g => g.AlternateId != null)}.";
        var next = "Compare the proposed question with its source. Check what happens when nobody answers and when an answer arrives before the next attempt.";
        if (study.Version >= 2)
        {
            var plans = study.Goals.Select(g => g.Sharing).OfType<SharingPlan>().ToArray();
            evidence += $" Sharing plans · {plans.Length}. Competing loyalties · {plans.Count(p => p.RivalId != null)}. " +
                $"Possible onward reports · {plans.Count(p => p.NextId != null)}.";
            if (plans.Length != 0)
                next += " Check who received the report before it travelled further and how competing loyalties affected the decision.";
        }
        return new("Independent goals",study.Considered-study.Incomplete,study.Considered,evidence,next,true);
    }

    // Count completed reviews separately from retained evidence. A reversal
    // matters even when the first and last observations point the same way.
    internal static IntelligenceMeasure OutlookCoverage(OutlookStudy study)
    {
        int mixed = study.Arcs.Count(a => a.Points.Any(p => p.Delta > 0) && a.Points.Any(p => p.Delta < 0));
        var evidence = $"Incomplete checks · {study.Incomplete}. Character arcs · {study.Arcs.Count}. " +
            $"Cited changes · {study.Arcs.Sum(a => a.Points.Count)}. Arcs with evidence in both directions · {mixed}.";
        return new("Character outlook",study.Considered-study.Incomplete,study.Considered,evidence,
            "Compare the cited passages in order. Check which of them the character actually witnessed on the chosen route.",true);
    }

    // Measure review completion. A single exchange may include a report,
    // initial belief and later doubt. Count its latest response only once.
    internal static IntelligenceMeasure InfluenceCoverage(InfluenceStudy study)
    {
        var responses = study.Episodes.ToLookup(e => e.Outcome);
        var steps = study.Episodes.SelectMany(e => e.Steps).ToLookup(s => s.Kind);
        var trust = steps["trust"].ToLookup(s => s.Witness ?? "direct");
        var followUp = study.FollowUp is { } count ?
            $"Later passages selected · {count.Selected}. Compared twice · {count.Compared}. Findings added · {count.Added}. " : "";
        var indirect = study.Version < 2 ? "" :
            $"Actions suggesting more trust · {trust["conduct"].Count(s => s.Value == "rose")}. " +
            $"Actions suggesting less trust · {trust["conduct"].Count(s => s.Value == "fell")}. " +
            $"Gains from narration alone · {steps["benefit"].Count(s => s.Witness == "narrated")}. ";
        var evidence = $"Selected checks · {study.Incomplete} incomplete. Reviewed attempts · {study.Episodes.Count}. " +
            $"Latest responses · {responses["accepted"].Count()} accepted, {responses["doubted"].Count()} doubted, " +
            $"{responses["rejected"].Count()} rejected, {responses["heard"].Count()} heard only, {responses["unknown"].Count()} unknown. " +
            $"Trust rose · {trust["direct"].Count(s => s.Value == "rose")}. Trust fell · {trust["direct"].Count(s => s.Value == "fell")}. " +
            $"Gains · {steps["benefit"].Count()}. Signs of discovery · {steps["awareness"].Count()}. " +
            $"Reactions to discovery · {steps["adaptation"].Count()}. " + indirect +
            followUp + "Hearing alone leaves belief unknown.";
        return new("Social influence",study.Considered-study.Incomplete,study.Considered,evidence,
            "Compare the intended belief with the recipient’s own words and actions.",true);
    }

    // Completion counts include an explicit judgment of uncertainty. A failed
    // check has no judgment and must never increase the completed count.
    internal static IntelligenceMeasure DebateCoverage(IEnumerable<CastProfile> cast)
    {
        var studies = cast.Select(c => c.Study).OfType<CharacterStudy>().Where(s => s.Debate != null).ToArray();
        var debates = studies.Select(s => s.Debate!).ToArray();
        int considered = debates.Sum(d => d.Considered), incomplete = debates.Sum(d => d.Unverified);
        var decisions = debates.SelectMany(d => d.Challenges).ToLookup(c => c.Decision);
        var assessments = studies.SelectMany(s => s.Debate!.Challenges.Select(c => CharacterStudies.ReviewedCause(s,c)))
            .OfType<CausalAssessment>().ToArray();
        // A contradiction and physical impossibility can describe the same
        // conclusion. Count them separately from review completion.
        var causalSummary = assessments.Length == 0 ? "" :
            $" Causal assessments · {assessments.Length}. Contradictions · {assessments.Count(a => a.Effect == "contradicts")}. " +
            $"Weakened conclusions · {assessments.Count(a => a.Effect == "undermines")}. " +
            $"Impossible at the time · {assessments.Count(a => a.Feasibility == "impossible")}.";
        return new("Competing interpretations",considered-incomplete,considered,
            considered == 0 ? "No character findings selected for a second reading." :
                "Checks completed for selected findings. Challenged interpretations · " +
                $"{decisions["upheld"].Count()} upheld · {decisions["changed"].Count()} valid at the time · " +
                $"{decisions["withheld"].Count()} withheld · {decisions["uncertain"].Count()} uncertain. " +
                $"Incomplete checks · {incomplete}." + causalSummary,
            "Compare the original and opposing evidence in the character study before relying on the interpretation.");
    }

    // A perfect retention count can still conceal a sparse first reading.
    // Count source passages once, even when they support several distinct acts.
    internal static IntelligenceMeasure AttributedCoverage(LiteraryReading reading,IReadOnlyList<CastProfile> cast)
    {
        var names = ManuscriptCast.UniqueNames(cast);
        var approved = cast.SelectMany(c => CharacterStudies.UsableFindings(c.Study).Where(f => f.Perspective != null)
            .Select(f => (c.Id,f.Evidence))).ToHashSet();
        int total = 0, matched = 0;
        foreach (var item in EditionCompiler.UnambiguousSources(reading))
        {
            if (item.Observer == null || item.Importance < 2 || item.Evidence.Quote.Length < 8 ||
                !names.TryGetValue(StudioSource.Key(item.Observer),out var person)) continue;
            total++;
            if (approved.Contains((person.Id,item.Evidence))) matched++;
        }
        return new("Viewpoint evidence",matched,total,
            "Important passages with an identified observer and an approved perspective, out of all such attributed passages",
            "Inspect missing observations. Some passages describe events without establishing a thought or disclosure.");
    }

    internal static IntelligenceMeasure PerspectiveCoverage(BookEdition book,IEnumerable<CastProfile> cast)
    {
        var approved = cast.SelectMany(c => CharacterStudies.UsableFindings(c.Study).Where(f => f.Perspective != null)
            .Select(f => (c.Id,f.Chapter,f.Perspective!.Kind,f.Perspective.Topic,f.Evidence.Quote,f.Toward))).ToHashSet();
        int total = approved.Count;
        if (total != 0)
            foreach (var scene in book.Scenes)
            foreach (var entry in scene.Perspectives)
                approved.Remove((scene.ViewpointId,scene.Chapter,entry.Kind,entry.Topic,entry.Quote,entry.TowardId));
        return new("Character perspectives",total-approved.Count,total,
            "Approved observations retained in the character’s playable passages",
            "Check the quoted words, the viewpoint and who was present. A reader must still reach the passage.");
    }
}
