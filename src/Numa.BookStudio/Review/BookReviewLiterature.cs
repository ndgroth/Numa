using Numa.Core;

namespace Numa.BookStudio;

internal sealed partial class BookReviewRecords
{
    private static IEnumerable<ReviewField> VerificationFields(EditorialEvidence? check)
    {
        if (check == null) yield break;
        if (check.EarlierWords.Length > 0) yield return F("Earlier wording",check.EarlierWords);
        yield return F("Later wording",check.LaterWords);
        if (check.Difference.Length > 0) yield return F("Where the readings differ",check.Difference);
        var concerns = new (bool Passed,string Name)[]
        {
            (check.Chronology,"chronology"),(check.Quantities,"quantities"),(check.Ownership,"ownership"),
            (check.Participants,"participants"),(check.Causality,"cause and effect"),
            (check.Distinct,"competing explanations"),(check.Grounded,"source support")
        };
        var unresolved = concerns.Where(c => !c.Passed).Select(c => c.Name).ToArray();
        if (unresolved.Length > 0) yield return F("Needs another look",string.Join(", ",unresolved));
        yield return F("Evidence check",check.Reason);
    }

    private static IEnumerable<ReviewEntry> WholeBookEntries(WholeBookReview review)
    {
        var findings = review.Findings;
        var summary = findings.Count == 0
            ? "No interpretation completed independent review. Inspect the selected passages and check for gaps in coverage."
            : "Compare each interpretation with the alternative and check the independent review against the manuscript. " +
              "These readings stay private. Characters only know what they have learned in play.";
        yield return new("Whole book", "Private literary review", Summary:summary)
        {
            Fields = [F("Sections represented",$"{review.RepresentedChapters:N0} of {review.Chapters:N0}"),
                F("Passages selected",review.EvidenceCount.ToString("N0")),
                F("Proposals",review.Proposals.ToString("N0")),
                F("Supported",findings.Count(f => f.Decision == "supported").ToString("N0")),
                F("Ambiguous",findings.Count(f => f.Decision == "ambiguous").ToString("N0")),
                F("Withheld",findings.Count(f => f.Decision == "withheld").ToString("N0")),
                F("Rejected",review.Rejected.ToString("N0")),F("Unverified",review.Unverified.ToString("N0"))],
            Evidence = findings.Count == 0 ? Cite(review.Evidence,"Selected passage") : []
        };
        foreach (var finding in findings)
        {
            var title = finding.Category switch
            {
                "theme" => "Theme", "motif" => "Recurring motif", "foreshadowing" => "Foreshadowing",
                "subtext" => "Subtext", "reliability" => "Narrative reliability", "ambiguity" => "Ambiguity",
                "conflict" => "Conflict", "intent" => "Possible authorial intent", _ => "Interpretation"
            };
            var decision = finding.Decision switch
            {
                "supported" => "Supported", "ambiguous" => "Ambiguous", _ => "Withheld"
            };
            var revision = finding.Revised ? " · Revised" : "";
            yield return new(title,$"Whole book · {decision}{revision}",Summary:finding.Interpretation)
            {
                Fields = [F("Alternative reading",finding.Alternative),F("Independent review",finding.Reason),
                    ..VerificationFields(finding.Verification)],
                Evidence = Cite([finding.Earlier],"Earlier evidence").Concat(Cite([finding.Later],"Later evidence"))
                    .Concat(finding.Challenge == null ? [] : Cite([finding.Challenge],"Counterevidence"))
            };
        }
    }

    private static IEnumerable<ReviewEntry> LiteraryEntries(LiteraryReading reading, IEnumerable<CastProfile> cast)
    {
        var people = cast.DistinctBy(c => c.Id).ToDictionary(c => c.Id,c => c.Name);
        var studies = cast.Where(c => c.Study is { Findings.Count: > 0 }).ToArray();
        yield return new("Manuscript evidence", "Private analysis", Summary:
            "Coverage measures the text supplied for analysis. Open both citations to judge an interpretation. " +
            "Check the import playtest for actions a reader could actually reach.")
        {
            Fields = [F("Passages checked",$"{reading.ReviewedWindows:N0} of {reading.Windows:N0}"),
                F("Characters of text",reading.Characters.ToString("N0")),
                F("Passages without observations",reading.EmptyWindows.ToString("N0")),
                F("Rejected observations",reading.RejectedObservations.ToString("N0")),
                F("Comparison groups with invalid replies",reading.UnverifiedGroups.ToString("N0")),
                F("Comparison groups partially recovered",reading.PartialGroups.ToString("N0")),
                F("Invalid comparisons withheld",reading.RejectedLinks.ToString("N0")),
                F("Character studies",studies.Length.ToString("N0")),
                F("Reviewed choices",reading.Reviews.Count(r => r.Decision == "accept").ToString("N0")),
                F("Developments beyond the edition limit",reading.OmittedThreads.ToString("N0")),
                .. reading.Observations.GroupBy(o => o.Basis).Select(g => F($"Observations · {g.Key}",g.Count().ToString("N0")))]
        };
        var checks = IntelligenceReport.DebateCoverage(studies);
        if (checks.Total > 0)
            yield return new(checks.Dimension,"Private analysis",Summary:checks.Evidence)
            {
                Fields = [F("Completed checks",$"{checks.Passed} of {checks.Total}"),
                    F("How to review","Compare the two cited passages. A later change may leave the original reading valid at that moment.")]
            };
        if (reading.Influence is { } influence)
            foreach (var record in InfluenceEntries(influence,people)) yield return record;
        if (reading.Outlook is { } outlook)
            foreach (var record in OutlookEntries(outlook,people)) yield return record;
        if (reading.Assessment is {} assessment)
        {
            yield return new("Close reading","Editorial perspectives",Summary:
                "Each finding is an interpretation. A possible shared past cannot create knowledge or history in a reading.")
            {
                Fields=[F("Passes",assessment.Passes.ToString()), F("Unverified",assessment.Unverified.ToString()),
                    F("Partially recovered",assessment.PartialPasses.ToString()),F("Invalid findings withheld",assessment.RejectedFindings.ToString()),
                    F("Reader priority",assessment.ReaderPriority)]
            };
            foreach (var finding in assessment.Findings)
                yield return new(finding.Aspect,$"Close reading · {finding.Basis}",Summary:finding.Interpretation)
                {
                    Fields = [F("Technique",finding.Technique), F("Importance",finding.Importance.ToString()),
                        ..VerificationFields(finding.Verification)],
                    Evidence = Cite([finding.Evidence]).Concat(finding.Earlier == null ? [] : Cite([finding.Earlier],"Earlier evidence"))
                };
        }
        foreach (var decision in reading.Reviews)
        {
            var status = decision.Decision switch
            {
                "accept" => "Choice approved", "arc" => "Development only", "revise" => "Revision requested",
                "omit" => "Beyond edition limit", "compare" => "Private comparison", _ => "Withheld"
            };
            yield return new(decision.Relation, $"Editorial decision · {status}", decision.ThreadId, decision.Interpretation)
            {
                Fields = [F("Review",decision.Reason)],
                Evidence = Cite([decision.Earlier],"Earlier evidence").Concat(Cite([decision.Later],"Later evidence"))
            };
        }
        foreach (var actor in studies)
        {
            var study = actor.Study!;
            foreach (var (index,f) in study.Findings.Index())
            {
                var challenge = study.Debate?.Challenges.FirstOrDefault(c => c.Finding == index);
                var label = challenge?.Decision switch
                {
                    "upheld" => " · Upheld",
                    "changed" => " · Valid at the time",
                    "withheld" => " · Withheld",
                    "uncertain" => " · Uncertain",
                    "unresolved" => " · Review incomplete",
                    _ => ""
                };
                yield return new(actor.Name, $"Character study · {f.Aspect} · {f.Basis}{label}",
                    Summary:challenge?.PriorDecision != null ? EvidenceDecision(challenge) : challenge?.Reason ?? f.Statement)
                {
                    Chapters = challenge == null ? [f.Chapter] : [f.Chapter,challenge.CounterChapter],
                    Fields = StudyFields(people,study,index,challenge),
                    Evidence = Cite([f.Evidence],challenge == null ? "View source" : "Original evidence")
                        .Concat(challenge == null ? [] : Cite([challenge.Counterexample],"Opposing evidence"))
                        .Concat(f.Earlier == null || f.Earlier == challenge?.Counterexample ? [] : Cite([f.Earlier],"Earlier evidence"))
                };
            }
        }
        foreach (var o in reading.Observations)
            yield return new($"Section {o.Chapter} · {o.Kind}",$"Observation · {o.Basis}",Summary:o.Summary)
            {
                Chapters = [o.Chapter], Evidence = Cite([o.Evidence]),
                Fields = [F("People",Join(o.People)), F("Observer",o.Observer)]
            };
    }

    private static IEnumerable<ReviewEntry> OutlookEntries(OutlookStudy study,IReadOnlyDictionary<string,string> people)
    {
        var coverage = IntelligenceReport.OutlookCoverage(study);
        yield return new(coverage.Dimension,"Private analysis",Summary:coverage.Evidence)
        {
            Fields=[F("Completed checks",$"{coverage.Passed} of {coverage.Total}"),F("How to review",coverage.NextCheck)]
        };
        string Name(string id) => people.GetValueOrDefault(id,"Unnamed character");
        foreach (var arc in study.Arcs)
        {
            var subject = arc.TowardId is { } other ? $"{Name(arc.ActorId)} → {Name(other)}" : Name(arc.ActorId);
            var (dimension,rise,fall) = arc.Dimension switch
            {
                "confidence" => ("Confidence","More confident","Less confident"),
                "fear" => ("Fear","Fear grew","Fear eased"),
                "loyalty" => ("Loyalty","Loyalty strengthened","Loyalty weakened"),
                "boundary" => ("Personal boundary","Boundary held more firmly","Boundary held less firmly"),
                "risk" => ("Willingness to take risks","More willing to take risks","Less willing to take risks"),
                "assertiveness" => ("Assertiveness","More assertive","Less assertive"),
                _ => (char.ToUpperInvariant(arc.Dimension[0])+arc.Dimension[1..],"Increase","Decrease")
            };
            // Preserve the order of the evidence even within a section. A later
            // reversal does not erase the earlier experience from the review.
            var points = arc.Points.OrderBy(p => p.Chapter).ToArray();
            if (points.Length == 0) continue;
            bool Counter(int i) => i > 0 && points[i].Delta != points[i-1].Delta;
            string Shift(OutlookPoint point) => point.Delta > 0 ? rise : fall;
            var summary = $"Private interpretation · Section {points[^1].Chapter} · {Shift(points[^1])}.";
            if (points.Any(p => p.Delta != points[^1].Delta)) summary += " Some earlier evidence points the other way.";
            if (arc.Dimension == "boundary") summary += " A change in a boundary never establishes consent.";
            yield return new($"{subject} · {arc.Topic}",$"{coverage.Dimension} · {dimension}",Summary:summary)
            {
                Chapters=points.Select(p => p.Chapter).Distinct(),
                Fields=[F("In play","Each observation counts only if the character witnesses its matching passage."),
                    .. points.Select(p => F($"Section {p.Chapter} · {Shift(p)}",p.Cue))],
                Evidence=points.Select((p,i) => new ReviewCitation(Counter(i) ? "Counterevidence" : "Evidence",
                    p.Evidence.Quote,p.Evidence.ParagraphId))
            };
        }
    }

    private static IEnumerable<ReviewEntry> InfluenceEntries(InfluenceStudy study,IReadOnlyDictionary<string,string> people)
    {
        var coverage = IntelligenceReport.InfluenceCoverage(study);
        yield return new(coverage.Dimension,"Private analysis",Summary:coverage.Evidence)
        {
            Fields=[F("Completed checks",$"{coverage.Passed} of {coverage.Total}"),F("How to review",coverage.NextCheck)]
        };
        string Name(string id) => people.GetValueOrDefault(id,"Unnamed character");
        foreach (var episode in study.Episodes)
        {
            var actor = Name(episode.ActorId);
            var other = Name(episode.RecipientId);
            var outcome = episode.Outcome switch
            {
                "accepted" => $"{other} accepted the claim.",
                "doubted" => $"{other} doubted the claim.",
                "rejected" => $"{other} rejected the claim.",
                "heard" => $"{other} heard the claim. Whether {other} believed it is unknown.",
                _ => $"{other}’s response is unknown."
            };
            var citations = episode.Steps.Select(step => step.Citation).Prepend(episode.Attempt).ToArray();
            yield return new($"{actor} → {other} · {episode.Topic}","Social influence",Summary:outcome)
            {
                Chapters=citations.Select(c => c.Chapter).Distinct(),
                Fields=InfluenceFields(episode,Name),
                Evidence=citations.DistinctBy(c => c.Evidence).Select((c,i) =>
                    new ReviewCitation(i == 0 ? "Attempt" : "Follow-up",c.Evidence.Quote,c.Evidence.ParagraphId))
            };
        }
    }

    private static IEnumerable<ReviewField> InfluenceFields(InfluenceEpisode episode,Func<string,string> name)
    {
        var actor = name(episode.ActorId);
        var other = name(episode.RecipientId);
        yield return F("Intended belief",episode.IntendedBelief);
        yield return F($"Section {episode.Attempt.Chapter} · Attempt",
            $"{actor} tried to influence {other} · {episode.Attempt.Cue}");
        foreach (var step in episode.Steps)
        {
            var person = name(step.ActorId);
            var (label,description) = (step.Kind,step.Value) switch
            {
                ("response","heard") => ("Response",$"{person} heard the claim"),
                ("response","accepted") => ("Response",$"{person} accepted the claim"),
                ("response","doubted") => ("Response",$"{person} doubted the claim"),
                ("response","rejected") => ("Response",$"{person} rejected the claim"),
                ("trust","rose") when step.Witness == "conduct" =>
                    ("Trust · Private interpretation",$"{person}’s actions suggest greater trust in {actor}"),
                ("trust","fell") when step.Witness == "conduct" =>
                    ("Trust · Private interpretation",$"{person}’s actions suggest less trust in {actor}"),
                ("trust","rose") => ("Trust",$"{person} trusted {actor} more"),
                ("trust","fell") => ("Trust",$"{person} trusted {actor} less"),
                ("benefit","gained") when step.Witness == "narrated" =>
                    ("Narrated benefit",$"The narrator describes {person}’s gain. That alone cannot establish what {person} knew"),
                ("benefit","gained") => ("Benefit",$"{person} benefited"),
                ("awareness","suspects") => ("Awareness",$"{person} suspected {other} had learned the truth"),
                ("awareness","knows") => ("Awareness",$"{person} knew {other} had learned the truth"),
                ("adaptation","deflects") => ("Reaction",$"{person} diverted attention"),
                ("adaptation","persists") => ("Reaction",$"{person} maintained the story"),
                ("adaptation","admits") => ("Reaction",$"{person} admitted the truth"),
                ("adaptation","withdraws") => ("Reaction",$"{person} withdrew"),
                _ => ("Unclassified","No interpretation confirmed")
            };
            yield return F($"Section {step.Citation.Chapter} · {label}",$"{description} · {step.Citation.Cue}");
        }
        var absent = new List<string>();
        if (episode.Steps.All(s => s.Kind != "trust")) absent.Add("Change in trust");
        if (episode.Steps.All(s => s.Kind != "benefit")) absent.Add("Who benefited");
        if (episode.Steps.All(s => s.Kind != "awareness")) absent.Add($"{actor}’s awareness of discovery");
        if (episode.Steps.All(s => s.Kind != "adaptation")) absent.Add($"{actor}’s reaction");
        if (absent.Count != 0) yield return F("Unconfirmed",Join(absent));
    }

    private static string EvidenceDecision(CharacterChallenge challenge) => challenge switch
    {
        { Causality.Feasibility:"impossible" } => "The conclusion was physically impossible at the time.",
        { Decision:"withheld" } => "The condition already applied and contradicts the original conclusion.",
        _ => "The evidence leaves the reliability or timing of the original observation uncertain."
    };

    private static IEnumerable<ReviewField> StudyFields(IReadOnlyDictionary<string,string> people,
        CharacterStudy study,int index,CharacterChallenge? challenge)
    {
        var finding = study.Findings[index];
        if (challenge != null)
        {
            yield return F("Original interpretation",finding.Statement);
            yield return F("Alternative interpretation",challenge.Alternative);
            if (challenge.PriorDecision is { } prior)
            {
                yield return F("Decision before the evidence check",prior == "changed" ? "Valid at the time" : prior);
                yield return F("Earlier reasoning",challenge.Reason);
            }
            var assessment = CharacterStudies.ReviewedCause(study,challenge);
            if (assessment != null)
                foreach (var field in CausalFields(assessment,finding.Chapter,challenge.CounterChapter)) yield return field;
            if (challenge.Anchor != assessment?.Condition)
                yield return F("Phrase behind the challenge",challenge.Anchor);
            if (challenge.Support != assessment?.Observation && challenge.Support != assessment?.Conclusion)
                yield return F("Original phrase reviewed",challenge.Support);
            if (assessment == null || challenge.Counter != assessment.Condition && challenge.Counter != challenge.Anchor)
                yield return F("Opposing phrase reviewed",challenge.Counter);
            if (challenge.FactTrueThen is bool accurate)
                yield return F("Information accurate at the time",Yes(accurate));
        }
        if (finding.Toward != null) yield return F("Toward",people.GetValueOrDefault(finding.Toward));
        yield return F("Observer identified as this character",Yes(finding.ActorObserved));
        if (finding.Perspective is { } p)
            yield return F(CharacterStudies.Usable(study,index) ? "Approved perspective" : "Withheld perspective",
                $"{p.Kind} · {p.Topic}");
        yield return F("Passages considered",$"{study.ReadMoments} of {study.AvailableMoments}");
    }

    private static IEnumerable<ReviewField> CausalFields(CausalAssessment assessment,int original,int opposing)
    {
        yield return F($"Observation · Section {original}",assessment.Observation);
        yield return F("Character’s conclusion",assessment.Conclusion);
        yield return F("Actual state at the time",assessment.Actual ?? "The review found no separate statement of the original state.");
        yield return F($"Condition cited in Section {opposing}",assessment.Condition);
        yield return F("Evidence under review",assessment.Mechanism switch
        {
            "instrument" => "Instrument reading",
            "appearance" => "Outward appearance",
            "document" => "Document or record",
            "identity" => "Identity or disguise",
            "access" => "Access or opportunity",
            "testimony" => "Testimony",
            "intent" => "Intention or motive",
            _ => "Other evidence"
        });
        yield return F("When the condition applied",assessment.Timing switch
        {
            "already" => "Already in effect at the original observation.",
            "later" => "Took effect after the original observation.",
            _ => "The timing is unclear."
        });
        yield return F("Feasibility at the time",assessment.Feasibility switch
        {
            "possible" => "Possible. This alone does not establish that it happened.",
            "impossible" => "Impossible under the conditions at the time.",
            _ => "The evidence leaves this open."
        });
        yield return F("Effect on the conclusion",assessment.Effect switch
        {
            "contradicts" when assessment.CircumstantialConflict() =>
                "The accounts conflict, but the original state remains possible. This evidence alone cannot overturn the earlier review.",
            "contradicts" when assessment.Timing == "later" =>
                "The later state differs. The change does not disprove the earlier observation.",
            "confirms" => "The condition confirms the conclusion.",
            "contradicts" => "The condition contradicts the conclusion.",
            "undermines" => "The condition weakens the evidence for the conclusion.",
            "independent" => "The condition has no bearing on the original conclusion.",
            _ => "The effect is unclear."
        });
    }
}
