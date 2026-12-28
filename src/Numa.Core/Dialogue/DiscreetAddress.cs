namespace Numa.Core;

// Knowing who somebody is, having told them that you know and saying it
// in front of other people are three different facts.
public sealed record DiscreetAddress(string PublicName,IReadOnlyList<string> Withheld,
    string? RecognitionFact=null,string? DisclosureFact=null,string? PrivateReply=null)
{
    // Positive evidence of company can close a private channel even where
    // the bystander is not a conversation partner or a verified witness.
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? CompanyCue { get; init; }

    internal static bool Includes(string line,string phrase) =>
        (" "+StoryEngine.NormalizeWords(line)+" ").Contains(" "+StoryEngine.NormalizeWords(phrase)+" ",StringComparison.Ordinal);

    public bool Permits(string line)=>Withheld.All(phrase=>!Includes(line,phrase));

    public bool Valid(BookEdition book,Scene scene,ExchangeRule rule)
    {
        bool Knows(string id,string actor,bool shared) => book.Facts.Any(f=>f.Id==id &&
            f.Kind is "knowledge" or "memory" && f.KnownTo.Contains(actor) &&
            f.KnownTo.Contains(scene.ViewpointId)==shared);
        if (string.IsNullOrWhiteSpace(PublicName) || PublicName.Length>100 ||
            !CommunicationProfile.ValidSignal(PublicName) ||
            Withheld is not {Count:>=1 and <=12} || Withheld.Any(p=>string.IsNullOrWhiteSpace(p) ||
                p.Length>120 || p.Any(char.IsControl) || !p.Any(char.IsLetterOrDigit)) ||
            Withheld.DistinctBy(StoryEngine.NormalizeWords).Count()!=Withheld.Count ||
            CompanyCue!=null && (!PrivatePurpose.Line(CompanyCue,240) || CompanyCue.Length<6 ||
                !scene.Passage.Contains(CompanyCue,StringComparison.Ordinal)) ||
            !Permits(PublicName) || !Includes(rule.Reply,PublicName) && !Includes(rule.Second,PublicName) ||
            RecognitionFact!=null && !Knows(RecognitionFact,rule.TargetId,false) ||
            DisclosureFact!=null && !Knows(DisclosureFact,rule.TargetId,true) ||
            PrivateReply!=null && (DisclosureFact==null || PrivateReply.Length is <3 or >180 ||
                !CommunicationProfile.ValidSignal(PrivateReply) || PrivateReply.Any(char.IsControl) ||
                SpeechAttribution.QuotationRanges(PrivateReply).Any())) return false;
        return Protects(rule);
    }

    internal bool Protects(ExchangeRule rule) =>
        new[]{rule.Reply,rule.Second,rule.PublicReply,rule.Gesture,rule.Apology,rule.Withdraw,rule.Insist,
            rule.Explain,rule.Appraisal?.Amused,rule.Appraisal?.Angry,rule.Appraisal?.Laugh,rule.Appraisal?.Dismissal,
            rule.Appraisal?.PublicAmused,rule.Appraisal?.PublicAngry,
            rule.FollowThrough?.Attempt,rule.FollowThrough?.Summons}.OfType<string>().All(Permits);

    internal bool SharedInPrivate(Scene scene,Reading state,string listener) =>
        CompanyCue==null && DisclosureFact!=null && state.Facts.Contains(DisclosureFact) &&
        (RecognitionFact==null || state.Facts.Contains(RecognitionFact)) &&
        ConfrontationAccess.IsPrivate(scene,state,listener);

    internal static bool Restricted(Scene scene,Reading state,string listener) =>
        scene.Canonical.People.Exists(p => p.Id == listener && p.LocalAddress) ||
        scene.VoiceFor(listener)!=null ||
        scene.Exchanges?.Any(r=>r.TargetId==listener && r.Address is {} identity &&
            !identity.SharedInPrivate(scene,state,listener))==true;
}
