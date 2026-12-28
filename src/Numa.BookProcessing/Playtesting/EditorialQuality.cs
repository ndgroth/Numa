namespace Numa.BookStudio;

// Private work list for the current import. Keep only counts and chapter
// numbers. No quotation, model judgment, command or hidden route enters it.
public sealed record EditorialCheck(string Area, string Status, string Evidence, string NextCheck);

public sealed record EditorialQuality(int Version, string SourceHash, IReadOnlyList<EditorialCheck> Checks)
{
    internal static EditorialQuality Measure(ImportedBook source, StudioDraft draft, EditionPlaytestReport report,
        CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        if (draft.Literary is not { } reading || report.Quality is not { } quality ||
            quality.SourceSha256 != source.Sha256 || quality.Sections != source.Chapters.Count ||
            report.Intelligence is not { Version: 1 } intelligence ||
            LiteraryAnalysis.Problems(reading,source).Count != 0 || CharacterStudies.Problems(draft,source).Count != 0)
            return new(1,source.Sha256,[new("Source evidence","Incomplete",
                "The review could not verify the analysis against this manuscript.",
                "Check the source and citations, then rebuild the draft before assessing the results.")]);

        token.ThrowIfCancellationRequested();
        var (characters,relationships) = CharacterEvidence(draft,reading,quality);
        EditorialCheck[] checks =
        [
            SourceCoverage(source,reading),
            CloseReadings(reading.Assessment),
            WholeBook(reading.WholeBook),
            characters,
            relationships,
            new("Import priorities",quality.PriorityCount > 0 ? "Review" : quality.CharacterScenes == 0 ? "Unmeasured" : "Checked",
                $"{quality.PriorityCount} priority findings across {quality.Profiles} profiles and {quality.CharacterScenes} character scenes.",
                "Open Import quality to check unresolved participants, destinations and the timing of disclosures."),
            World(draft,report,quality),
            ReaderChoices(report,intelligence),
            Followups(reading,report.ThreadDecisions),
            Histories(report.Histories,intelligence),
            Continuity(report.VirtualReaders,quality,intelligence),
            Dialogue(report.VirtualReaders)
        ];
        if (draft.Direction is {} direction)
            checks=[..checks,FocusedReview(draft,source,direction,report.DecisionReplay)];
        return new(1,source.Sha256,checks.OrderBy(c => c.Status switch
        {
            "Incomplete" => 0, "Review" => 1, "Unmeasured" => 2, _ => 3
        }).ToArray());
    }

    private static EditorialCheck FocusedReview(StudioDraft draft,ImportedBook source,DirectionStudy study,DecisionRepairCoverage? replay)
    {
        const string area="Focused literary review";
        const string follow="Open Editorial review to compare the citations, objections and later choices.";
        if (!LiteraryDirection.Valid(draft,source))
            return new(area,"Incomplete","The selected passages no longer match the reviewed draft.",follow);
        int supported=study.Findings.Count(f=>f.Decision=="supported");
        int concerns=study.Findings.Count(f=>f.Kind=="contradiction" && f.Decision=="supported");
        bool incomplete=false;
        var choices="";
        if (draft.DecisionReview is {Version:2,Verified.Count:>0} check && check.Matches(draft))
        {
            bool current=replay?.Matches(check)==true;
            incomplete=!current || replay!.Verified<replay.Tested;
            choices=current ? $" {replay!.Verified} of {replay.Tested} new actions verified in the finished edition." :
                " No current replay of the finished edition.";
        }
        var status=incomplete || study.Reviewed<study.Proposed ? "Incomplete" :
            study.Reviewed==0 ? "Unmeasured" : concerns>0 || supported!=study.Targets.Count ? "Review" : "Checked";
        return new(area,status,$"{study.Targets.Count} comparisons selected. {study.Proposed} proposed, " +
            $"{study.Reviewed} independently checked, {supported} supported. {concerns} possible contradictions."+choices,follow);
    }

    private static EditorialCheck SourceCoverage(ImportedBook source, LiteraryReading reading)
    {
        var cited = reading.Observations.Where(o => o.Basis == "source").Select(o => o.Chapter).ToHashSet();
        var gaps = source.Chapters.Where(c => !cited.Contains(c.Number)).Select(c => c.Number).Take(5).ToArray();
        return new("Manuscript coverage",
            reading.EmptyWindows > 0 || reading.RejectedObservations > 0 || gaps.Length > 0 ? "Review" : "Checked",
            $"{cited.Count} of {source.Chapters.Count} sections have direct observations. " +
            $"{reading.EmptyWindows} empty windows and {reading.RejectedObservations} rejected observations.",
            gaps.Length > 0 ? $"Start with these sections when checking for missed evidence · {string.Join(", ",gaps)}." :
                "Compare the opening, middle and ending against the retained observations.");
    }

    private static EditorialCheck CloseReadings(ReadingAssessment? assessment)
    {
        const string next = "Check the speaker, chronology and alternative readings of each pivotal passage.";
        if (assessment == null) return new("Close reading","Unmeasured","No close reading was recorded.",next);
        int inferred = assessment.Findings.Count(f => f.Basis == "inference");
        int complete = assessment.Passes - assessment.Unverified - assessment.PartialPasses;
        return new("Close reading",complete != assessment.Passes || assessment.RejectedFindings > 0 ? "Incomplete" :
            inferred == 0 ? "Unmeasured" : "Checked",
            $"{complete} of {assessment.Passes} passes complete. {inferred} reviewed interpretations, " +
            $"{assessment.Findings.Count-inferred} hypotheses and {assessment.RejectedFindings} rejected findings.",next);
    }

    private static EditorialCheck WholeBook(WholeBookReview? review)
    {
        const string next = "Compare both passages and any competing evidence. Keep unresolved meanings open.";
        if (review == null) return new("Whole-book interpretation","Unmeasured","No whole-book review was recorded.",next);
        int supported = review.Findings.Count(f => f.Decision == "supported");
        int ambiguous = review.Findings.Count(f => f.Decision == "ambiguous");
        int withheld = review.Findings.Count(f => f.Decision == "withheld");
        return new("Whole-book interpretation",review.Unverified > 0 || review.Rejected > 0 ? "Incomplete" :
            review.Findings.Count == 0 ? "Unmeasured" :
            supported == 0 || review.RepresentedChapters < review.Chapters ? "Review" : "Checked",
            $"{review.RepresentedChapters} of {review.Chapters} sections represented. {supported} supported, {ambiguous} ambiguous, " +
            $"{withheld} withheld, {review.Rejected} rejected and {review.Unverified} unverified.",next);
    }

    private static (EditorialCheck Characters,EditorialCheck Relationships) CharacterEvidence(
        StudioDraft draft, LiteraryReading reading, ImportQualityReport quality)
    {
        var roles = draft.Cast.Where(c => c.Id != FullBookCompiler.BaselineId).ToArray();
        var findings = roles.SelectMany(c => CharacterStudies.UsableFindings(c.Study)
            .Where(f => f.Basis != "hypothesis").Select(f => (c.Id,Finding:f))).ToArray();
        int grounded = findings.DistinctBy(f => f.Id).Count();
        var directed = findings.Where(f => f.Finding.Toward != null).Select(f => f.Finding.Evidence).ToHashSet();
        var relations = reading.Observations.Where(o => o.Kind == "relationship" && o.Basis == "source")
            .Select(o => o.Evidence).Distinct().ToArray();
        int linked = relations.Count(directed.Contains);
        int incomplete = roles.Sum(r => r.Study?.Debate?.Unverified ?? 0);
        int questions = quality.Issues.GetValueOrDefault("Relationships");
        return (
            new("Character evidence",incomplete > 0 ? "Incomplete" : roles.Length == 0 ? "Unmeasured" :
                grounded < roles.Length ? "Review" : "Checked",
                $"{grounded} of {roles.Length} roles have reviewed evidence beyond hypotheses. {incomplete} challenges unfinished.",
                "Look for a conflicting motive or a change in what the character believes."),
            new("Relationship evidence",questions > 0 || linked < relations.Length ? "Review" :
                relations.Length == 0 ? "Unmeasured" : "Checked",
                $"{linked} of {relations.Length} relationship passages have a directed finding. {questions} open questions.",
                "Check whose attitude changed and whether the other person witnessed the event."));
    }

    private static EditorialCheck World(StudioDraft draft, EditionPlaytestReport report, ImportQualityReport quality)
    {
        int settings = quality.Issues.GetValueOrDefault("Setting") + quality.Issues.GetValueOrDefault("World rules");
        return new("World and setting",draft.Scenes.Count == 0 ? "Unmeasured" :
            report.WorldScenesPrepared < draft.Scenes.Count || report.WorldFallbackScenes + report.PartialWorldScenes + settings > 0
                ? "Review" : "Checked",
            $"{report.WorldScenesPrepared} of {draft.Scenes.Count} scenes prepared. {report.WorldFallbackScenes} fallbacks, " +
            $"{report.PartialWorldScenes} partial scenes and {settings} setting or rule questions.",
            "Check the time, location and physical limits of actions in scenes with missing or uncertain detail.");
    }

    private static EditorialCheck ReaderChoices(EditionPlaytestReport report, IntelligenceReport intelligence)
    {
        if (report.Agency is { Version:1 } agency)
            return new("Reader agency",agency.Rejected > 0 ? "Incomplete" :
                agency.Compared == 0 || agency.Verified < agency.Selected ? "Review" : "Checked",
                $"{agency.CandidateScenes} scenes had authored alternatives across {agency.CandidateViewpoints} viewpoints. " +
                $"{agency.Verified} of {agency.Compared} tested pairs earned an exclusive action after reload. " +
                $"{agency.Cosmetic} showed no later difference. {agency.Unavailable} lacked two eligible choices. " +
                $"{agency.Unreached} were not reached. {agency.Rejected} could not be verified.",
                "Check whether a choice can open a later action that the other path cannot take.");
        int tested = report.ChoiceComparisons.Count;
        int different = tested - intelligence.CosmeticPairs - intelligence.InconclusivePairs;
        var routes = report.RouteReview;
        var authored = routes?.WithoutAlternatives is int single
            ? $"{routes.Viewpoints-single} of {routes.Viewpoints} routes contain authored alternatives. " : "";
        return new("Reader agency",tested == 0 ? "Unmeasured" : different < tested ? "Review" : "Checked",
            authored + $"{different} of {tested} played pairs changed a route, condition or available choice. " +
            $"{intelligence.InconclusivePairs} had no common next step.",
            "Play both choices from the same visit and look for a later consequence beyond a change of wording.");
    }

    private static EditorialCheck Followups(LiteraryReading reading, ThreadPlaytestReport? playtest)
    {
        var accepted = reading.Reviews.Where(r => r.Decision == "accept").Select(r => r.ThreadId!).ToHashSet();
        var trials = playtest?.Trials.Where(t => accepted.Contains(t.ThreadId)).ToArray() ?? [];
        int verified = trials.Where(t => t.Result == "verified").DistinctBy(t => t.ThreadId).Count();
        return new("Reviewed consequences",reading.UnverifiedGroups + reading.PartialGroups + reading.RejectedLinks > 0 ? "Incomplete" :
            accepted.Count == 0 ? "Unmeasured" :
            verified < accepted.Count || trials.Any(t => t.Result != "verified") ? "Review" : "Checked",
            $"{verified} of {accepted.Count} accepted links verified after taking and skipping the choice. " +
            $"{trials.Length} paths sampled. {reading.UnverifiedGroups + reading.PartialGroups} groups incomplete, " +
            $"{reading.RejectedLinks} links rejected.",
            "Inspect untested links and replay the response after skipping the earlier action.");
    }

    private static EditorialCheck Histories(HistoryPlaytestReport? paths, IntelligenceReport intelligence) =>
        new("Alternative histories",intelligence.UnverifiedHistories + intelligence.InvalidContinuations > 0 ||
            paths?.UnverifiedBatches > 0 ? "Incomplete" : paths == null || paths.Proposed == 0 ? "Unmeasured" :
            paths.Verified < paths.Proposed || paths.UnresolvedSections > 0 ? "Review" : "Checked",
            $"{paths?.Verified ?? 0} of {paths?.Proposed ?? 0} proposed histories verified. " +
            $"{paths?.UnresolvedSections ?? 0} later sections unresolved. " +
            $"{intelligence.UnverifiedHistories + intelligence.InvalidContinuations + (paths?.UnverifiedBatches ?? 0)} incomplete checks.",
            "Check the original and changed routes after a commitment, a withdrawal and a reload.");

    private static EditorialCheck Continuity(VirtualReaderReport? virtualReaders, ImportQualityReport quality,
        IntelligenceReport intelligence)
    {
        var trials = intelligence.Trials.Where(t => t.Turns > 0 || t.Failure != null).ToArray();
        int failures = trials.Count(t => t.Failure != null);
        var evaluated = virtualReaders?.Paths.Select(p => p.Evaluation).OfType<LongRunReport>().Where(p => p.Turns > 0).ToArray() ?? [];
        int signals = evaluated.Sum(p => p.ReviewCount) + evaluated.Count(p => p.Conflict != null);
        int failedPaths = (virtualReaders?.Paths.Count(p => p.Failure != null) ?? 0) +
            (virtualReaders?.Pairs.Count(p => p.Failure != null) ?? 0);
        int leaks = quality.Issues.GetValueOrDefault("Knowledge leaks");
        return new("Continuity and disclosure",failures + leaks + signals + failedPaths > 0 ? "Review" :
            trials.Length == 0 || evaluated.Length == 0 ? "Unmeasured" : "Checked",
            $"{trials.Length-failures} of {trials.Length} reader strategies replayed successfully. " +
            $"{failedPaths} failed playtests, {signals} continuity signals and {leaks} possible early disclosures.",
            "Check what each viewpoint could observe at the time and revisit any conflicting turn.");
    }

    private static EditorialCheck Dialogue(VirtualReaderReport? virtualReaders)
    {
        var samples = virtualReaders?.Paths.Select(p => p.Evaluation?.Voice.Dialogue).OfType<VoiceSubset>().ToArray() ?? [];
        int windows = samples.Sum(s => s.Windows);
        int changes = samples.Sum(s => s.ChangedWindows);
        return new("Dialogue voice",windows == 0 ? "Unmeasured" : changes > 0 ? "Review" : "Checked",
            $"{windows} generated dialogue windows compared with the same speaker. {changes} showed a style change.",
            "Compare a conversation with the character’s own lines and check vocabulary, tone and intent.");
    }
}
