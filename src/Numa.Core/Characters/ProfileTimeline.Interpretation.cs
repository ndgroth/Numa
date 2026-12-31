namespace Numa.Core;

// These are a particular witness's revisable readings of delivered conduct.
// Neither the original words nor the actor's actual purpose belongs here.
public sealed record ActorInterpretation(int Revision,int Minute,string Signal,string Meaning,string Impulse,
    string Status,int Confidence,int? RevisitedAt);

public static partial class ProfileTimeline
{
    private static PairHistory? ObservedPair(BookEdition book,Reading state,string observer,string other)
    {
        if (!CanConsider(book,state,observer,other,out var here) || !AuthorialIntegrity.CanRewrite(book,here) ||
            AuthorialIntegrity.CharacterProtected(book,observer) || AuthorialIntegrity.CharacterProtected(book,other))
            return null;
        return Experiences(book,state,here).Encounters.GetValueOrDefault((observer,other));
    }

    public static IReadOnlyList<ActorInterpretation> Interpretations(BookEdition book,Reading state,string observer,
        string other)
    {
        if (ObservedPair(book,state,observer,other) is not {} pair) return [];
        var readings=new List<ActorInterpretation>();
        var appraisals=pair.Appraisals.TakeLast(24).ToLookup(a=>a.Revision);
        foreach (var contact in pair.Contacts.TakeLast(24))
        {
            var cue=appraisals[contact.Revision].FirstOrDefault();
            var (meaning,impulse)=contact.Outcome switch
            {
                "Concern" or "Breach"=>("A reason to check reliability","verify"),
                "Pressure" or "Demand"=>("A possible challenge to a boundary","pause"),
                "Refusal"=>("A limit to respect","pause"),
                "Thanks" or "Support"=>("A possible opening for cooperation","listen"),
                "Repair" or "Apology" or "Withdrawal"=>("A reason to reconsider an earlier impression","reassess"),
                "Request" or "Proposition" or "Bargain"=>("An invitation to consider terms","consider"),
                _=>("","")
            };
            if (cue==null && meaning.Length==0) continue;
            var at=contact.Revision;
            var strength=cue?.Confidence ?? Math.Clamp(contact.Strength,35,65);
            var decision=cue?.Impulse ?? impulse;
            // A new signal changes the weight of an impression. Only a
            // verified repair can actually settle the earlier incident.
            int prior=readings.FindLastIndex(i=>i.Status is "tentative" or "reinforced");
            if (prior>=0 && readings[prior] is {} earlier && earlier.Revision<at)
            {
                if (earlier.Impulse==decision) strength=Math.Min(85,strength+6);
                else if (earlier.Impulse is "verify" or "pause" or "distance" && decision=="listen" ||
                    earlier.Impulse=="listen" && decision is "verify" or "pause" or "distance")
                    readings[prior]=earlier with { Status="reconsidered",RevisitedAt=at,
                        Confidence=Math.Max(20,earlier.Confidence-20) };
            }
            var resolved=contact.ResolvedAt;
            var status=resolved.HasValue ? "resolved" :
                prior>=0 && readings[prior].Impulse==decision ? "reinforced" : "tentative";
            readings.Add(new(at,state.Turns[at-1].Minute,cue?.Event ?? contact.Outcome,
                cue?.Meaning ?? meaning,decision,status,resolved.HasValue ? strength/2 : strength,resolved));
        }
        return readings.TakeLast(8).Reverse().ToArray();
    }
}
