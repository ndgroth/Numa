namespace Numa.Core;

public sealed record RelationshipJourney(string Course,int FirstTurn,int LatestTurn,int OpenIncidents,
    int ActsOfSupport,int[] TurningPoints,string? Delivery);

public static partial class ProfileTimeline
{
    // An apology, relief and accepted repair are different events. Never
    // infer restoration from a score merely returning to an earlier value.
    public static RelationshipJourney? Journey(BookEdition book,Reading state,string actor,string other)
    {
        if (actor==other || state.Revision!=state.Turns.Count || state.Branch!=null ||
            !CanRecall(book,state,actor,other,out var scene) || !RecallAllowed(scene,state,actor,other) ||
            AuthorialIntegrity.Protected(book,scene) || AuthorialIntegrity.CharacterProtected(book,actor) ||
            AuthorialIntegrity.CharacterProtected(book,other) ||
            !Experiences(book,state,scene).Encounters.TryGetValue((actor,other),out var pair)) return null;
        var owners=book.ProfileIdentities.At(actor,other,scene.Chapter);
        bool OnPath(int revision,int chapter) => revision>0 && revision<=state.Revision &&
            book.ProfileIdentities.At(actor,other,chapter)==owners;
        var landmarks=TurningPoints(book,state,actor,other).Where(t=>t.Trait=="respect" &&
            OnPath(t.Revision,t.Chapter)).Take(32).OrderBy(t=>t.Revision).ToArray();
        var support=Episodes(book,state,actor,other).Where(e=>OnPath(e.Revision,e.Chapter) &&
            e.Kind is "support" or "gratitude" && e.Witnesses.Contains(actor)).Select(e=>e.Revision).Distinct().ToArray();
        var turns=landmarks.Select(t=>t.Revision).Concat(support).Distinct().Order().ToArray();
        if (turns.Length==0) return null;
        var unsettled=landmarks.Count(t=>t.Change<0 && pair.Unsettled.Contains(t.Revision));
        var last=landmarks.LastOrDefault();
        var course=unsettled>0 ? (support.Any(n=>n>landmarks.Last(t=>t.Change<0).Revision)
            ? "support after a breach" : "unsettled") : last?.Kind switch
        {
            "repair"=>"repaired",
            "relief"=>"pressure withdrawn",
            _ when support.Length>1=>"sustained support",
            _=>"developing"
        };
        var delivery=course switch
        {
            "repaired"=>"Allow measured warmth without erasing earlier caution.",
            "pressure withdrawn"=>"Ease the delivery without suggesting forgiveness.",
            "support after a breach"=>"Keep courtesy and reserve together.",
            "unsettled"=>"Keep answers deliberate without implying new assent.",
            "sustained support"=>"Allow familiar phrasing without inventing shared details.",
            _=>null
        };
        return new(course,turns[0],turns[^1],unsettled,support.Length,turns.TakeLast(12).ToArray(),delivery);
    }
}
