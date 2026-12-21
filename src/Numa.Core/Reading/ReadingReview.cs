namespace Numa.Core;

public enum CommitmentKind { Mine, Theirs, Offer, Overdue, Unconfirmed }
public sealed record CommitmentNote(CommitmentKind Kind, string Text, string? Person, bool PastDue)
{
    public int? Origin { get; init; }
    public int? Deadline { get; init; }
    public bool? MyAnswer { get; init; }
    internal bool Counteroffer { get; init; }
    internal bool Disputed { get; init; }
}

// Shared, read-only projections for English questions and the notebook.
// Never resolve an absent participant by consulting the unpublished cast.
internal static partial class ReadingReview
{
    private static bool Available(BookEdition book, Scene scene, Reading state) =>
        state.BookId == book.Id && state.Edition == book.Edition && state.SceneId == scene.Id &&
        ReaderIntentions.Available(scene, state);

    // A missed deadline and a privately completed task look the same to
    // someone who received no further evidence after the original promise.
    internal static string PublicStatus(Reading state, string viewer, Agreement duty)
    {
        if (viewer != duty.Creditor || duty.Status is not ("accepted" or "overdue") ||
            duty.Deadline is not int due || due >= state.Minute) return duty.Status;
        var key = "agreement-" + duty.Origin.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return state.SocialHistory.Exists(s => s.Revision >= duty.Created && s.Revision <= state.Revision &&
            s.Minute > due && s.Minute <= state.Minute && s.ActorId == viewer && s.SubjectId == duty.Debtor &&
            s.Kind == "reaction" && s.Key == key && s.Response == "overdue") ? "overdue" : "unverified";
    }

    internal static bool VisibleTerms(BookEdition? book, Scene scene, Reading state, Agreement agreement)
    {
        var viewer = scene.ViewpointId;
        return (agreement.Debtor == viewer || agreement.Creditor == viewer) &&
            !CharacterReality.Masked(scene,state,agreement.Debtor == viewer ? agreement.Creditor : agreement.Debtor) &&
            (book == null || PassageSafety.Allows(book,scene,state,agreement.Terms));
    }

    internal static IEnumerable<(int? Deadline,string Task,int? Opens)> Duties(BookEdition book, Scene scene, Reading state)
    {
        if (!Available(book,scene,state)) yield break;
        var actor = scene.ViewpointId;
        var agreements = Negotiations.Known(state,actor);
        var linked = agreements.ToDictionary(a => a.Origin);
        var covered = new HashSet<int>();
        foreach (var role in GoalPlanning.Assignments(state,actor))
        {
            if (CharacterReality.Masked(scene,state,role.Partner) ||
                !PassageSafety.Allows(book,scene,state,role.Task)) continue;
            if (role.AgreementId is int id)
            {
                if (linked.TryGetValue(id,out var agreement) && (agreement.Status != "accepted" ||
                    agreement.Debtor != actor || !VisibleTerms(book,scene,state,agreement))) continue;
                if (!covered.Add(id)) continue;
            }
            yield return (role.Deadline,role.Task,role.AvailableFrom);
        }
        foreach (var duty in agreements)
            if (duty.Debtor == actor && duty.Status == "accepted" && !covered.Contains(duty.Origin) &&
                VisibleTerms(book,scene,state,duty))
                yield return (duty.Deadline,duty.Terms,null);
    }

    internal static string? Person(BookEdition book, Scene scene, Reading state, string id)
    {
        if (CharacterReality.Masked(scene,state,id)) return null;
        var name = scene.People.FirstOrDefault(p => p.Id == id && CharacterReality.ActorPresent(scene,state,id))?.Name ??
            state.CharacterMemories.FindLast(m => m.CharacterId == scene.ViewpointId && m.SubjectId == id &&
                m.Revision <= state.Revision && !(m.ReceivedAt > state.Minute) && !(m.ObservedAt > state.Minute) &&
                m.SubjectName != null &&
                (m.Kind is "said-to" or "heard-from" || m.ReportedBy == id && m.Kind is "account-heard" or "account-correction") &&
                ReadingConcepts.Remembered(state,m))?.SubjectName;
        return name != null && PassageSafety.Allows(book,scene,state,name) ? name : null;
    }

    public static IEnumerable<CommitmentNote> Commitments(BookEdition book, Scene scene, Reading state, bool french = false)
    {
        if (!Available(book,scene,state)) yield break;
        var actor = scene.ViewpointId;
        var agreements = Negotiations.Known(state,actor);
        var linked = agreements.Select(p => p.Origin).ToHashSet();
        var duties = agreements.Select(p => (p.Deadline, Task:p.Terms, Status:PublicStatus(state,actor,p), Mine:p.Debtor == actor,
                Other:p.Debtor == actor ? p.Creditor : p.Debtor, Origin:(int?)p.Origin, p.Proposer))
            .Concat(Cooperation.KnownRoles(state,actor)
                .Where(r => (r.Worker == actor || r.Partner == actor) && (r.AgreementId is not int id || !linked.Contains(id)))
                .Select(r => (r.Deadline, r.Task, r.Status, Mine:r.Worker == actor, Other:r.Worker == actor ? r.Partner : r.Worker,
                    Origin:(int?)null, Proposer:(string?)null)));
        foreach (var (deadline,task,status,mine,other,origin,proposer) in duties.OrderBy(d => d.Deadline ?? int.MaxValue))
        {
            bool late = deadline < state.Minute;
            var kind = status switch
            {
                "offered" or "countered" when !late => CommitmentKind.Offer,
                "claimed" or "disputed" or "unverified" => CommitmentKind.Unconfirmed,
                "overdue" => CommitmentKind.Overdue,
                "accepted" when late => CommitmentKind.Unconfirmed,
                "accepted" => mine ? CommitmentKind.Mine : CommitmentKind.Theirs,
                _ => (CommitmentKind?)null
            };
            if (kind == null || CharacterReality.Masked(scene,state,other)) continue;
            var name = Person(book,scene,state,other);
            var role = mine ? (name == null ? "My part" : $"My part for {name}") : name == null ? "Their part" : $"From {name}";
            var outcome = status switch
            {
                "claimed" => "completion reported, unconfirmed",
                "disputed" => "completion disputed",
                "accepted" when late => "outcome unverified",
                "offered" => "awaiting agreement",
                "countered" => "counteroffer pending",
                _ => status
            };
            var when = deadline is not int due ? "" : late ? $" · {state.Minute - due} min past deadline" :
                due == state.Minute ? " · due now" : $" · {due - state.Minute} min left";
            bool? myAnswer = kind != CommitmentKind.Offer ? null : proposer == other ? true : proposer == actor ? false : null;
            var answer = myAnswer switch { true => " · Your answer needed", false => " · Waiting for their answer", _ => "" };
            var line = $"{task} · {role} · {outcome}{answer}{when}";
            if (!PassageSafety.Allows(book,scene,state,line)) continue;
            if (french)
            {
                // Localise the reader's labels, leaving the terms exactly as agreed.
                // Use the same public status and safety checks as the notebook.
                role = mine ? (name == null ? "Ma part" : $"Ma part pour {name}") :
                    name == null ? "Sa part" : $"De la part de {name}";
                outcome = status switch
                {
                    "claimed" => "réalisation annoncée, à confirmer",
                    "disputed" => "réalisation contestée",
                    "offered" => "offre en attente",
                    "countered" => "contre-proposition en attente",
                    "overdue" => "échéance dépassée",
                    "accepted" when !late => "accord conclu",
                    _ => "résultat non confirmé"
                };
                when = deadline is not int limit ? "" : late ? $" · échéance dépassée de {state.Minute-limit} min" :
                    limit == state.Minute ? " · échéance maintenant" : $" · échéance dans {limit-state.Minute} min";
                answer = myAnswer switch { true => " · À moi de répondre", false => " · En attente de sa réponse", _ => "" };
                line = $"{task} · {role} · {outcome}{answer}{when}";
                if (!PassageSafety.Allows(book,scene,state,line)) continue;
            }
            yield return new(kind.Value, line, name, late) { Disputed = status == "disputed",
                Origin = origin, Deadline = deadline, MyAnswer = myAnswer, Counteroffer = status == "countered" };
        }
    }
}
