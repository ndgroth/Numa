namespace Numa.Core;

internal sealed record WitnessedSpeech(int Revision, int Minute, string? Person, string Kind,
    string Line, SpokenSpan? Speech)
{
    internal string Note => $"Minute {Minute} · {Line}";
}

public static partial class SocialDynamics
{
    // Reconstruct from the observer's own receipts only. The scheduled script
    // may contain replies that were skipped or words this observer missed.
    internal static IEnumerable<WitnessedSpeech> Overheard(BookEdition book, Scene scene, Reading state,
        bool thisTurn=false)
    {
        if (state.BookId != book.Id || state.Edition != book.Edition || state.SceneId != scene.Id ||
            !ReaderIntentions.Available(scene,state)) yield break;
        var viewer = scene.ViewpointId;
        var recent = state.CharacterMemories.AsEnumerable().Reverse();
        if (thisTurn) recent = recent.TakeWhile(m => m.Revision == state.Revision);
        foreach (var m in recent.Where(m => m.CharacterId == viewer && m.SubjectId != viewer && !m.Confidential &&
            m.Revision <= state.Revision && (m.Kind == "overheard-speech" || Attention.Partial(m)) &&
            (!thisTurn || m.BackgroundDelivery != null && m.SceneId == scene.Id)).Take(128))
        {
            if (KnowledgeHistory.LearnedMinute(state,m) > state.Minute || !ReadingConcepts.Remembered(state,m) ||
                CharacterReality.Masked(scene,state,m.SubjectId)) continue;
            string? name = m.SubjectName;
            if (name != null && !PassageSafety.Allows(book,scene,state,name)) name = null;
            string who = name ?? "Someone";
            string line;
            SpokenSpan? speech = null;
            if (m.Kind=="overheard-speech" && m.ReportedSpeech)
                line=IncidentalActions.MemoryDescription(m with {SubjectName=name});
            else if (m.Kind == "overheard-speech")
            {
                string quote = $"“{m.Item}”";
                line = $"{who} said, {quote}";
                if (name != null && scene.At(state).People.Any(p => p.Id == m.SubjectId && p.Name == name && !p.Masked))
                    speech = new(line.Length-quote.Length,quote.Length,m.SubjectId)
                        { Delivery=m.BackgroundDelivery is "say" or "partial" ? null : m.BackgroundDelivery };
            }
            else line = m.Kind switch
            {
                "speech-fragment" => $"Only part of what {name ?? "the speaker"} said was audible. “{m.Item}”",
                "visible-exchange" => $"{who} was speaking out of earshot.",
                _ => $"{who} spoke in an unfamiliar language."
            };
            if (PassageSafety.Allows(book,scene,state,line))
                yield return new(m.Revision,KnowledgeHistory.ObservedMinute(state,m),name,m.Kind,line,speech);
        }
    }
}
