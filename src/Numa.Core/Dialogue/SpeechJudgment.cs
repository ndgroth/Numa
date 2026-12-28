using System.Text.Json.Serialization;

namespace Numa.Core;

// A blocked means does not remove a threat or give its listener any
// medical, material or private knowledge. Only their own evidence can
// change their estimate. Mood is read at the minute before the words.
public sealed record SpeechJudgment(string? GoodMood,string? BadMood,string Amused,string? Laugh,
    string Angry,string? Dismissal,ClaimCapability? Capability)
{
    public bool RequireAngerForPursuit { get; init; }
    public string? Claim { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? PublicAmused { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? PublicAngry { get; init; }

    public bool ValidLines()
    {
        static bool Line(string text)=>text is {Length:>=3 and <=180} && text.Trim()==text &&
            !text.Any(char.IsControl) && CommunicationProfile.ValidSignal(text) &&
            !SpeechAttribution.QuotationRanges(text).Any();
        return Line(Amused) && Line(Angry) && Amused!=Angry &&
            new[]{Laugh,PublicAmused,PublicAngry,Dismissal,Claim}.OfType<string>().All(Line) &&
            (Dismissal==null || Capability!=null);
    }

    internal bool Valid(BookEdition book,Scene scene,ExchangeRule rule)
    {
        bool Mood(string? key)=>key==null || scene.World?.Reality?.Dispositions.Any(d=>
            d.Key==key && d.ActorId==rule.TargetId && d.Kind=="emotion")==true;
        return rule.Decision=="decline" && ValidLines() &&
            (GoodMood!=null || BadMood!=null || Capability!=null) && Mood(GoodMood) && Mood(BadMood) &&
            (GoodMood==null || GoodMood!=BadMood) &&
            (PublicAmused==null || GoodMood!=null) && (PublicAngry==null || BadMood!=null) &&
            (Capability==null ? Claim==null : Capability.Valid(book,scene) &&
                (Claim!=null || rule.Expression!=null)) &&
            (!RequireAngerForPursuit || BadMood!=null && rule.FollowThrough!=null);
    }

    internal string? Mood(Reading state,string actor)
    {
        if (BadMood is {} bad && CharacterReality.Meets(state,actor,new(bad,"strong"))) return "angry";
        return GoodMood is {} good && CharacterReality.Meets(state,actor,new(good,"strong")) ? "amused" : null;
    }

    public bool Claimed(string words)
    {
        if (Capability==null) return false;
        if (Claim==null) return true;
        var phrase=StoryEngine.NormalizeWords(Claim);
        return phrase.Length>0 && (" "+StoryEngine.NormalizeWords(words)+" ").Contains(" "+phrase+" ",StringComparison.Ordinal);
    }

    internal (string Line,string? Gesture) Choose(BookEdition book,Scene scene,Reading state,ExchangeRule rule,
        string words,string? mood,bool company)
    {
        // A public answer must be safe even when the actor knows more.
        bool aware=Claimed(words) && !company && Capability!.Evaluate(book,scene,state,rule.TargetId).KnownBlocked;
        if (mood=="angry") return (company ? PublicAngry ?? rule.PublicReply : Angry,rule.Gesture);
        if (company) return mood=="amused" ? (PublicAmused ?? rule.PublicReply,Laugh) : (rule.PublicReply,rule.Gesture);
        if (aware && Dismissal!=null) return (Dismissal,mood=="amused" ? Laugh : rule.Gesture);
        return mood=="amused" ? (Amused,Laugh) : (rule.Reply,rule.Gesture);
    }
}

public sealed partial class StoryAction
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public int? CapabilityRule { get; init; }
}
