namespace Numa.BookStudio;

internal sealed partial class BookReviewRecords
{
    private static IEnumerable<ReviewEntry> CausalEntries(StudioDraft current,CausalStudy study,bool showSpecialist)
    {
        var readings = study.Perspectives;
        var pairs = readings.SelectMany(r => r.Findings).ToArray();
        var passages = readings.SelectMany(r => r.Passages).ToArray();
        var supported = pairs.Count(p => p.Decision == "supported");
        string Count(string decision) => pairs.Count(p => p.Decision == decision).ToString("N0");
        yield return new("Causal readings","Private manuscript review",Summary: supported == 0
            ? "No causal link was confirmed. Check the passages and any competing explanations before changing a route."
            : "Compare what the earlier event might cause with what could explain the later event. A supported link still needs a playable intervention.")
        {
            Fields = [F("Viewpoints examined",readings.Count.ToString("N0")),
                F("Passages across viewpoints",passages.Length.ToString("N0")),
                F("Direct observations confirmed",passages.Count(p => p.Observed).ToString("N0")),
                F("Passages with a playable scene",passages.Count(p => p.Order!=null).ToString("N0")),
                F("Pairs examined",pairs.Length.ToString("N0")),F("Supported",supported.ToString("N0")),
                F("Outcomes reread",readings.Any(r=>r.Discovery!=null) ?
                    readings.Sum(r=>r.Discovery?.Examined ?? 0).ToString("N0") : null),
                F("New links confirmed",readings.Any(r=>r.Discovery!=null) ?
                    readings.Sum(r=>r.Discovery?.Confirmed ?? 0).ToString("N0") : null),
                F("Disputed",Count("disputed")),F("Unsupported",Count("unsupported")),
                F("Contributing or indirect conditions",study.Version>=2 ? Count("conditional") : null),
                F("Conflicting evidence",Count("conflict")),F("Unverified pairs",Count("unverified")),
                F("Rejected entries",readings.Sum(r => r.Rejected).ToString("N0")),
                F("Incomplete requests",readings.Sum(r => r.Unverified).ToString("N0"))]
        };
        foreach (var reading in readings)
        {
            var name = current.Cast.Find(c => c.Id == reading.Viewpoint)?.Name ?? "Character";
            if (reading.Findings.Count == 0)
            {
                yield return new(name,"Causal readings · No findings",
                    Summary:"No proposed connection could be reviewed for this viewpoint.")
                {
                    Fields = [F("Passages considered",reading.Passages.Count.ToString("N0"))],
                    Evidence = Cite(reading.Passages.Take(4).Select(p => p.Evidence),"Sample passage")
                };
                continue;
            }
            var byIndex = reading.Passages.ToDictionary(p => p.Index);
            foreach (var finding in reading.Findings)
            {
                var earlier = byIndex[finding.From];
                var later = byIndex[finding.To];
                var status = finding.Decision switch
                {
                    "supported" => "Supported", "disputed" => "Disputed", "unsupported" => "Unsupported",
                    "conflict" => "Conflicting evidence", "conditional" => "Possible influence", _ => "Unverified"
                };
                var confirmed = finding.Decision == "supported";
                var history = confirmed ? current.Histories?.Paths.FirstOrDefault(path =>
                    path.Viewpoint == reading.Viewpoint && (path.Earlier == earlier.Evidence ||
                        finding.Discovery?.ExcerptOrder==path.OriginOrder &&
                        path.Earlier.ParagraphId==earlier.Evidence.ParagraphId &&
                        path.Earlier.Quote==finding.Discovery.CauseQuote) &&
                    (path.Later == later.Evidence || path.RetainedEvent!=null &&
                        path.Later.ParagraphId==later.Evidence.ParagraphId && path.Later.Quote==finding.EffectQuote)) : null;
                var discovery=finding.Discovery;
                var context=finding.Context;
                var proposal=discovery?.Method=="specialist" && !showSpecialist ? null : discovery?.Proposal;
                yield return new(name,$"Causal readings · {status}",Summary:confirmed ? finding.Mechanism : finding.Reason)
                {
                    Chapters = [earlier.Chapter,later.Chapter],
                    Fields = [F("Reading forward",finding.Forward ?? "No matching proposal"),
                        F("Reading backward",finding.Backward ?? "No matching proposal"),
                        F("Found on rereading",proposal),
                        F("Kind of connection",context?.Relation),
                        F("Cause relative to the result in story time",context?.EventOrder),
                        F("Cause in the text",discovery?.CauseQuote ?? context?.CauseQuote),
                        F("Roles proposed by the reviewer",context is { People.Count:>0 } ?
                            string.Join(" · ",context.People.Select(p=>$"{p.Name} ({p.Role}, section {byIndex[p.Index].Chapter}) “{p.Quote}”")) : null),
                        F("Viewpoint access",discovery?.ExcerptOrder!=null ?
                            "Only the original opening sentence is available to this character." : null),
                        F("Result in the text",discovery?.ResultQuote ?? context?.ResultQuote),
                        F("Why the earlier explanation was rejected",finding.Rebuttal?.Reason),
                        F("Evidence for the correction",finding.Rebuttal?.Evidence),
                        F("Specialist reading",showSpecialist ? finding.Specialist : null),
                        confirmed ? F("Independent review",finding.Reason) : F("Proposed cause",finding.Mechanism),
                        F("Competing explanation",finding.Alternative),
                        F("Specific outcome in this passage",finding.EffectQuote),
                        F("Preserved in play",history?.RetainedEvent?.Quote),
                        F("Use in play",history!=null ? "A reviewed intervention is available." :
                            finding.Decision=="conditional" ? "The planner withholds this encounter unless an independent cause establishes what must change." :
                            finding.EffectQuote!=null ? "Separate events share this passage. No intervention was approved." :
                            earlier.Order==null || later.Order==null ? "A matching character scene is missing." : null),
                        F("Direct observation of the earlier event",earlier.Observed ? "Confirmed" : "Unconfirmed"),
                        F("Direct observation of the later event",later.Observed ? "Confirmed" : "Unconfirmed")],
                    Evidence = [new("Earlier passage",earlier.Evidence.Quote,earlier.Evidence.ParagraphId),
                        new("Later passage",later.Evidence.Quote,later.Evidence.ParagraphId)],
                    HistoryThread = history?.ThreadId
                };
            }
        }
    }
}
