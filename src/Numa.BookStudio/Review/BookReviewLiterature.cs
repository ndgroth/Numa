namespace Numa.BookStudio;

internal sealed partial class BookReviewRecords
{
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
                    Fields = [F("Technique",finding.Technique), F("Importance",finding.Importance.ToString())],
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
            foreach (var f in study.Findings)
            {
                yield return new(actor.Name, $"Character study · {f.Aspect} · {f.Basis}", Summary:f.Statement)
                {
                    Chapters = [f.Chapter],
                    Fields = [F("Toward",f.Toward == null ? null : people.GetValueOrDefault(f.Toward)),
                        F("Observer identified as this character",Yes(f.ActorObserved)),
                        F("Approved perspective",f.Perspective is { } p ? $"{p.Kind} · {p.Topic}" : null),
                        F("Passages considered",$"{study.ReadMoments} of {study.AvailableMoments}")],
                    Evidence = Cite([f.Evidence]).Concat(f.Earlier == null ? [] : Cite([f.Earlier],"Earlier evidence"))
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
}
