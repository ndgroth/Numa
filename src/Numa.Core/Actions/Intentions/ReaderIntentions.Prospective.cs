namespace Numa.Core;

public static partial class ReaderIntentions
{
    // Older natural orders normalize to "when: ... then ...". Preserve that
    // syntax for places and times, but use receipt-based triggers where possible.
    private static string ProspectiveOrder(BookEdition book,string request)
    {
        if (book.FormatVersion < 21 || !request.StartsWith("when:",StringComparison.OrdinalIgnoreCase)) return request;
        int next=request.IndexOf(" then ",StringComparison.OrdinalIgnoreCase);
        if (next<=5) return request;
        string words=StoryEngine.MatchText(request[5..next]);
        return words.Contains(" mentions ",StringComparison.Ordinal) || words.Contains("enough money",StringComparison.Ordinal) ||
            words.EndsWith(" arrives",StringComparison.Ordinal) || words.EndsWith(" replies",StringComparison.Ordinal) ||
            words.EndsWith(" responds",StringComparison.Ordinal) || words.EndsWith(" refuses",StringComparison.Ordinal)
            ? "When " + request[5..].Trim() : request;
    }

    // Keep the reader's own wording. Looking up an unavailable label now
    // would confirm a delivery, message or balance before the actor saw it.
    private static FollowUpPlan FutureAction(Scene scene,string request)
    {
        if (request.Contains(';') || request.Contains(" and then ",StringComparison.OrdinalIgnoreCase) ||
            request.EndsWith('?') || StoryEngine.MatchText(request).Length == 0)
            throw new InvalidOperationException("Specify one action for later confirmation.");
        return new(scene.Id,request) { Prospective=true };
    }

    private static WatchCondition? FutureCondition(Scene scene,Reading state,string clause,string request)
    {
        if (clause is "have enough" or "have enough money" or
            "i can afford it" or "can afford it" or "there is enough money" or "the balance covers it")
            return new("funds") { Fallback=FutureAction(scene,request) };

        foreach (var noun in new[] { "delivery","package","parcel","shipment" })
            if (clause == $"the {noun} arrives" || clause == $"the {noun} is delivered" ||
                clause == $"{noun} arrives" || clause == $"my {noun} arrives")
                return new("delivery",noun) { Fallback=FutureAction(scene,request) };

        var parts = clause.Split(" mentions ",2,StringSplitOptions.TrimEntries);
        if (parts.Length != 2) return null;
        var topic = parts[1];
        if (topic.EndsWith(" again",StringComparison.Ordinal)) topic = topic[..^6];
        if (topic.StartsWith("the ",StringComparison.Ordinal)) topic=topic[4..];
        if (topic.Length is < 2 or > 80) throw new InvalidOperationException("Name one short subject to listen for.");
        var partners = CharacterDialogue.Partners(scene).Where(p => !p.Masked &&
            CharacterReality.ActorPresent(scene,state,p.Id) && CharacterDialogue.CanConvey(scene,scene.ViewpointId,p.Id));
        var matches = (parts[0] is "she" or "he" or "they" ? partners : partners.Where(p =>
            p.Aliases.Append(p.Name).Any(name => StoryEngine.MatchText(name) == parts[0]))).Take(4).ToArray();
        if (matches.Length > 1)
            throw new ClarificationNeeded(matches.Select(p => $"If {p.Name} mentions the {topic}, {request}").ToArray(),
                "Whose words should trigger the reminder?");
        if (matches is not [var person]) throw new InvalidOperationException("Name one visible conversation partner.");
        var words = StoryEngine.MatchText(request) switch
        {
            "ask where she found it" or "ask where he found it" or "ask where they found it" or
            "ask her where she found it" or "ask him where he found it" or "ask where it was found" =>
                $"Where did you find the {topic}?",
            "ask who gave it to her" or "ask who gave it to him" or "ask who gave it to them" =>
                $"Who gave you the {topic}?",
            _ => null
        };
        var following = words == null ? FutureAction(scene,request) :
            new FollowUpPlan(scene.Id,$"Ask {person.Name}, “{words}”",Contact:person.Id,Words:words) { Prospective=true };
        return new("mention",topic) { Fallback=following with { Speaker=person.Id } };
    }

    // Only the currently eligible pool can resolve this intent, even when
    // the sign was observed earlier at another site or on an earlier turn.
    private static StoryAction? FutureMatch(Scene scene,Reading state,IReadOnlyList<StoryAction> pool,WatchCondition watch)
    {
        if (watch.Fallback is not { Prospective:true, Contact:null } plan) return null;
        string text = StoryEngine.MatchText(plan.Label);
        bool pronoun = text is "open his message" or "open her message" or "open their message" or
            "open his reply" or "open her reply" or "open their reply" or "open the reply" or "open it";
        bool Matches(StoryAction action)
        {
            if (action.IsReaderControl || action.IsIncidental) return false;
            bool label = action.Aliases.Append(action.Label).Any(name => StoryEngine.MatchText(name) == text);
            if (watch.Kind == "reply" && action.Message is { Kind:"read" } read)
                return (label || pronoun) && state.SocialHistory.Exists(s => s.Revision > watch.SinceRevision &&
                    s.Revision <= state.Revision && s.ActorId == scene.ViewpointId &&
                    s.Message is { RecipientStatus:"delivered", IsReply:true } m && m.Id == read.Id &&
                    m.Recipient == scene.ViewpointId && (watch.Subject == null || m.Sender == watch.Subject));
            if (watch.Kind == "funds")
                return label && Enough(state,scene.ViewpointId,action);
            return label;
        }
        var eligible = pool.Where(Matches).Take(2).ToArray();
        return eligible is [var one] ? one : null;
    }

    private static bool Enough(Reading state,string actor,StoryAction action)
    {
        // Pool eligibility has already checked current custody and expense.
        // Require an explicit known threshold or debit as financial evidence.
        return action.SituationRequires.Any(r => r.AtLeast > 0 &&
            Situations.Last(state,r.SituationId,actor)?.Value >= r.AtLeast) ||
            action.SituationChanges.Any(c => c.Delta < 0 &&
            Situations.Last(state,c.SituationId,actor)?.Value >= -c.Delta);
    }

    private static bool FutureObserved(BookEdition book,Scene scene,Reading before,Reading after,WatchCondition watch)
    {
        string viewer = scene.ViewpointId;
        if (watch.Kind == "funds")
        {
            if (!after.SituationHistory.Any(s => s.Revision > watch.SinceRevision && s.KnownTo.Contains(viewer)))
                return false;
            return FutureMatch(scene,after,StoryEngine.Available(book,after),watch) is { } choice &&
                (choice.SituationRequires.Any(r => r.AtLeast > 0 &&
                    Situations.Last(after,r.SituationId,viewer)?.Revision > watch.SinceRevision) ||
                 choice.SituationChanges.Any(c => c.Delta < 0 &&
                    Situations.Last(after,c.SituationId,viewer)?.Revision > watch.SinceRevision));
        }
        if (watch.Kind == "mention")
            return after.CharacterMemories.Skip(before.CharacterMemories.Count).Any(m =>
                m.CharacterId == viewer && m.SubjectId == watch.Fallback?.Speaker &&
                m.Kind is "heard-from" or "overheard-speech" or "account-heard" &&
                (" " + StoryEngine.MatchText(m.Item) + " ").Contains(" " + watch.Subject + " ",StringComparison.Ordinal));
        if (watch.Kind != "delivery") return false;
        foreach (var receipt in after.CharacterMemories.Skip(before.CharacterMemories.Count))
        {
            if (receipt.CharacterId != viewer || receipt.Kind is not ("event-observation" or "received-item")) continue;
            var text = " " + StoryEngine.MatchText(receipt.Item) + " ";
            foreach (var noun in new[] { "delivery", "parcel", "package", "shipment" })
            {
                if (watch.Subject != "delivery" && noun != watch.Subject) continue;
                if (receipt.Kind == "received-item" && text.Contains(" " + noun + " ",StringComparison.Ordinal)) return true;
                if (new[] { "arrives", "has arrived", "arrived", "is here", "is delivered", "was delivered", "has been delivered" }
                    .Any(verb => text.Contains($" {noun} {verb} ",StringComparison.Ordinal))) return true;
            }
        }
        return false;
    }
}
