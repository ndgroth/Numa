namespace Numa.Core;

public sealed record ReaderExpectation(string Expected,string Status,int Confidence,int Samples,int FirstTurn,
    int LatestTurn,int? ChallengedAt);

public static partial class ProfileTimeline
{
    // A broad expectation of a reader's conduct is distinct from predicting
    // how a character will answer one exact question. Learn only from the
    // witness's own comparable encounters with the current viewpoint.
    public static ReaderExpectation? Expectation(BookEdition book,Reading state,string observer,string other)
    {
        if (book.FindScene(state.SceneId) is not {} here || here.ViewpointId!=other ||
            ObservedPair(book,state,observer,other) is not {} pair) return null;
        var samples=new List<(int At,string Kind)>();
        (string Channel,bool Company)? context=null;
        foreach (var hit in pair.Contacts.TakeLast(48).Reverse())
        {
            if (hit.ResolvedAt!=null || hit.Context?.Channel=="reply" ||
                book.FindScene(state.Turns[hit.Revision-1].FromSceneId) is not {} origin ||
                origin.ViewpointId!=other || origin.HistoryScope!=here.HistoryScope ||
                book.ProfileIdentities.At(observer,other,origin.Chapter)!=
                    book.ProfileIdentities.At(observer,other,here.Chapter)) continue;
            string? kind=hit.Outcome switch
            {
                "Support" or "Thanks"=>"cooperation",
                "Pressure" or "Demand"=>"pressure",
                "Concern" or "Breach"=>"a need for caution",
                "Apology" or "Repair" or "Withdrawal"=>"an attempt at repair",
                "Refusal"=>"a refusal",
                "Question"=>"another question",
                "Request" or "Proposition" or "Bargain"=>"another request",
                _=>null
            };
            if (kind==null) continue;
            var occasion=(hit.Context?.Channel ?? "encounter",hit.Context?.InCompany ?? false);
            context??=occasion;
            if (occasion!=context || samples.Any(s=>s.At==hit.Revision)) continue;
            samples.Add((hit.Revision,kind));
            if (samples.Count==8) break;
        }
        if (samples.Count<2) return null;
        // Two independent examples establish a tentative pattern. A single
        // exception lowers confidence immediately. Two consecutive exceptions
        // of the same kind can replace it. A different branch has no residue.
        string? expected=null,last=null;
        int confidence=0;
        int? challenge=null;
        string status="tentative";
        foreach (var (at,kind) in samples.AsEnumerable().Reverse())
        {
            if (kind==expected)
            {
                confidence=Math.Min(88,confidence+10);
                status="reinforced";
            }
            else if (kind==last)
            {
                status=expected==null ? "tentative" : "revised";
                expected=kind;
                confidence=60;
            }
            else if (expected!=null)
            {
                challenge=at;
                confidence=Math.Max(20,confidence-30);
                status="challenged";
            }
            last=kind;
        }
        return expected==null ? null : new(expected,status,confidence,samples.Count,samples[^1].At,samples[0].At,challenge);
    }
}
