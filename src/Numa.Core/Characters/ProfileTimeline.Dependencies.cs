namespace Numa.Core;

public static partial class ProfileTimeline
{
    private sealed partial class SocialReview
    {
        private void ReadResources()
        {
            // Possession alone is not a loan. Custody and both sides of
            // the handover must still agree. No item or agreement text
            // enters the public projection or a provider prompt.
            var items = state.PersonalItems.Where(i => i is { Consumed: false, Placement: null,
                HolderId: not null, LentBy: not null }).Take(64).ToLookup(i => i.Id);
            var held = new HashSet<Guid>();
            foreach (var m in memories.SelectMany(g => g).Reverse())
            {
                if (m.Kind != "loaned-item" || m.ItemId is not Guid id || !held.Add(id) ||
                    items[id].Take(2).ToArray() is not [var item] ||
                    item.HolderId != m.SubjectId || item.LentBy != m.CharacterId || m.ReportedBy != null ||
                    At(m.Revision, m.SceneId) is not { } origin ||
                    !Recognized(origin, m.CharacterId, m.SubjectId, m.Revision) ||
                    !memories[m.Revision].Any(r => r.Kind == "received-item" && r.ItemId == id &&
                        r.SubjectId == m.CharacterId && r.CharacterId == m.SubjectId && r.Item == item.Name &&
                        r.SceneId == m.SceneId && r.ReportedBy == null)) continue;
                var turn = state.Turns[m.Revision - 1];
                var act = origin.Actions.Find(a => a.Id == turn.ActionId);
                if (act?.Exchange is { } deal && (!PersonalSignal.Performed(origin, act, turn) ||
                    !(deal.LendGiven && deal.GiveId == item.SourceId && origin.ViewpointId == m.CharacterId &&
                      deal.PersonId == m.SubjectId ||
                      deal.BorrowReceived && deal.ReceiveId == item.SourceId && origin.ViewpointId == m.SubjectId &&
                      deal.PersonId == m.CharacterId))) continue;
                // The loan gives its owner a claim. A stronger practical
                // dependence requires actual use by the borrower on this
                // path, never a look at an unchosen method or locked exit.
                Dependencies.Add(new(m.CharacterId, m.SubjectId, "Outstanding loan",
                    "Both people recorded the loan. The borrower still holds the item.",
                    60, m.Revision, origin.Chapter, null, true));
                if (item.SourceId != null && state.Turns.TakeLast(128).LastOrDefault(t =>
                    t.Revision > m.Revision && At(t.Revision, t.FromSceneId) is { } past &&
                    past.ViewpointId == m.SubjectId && Recognized(past, m.CharacterId, m.SubjectId, t.Revision) &&
                    past.Actions.Find(a => a.Id == t.ActionId) is { Object: { Missing: false, Access: "carried" } need } acted &&
                    need.ItemId == item.SourceId && PersonalSignal.Performed(past, acted, t)) is { } used)
                {
                    // A private use can tell the borrower more about their
                    // dependence. It gives the lender no extra information.
                    Dependencies.Add(new(m.CharacterId, m.SubjectId, "Use of a borrowed item",
                        "The borrower needed this item to complete a task.",
                        80, used.Revision, book.FindScene(used.FromSceneId)!.Chapter, null, true, HolderAware: false));
                }
            }

            var bounded = state with { SocialHistory = changes.ToList() };
            foreach (var c in changes.Reverse().Where(c => c.Promise != null).DistinctBy(c => c.Promise!.Origin).Take(24))
            {
                if (c is not { Kind: "agreement", Response: "accepted", Promise: { Status: "accepted", MessageId: null } duty } ||
                    c.ActorId != duty.Debtor || c.SubjectId != duty.Creditor ||
                    At(c.Revision, c.SceneId) is not { } origin || !Negotiations.Actionable(bounded, duty) ||
                    !Recognized(origin, duty.Debtor, duty.Creditor, c.Revision) ||
                    !direct.Any(d => d.Revision == c.Revision && (d.From == duty.Debtor && d.To == duty.Creditor ||
                        d.From == duty.Creditor && d.To == duty.Debtor))) continue;
                // A commitment is a claim on a particular task. It does
                // not imply general obedience or exclusive dependence.
                Dependencies.Add(new(duty.Creditor, duty.Debtor, "Accepted commitment",
                    "Both parties know the undertaking. It remains outstanding.",
                    65, c.Revision, origin.Chapter, duty.Deadline, false));
            }

            // Only a named inquiry and its verified, current answer show
            // reliance on a particular source. A bystander gets no claim.
            foreach (var t in history.Exchanges.AsEnumerable().Reverse().Where(t => t.Kind == "answer")
                .DistinctBy(t => (t.From, t.To, t.Topic)).Take(24))
            {
                if (t.Received is not { Confidential: false } receipt || !KnowledgeHistory.Current(state, receipt) ||
                    At(t.Revision, receipt.SceneId) is not { } origin || !Recognized(origin, t.From, t.To, t.Revision) ||
                    !ReferenceEquals(receipt, KnowledgeHistory.Preferred(state, t.To, t.Topic))) continue;
                var relevant = KnowledgeHistory.Evidence(state, t.To, t.Topic);
                var separate = KnowledgeHistory.Supporting(state, relevant).Any(m =>
                    KnowledgeHistory.Direct(m) || EvidenceLineage.SourceOf(m) != EvidenceLineage.SourceOf(receipt));
                if (separate) continue;
                Dependencies.Add(new(t.From, t.To, "Information source",
                    "The listener requested this report and has no independent confirmation.",
                    60, t.Revision, t.Chapter, receipt.ValidUntil, true, HolderAware: false));
            }
        }
    }
}
