using Numa.Core;

namespace Numa.BookStudio;

// A device, a quoted voice and a remembered encounter cannot add a participant.
internal sealed record ProposedPerception(string Kind,string Source,string Outcome,string Sight,string Hearing,
    string Attention,string Awareness,string Evidence,string Alternative,string Consequence)
{
    public string? RoleId { get; init; }
    public string? Gesture { get; init; }
    public string? Spoken { get; init; }

    internal bool Valid(BookEdition book,ThemeAnnotation entry)
    {
        static bool Text(string? s,int limit) => s is {Length:>=6} && s.Length<=limit &&
            s.Trim()==s && !s.Any(char.IsControl);
        static bool Channel(string value) => value is "supported" or "possible" or "unknown" or "blocked";
        return book.FindScene(entry.Site.SceneId) is {} scene &&
            (Kind=="person" ? !string.IsNullOrEmpty(RoleId) && RoleId!=scene.ViewpointId &&
                book.Characters.Any(p=>p.Id==RoleId) : Kind is "device" or "unresolved" && RoleId==null) &&
            Text(Source,260) && scene.Passage.Contains(Source,StringComparison.Ordinal) &&
            (Spoken==null || Kind=="person" && Hearing=="supported" && Text(Spoken,602) &&
                Source.Length<=240 && scene.Actions.Any(a=>a.Id==entry.Site.ActionId && a.Speech.Any(s=>
                    s.CharacterId==scene.ViewpointId && s.Length==Spoken.Length &&
                    a.Passage.AsSpan(s.Start,s.Length).SequenceEqual(Spoken)))) &&
            (Gesture==null || Spoken!=null && Sight=="supported" && Text(Gesture,240) &&
                scene.Actions.Any(a=>a.Id==entry.Site.ActionId && a.Passage.Contains(Gesture,StringComparison.Ordinal))) &&
            Text(Outcome,260) && scene.Actions.Any(a=>a.Id==entry.Site.ActionId && a.Passage.Contains(Outcome,StringComparison.Ordinal)) &&
            Channel(Sight) && Channel(Hearing) && Attention is "open" or "concealed" or "divided" or "uncertain" &&
            Awareness is "noticed" or "suspected" or "unestablished" &&
            Text(Evidence,400) && Text(Alternative,400) && Text(Consequence,400) &&
            new[]{Evidence,Alternative,Consequence}.Distinct(StringComparer.OrdinalIgnoreCase).Count()==3;
    }
}

internal sealed record AudienceReview(bool Listed,bool Watches,bool Listens,bool Seen,string Hearing,bool Spoken,
    string Recommendation)
{
    internal PerceptionTrial? Trial { get; init; }
    internal static AudienceReview Review(Scene scene,StoryAction action,Reading after,ProposedSubtext proposal)
    {
        var study=proposal.Perception;
        var observers=scene.People.Where(p=>study==null ? p.Name==proposal.Observer : p.Id==study.RoleId)
            .Take(2).ToArray();
        var person=observers is [var match] ? match : null;
        HashSet<string> recorded=person==null ? [] : after.CharacterMemories.TakeLast(256)
            .Where(m=>m.Revision==after.Revision && m.CharacterId==person.Id &&
                m.SubjectId==scene.ViewpointId && m.SceneId==scene.Id).Select(m=>m.Kind).ToHashSet(StringComparer.Ordinal);
        bool seen=person!=null && (after.Turns[^1].Response?.Witnesses.Contains(person.Id)==true ||
            recorded.Contains("witnessed-action"));
        var heard=recorded.Contains("heard-from") ? "addressed" :
            recorded.Contains("overheard-speech") ? "overheard" : recorded.Contains("speech-fragment") ? "fragment" :
            recorded.Contains("unfamiliar-speech") ? "unfamiliar language" :
            recorded.Contains("heard-action") ? "sound only" : "unconfirmed";
        bool spoken=ThematicSite.Speaks(scene,action);
        string Recommendation()
        {
            if (study?.Kind=="device") return "Review the recording or transmission. A device does not establish a human witness.";
            if (study?.Kind=="unresolved") return "Resolve the identity from local evidence before adding a participant.";
            if (person==null) return "No matching participant. Verify physical presence and the correct local identity before adding anyone.";
            if (!seen && study?.Sight=="supported")
                return person.ObservesActions ? "Check the visible gesture and the actual sightline." :
                    "Review the cited visual evidence before allowing this person to watch.";
            if (heard=="unconfirmed" && study?.Hearing=="supported")
                return spoken ? "Verify the speaker and recipient. Bind the actual spoken line and check audibility." :
                    "There is no attributed viewpoint line here. Check whether the exchange belongs elsewhere.";
            if (seen) return "A sighting supports the visible action alone. Keep any interpretation separate.";
            return "Retain the gap unless the source establishes another observation.";
        }
        return new(person!=null,person?.ObservesActions==true,person?.HearsSpeech==true,seen,heard,spoken,Recommendation());
    }
}
