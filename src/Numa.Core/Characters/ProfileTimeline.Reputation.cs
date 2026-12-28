namespace Numa.Core;

public static partial class ProfileTimeline
{
    private sealed partial class SocialReview
    {
        private sealed record StandingCue(int Revision, int Chapter, int Direction, bool Reported, string Basis);

        private void ReadReputation()
        {
            // Each listener retains a separate opinion. Repeat tellings
            // of a claim from one origin never become additional votes.
            var votes = new Dictionary<(string Observer, string Subject, string Source, string Topic), StandingCue>();
            var experiences = state.ExperienceHistory.TakeLast(256).Where(e =>
                e.Revision <= state.Revision && e.Minute <= state.Minute).ToArray();
            foreach (var row in changes)
            {
                if (row is not { Kind: "reaction", Attitude: not null } ||
                    At(row.Revision, row.SceneId) is not { } source ||
                    !Recognized(source, row.ActorId, row.SubjectId, row.Revision)) continue;
                string observer = row.ActorId, subject = row.SubjectId;
                if (row.Reputation is { } report && row.Response == "reputation" && row.EvidenceSource is { } lineage)
                {
                    var key = (observer, subject, lineage, report.Topic);
                    if (report.Direction == 0)
                    {
                        // A retraction cancels only this source on this
                        // subject, even when a different witness corrects it.
                        if (memories[row.Revision].Any(m => m.SceneId == source.Id && m.CharacterId == observer &&
                            m.Topic == report.Topic && m.Kind == "account-correction" && m.ReportedBy is { } sender &&
                            Heard(m.Revision, source.Id, sender, observer, m.Item, true) &&
                            StatementMeaning.Contradicts(report.Statement, m.Item, m.PaidDaysPerWeek))) votes.Remove(key);
                        continue;
                    }
                    if (report.Direction is not (-1 or 1) || lineage == "speaker/" + observer) continue;
                    var receipt = memories[row.Revision].FirstOrDefault(m => m.SceneId == source.Id &&
                        m.CharacterId == observer && m.ReportedBy == m.SubjectId && m.Kind == "account-heard" &&
                        m.Topic == report.Topic && m.ReceivedAt == row.Minute && m.Item == report.Statement &&
                        m.EvidenceVersion == row.EvidenceVersion && EvidenceLineage.SourceOf(m) == lineage);
                    if (receipt == null || !Recognized(source, observer, receipt.SubjectId, row.Revision) ||
                        !Heard(row.Revision, source.Id, receipt.SubjectId, observer, receipt.Item, true) ||
                        !Beats(source, row.Revision).Any(b => b.SpeakerId == receipt.SubjectId &&
                            b.AboutId == subject && b.Text == receipt.Item &&
                            b.Intent == (report.Direction > 0 ? "vouch" : "accuse"))) continue;
                    if (!KnowledgeHistory.Current(state, receipt))
                    {
                        votes.Remove(key);
                        continue;
                    }
                    votes[key] = new(row.Revision, source.Chapter, report.Direction, true, report.Direction > 0 ?
                        "An endorsement reached this listener." : "An accusation reached this listener.");
                    continue;
                }

                if (row.Response == "reputation" && source.World?.Reality is { } rules)
                {
                    var news = experiences.LastOrDefault(e => e.Revision == row.Revision && e.SceneId == source.Id &&
                        e.Minute == row.Minute && e.Kind == "report" && e.State == "reported" && e.Key == row.Key &&
                        e.ActorId == observer && e.Hops is > 0 and <= 4 && e.Shareable && e.ReplacedBy == null &&
                        !(e.Expires <= state.Minute));
                    if (news?.SubjectId is not { } reporter || !Recognized(source, observer, reporter, row.Revision) ||
                        rules.Reports.FirstOrDefault(r => r.AboutId == subject && r.ToId == observer &&
                            r.FromId == reporter && r.Key == news.Key && r.Report == news.Detail) is not { } reportLink ||
                        reportLink.Reputation == 0 || !CharacterReality.Meets(state, observer, new(news.Key, "reported")) ||
                        !experiences.Any(e => e.ActorId == reporter && e.Key == news.Key && e.Shareable &&
                            e.Revision < news.Revision && e.SourceRevision == news.SourceRevision &&
                            e.Hops + 1 == news.Hops && e.OriginId == news.OriginId && news.Minute - e.Minute >= reportLink.Delay))
                        continue;
                    var lineageKey = news.OriginId ?? "observation/" + news.SourceRevision;
                    votes[(observer, subject, lineageKey, news.Key)] = new(row.Revision, source.Chapter,
                        Math.Sign(reportLink.Reputation), true, "A shared observation reached this member of the group.");
                    continue;
                }

                // A direct judgment requires the published effect and the
                // observer's own sensory receipt, not just presence nearby.
                var turn = state.Turns[row.Revision - 1];
                if (row.SubjectId != source.ViewpointId || row.Key != turn.ActionId ||
                    source.World?.Social?.Experiences.FirstOrDefault(e => e.ActionId == turn.ActionId &&
                        e.ObserverId == observer && e.Association == row.Detail) is not { Reputation: not 0 } experience ||
                    source.Actions.Find(a => a.Id == turn.ActionId) is not { WitnessSummary: { } summary } action ||
                    !PersonalSignal.Performed(source, action, turn) ||
                    !memories[row.Revision].Any(m => m.CharacterId == observer && m.SubjectId == subject &&
                        m.SceneId == source.Id && m.ReportedBy == null && m.Item == summary &&
                        (m.Kind == "witnessed-action" && Attention.Sees(source, subject, observer) ||
                         m.Kind == "heard-action" && action.Audible && WorldRules.CanSense(source, observer, "hearing"))))
                    continue;
                votes[(observer, subject, "direct", summary)] = new(row.Revision, source.Chapter,
                    Math.Sign(experience.Reputation), false, "This person directly witnessed the conduct.");
            }

            // A third party can form an opinion from a fully audible line.
            // Neither silence nor a refusal is evidence of hostility.
            foreach (var line in history.BehaviorLines.TakeLast(128))
            {
                if (!line.InCompany || SpeechAppraisal.Interpret(line.Words)?.Act is not ("threat" or "insult") ||
                    line.Revision < first || At(line.Revision, state.Turns[line.Revision - 1].FromSceneId) is not { } origin ||
                    !history.Encounters.TryGetValue((line.Target, line.Actor), out var pair) ||
                    pair.RecordedEpisodes.FirstOrDefault(e => e.Revision == line.Revision &&
                        e.Kind is "pressure" or "breach") is not { } eventSeen) continue;
                foreach (var observer in eventSeen.Witnesses.Where(id => id != line.Target && id != line.Actor))
                {
                    if (!Recognized(origin, observer, line.Actor, line.Revision) ||
                        !Heard(line.Revision, origin.Id, line.Actor, observer, line.Words, true)) continue;
                    votes[(observer, line.Actor, "direct", eventSeen.Kind)] = new(line.Revision, origin.Chapter, -1,
                        false, "This witness heard the words addressed to someone else.");
                }
            }

            foreach (var group in votes.GroupBy(v => (v.Key.Observer, v.Key.Subject)))
            {
                var recent = group.OrderByDescending(v => v.Value.Revision).Take(12).ToArray();
                var latest = recent[0].Value;
                int reported = recent.Count(v => v.Value.Reported);
                int value = Math.Clamp(50 + 15 * recent.Sum(v => v.Value.Direction), 5, 95);
                Reputations.Add(new(group.Key.Observer, group.Key.Subject, value, recent.Length,
                    recent.Length - reported, reported, latest.Basis, latest.Revision, latest.Chapter));
            }
        }
    }
}
