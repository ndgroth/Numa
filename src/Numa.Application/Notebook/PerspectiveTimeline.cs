using Numa.Core;

namespace Numa.Web.Services;

public sealed record PerspectiveNote(string Topic,string Kind,string Text,string Label,int Chapter,int Revision,
    string? Other,bool Current)
{
    public bool French { get; init; }
}

public static class PerspectiveTimeline
{
    private const int Limit = 64;

    public static IReadOnlyList<PerspectiveNote> For(PublishedBook published,SavedRun save) => For(published,save,null);

    internal static IReadOnlyList<PerspectiveNote> For(PublishedBook published,SavedRun save,
        IReadOnlyList<AccountReview.Entry>? reviewed)
    {
        var book = published.Book;
        var state = save.State;
        if (state.BookId != book.Id || state.Edition != book.Edition ||
            book.FindScene(state.SceneId) is not { } here || save.Moments.Count == 0 ||
            save.Moments[^1].SceneId != here.Id || save.Moments[^1].Detour != null ||
            here.ViewpointId == "source-narrator" || here.ReplyReturn != null || PovChoices.IsPicker(book,here) ||
            state.Branch != null || ReadingWorld.Position(state) >= 0) return [];

        var french = StoryEnvironment.French(book);
        ushort mask = here.Perspectives.Count != 0 && LiteraryArrival.Observed(published,save,here,null)
            ? PerspectiveHistory.Observed(book,here,state) : (ushort)0;
        // The audit proves a fact was earned. Its authored outcome may
        // still have been replaced, shortened or left out of this reading.
        bool Displayed(PerspectiveRecord row)
        {
            int index = save.Moments.Count-1-(state.Revision-row.Revision);
            return index >= 0 && index < save.Moments.Count &&
                save.Moments[index] is { Detour:null } moment && moment.ViewpointId == here.ViewpointId &&
                moment.JournalText.StartsWith(row.Evidence.Quote,StringComparison.Ordinal) &&
                (moment.Narration == null || moment.Narration.PrefixLength >= row.Evidence.Quote.Length);
        }
        var notes = new List<PerspectiveNote>();
        var records = PerspectiveHistory.For(book,here,state,here.ViewpointId,mask,reviewed).Reverse().Take(Limit)
            .Concat(PerspectiveHistory.Decisions(book,here,state).Where(Displayed).Take(Limit))
            .OrderByDescending(r => r.Revision).Take(Limit);
        foreach (var row in records)
        {
            if (!PerspectiveHistory.Visible(book,here,state,row)) continue;
            var evidence = row.Evidence;
            notes.Add(new(evidence.Topic,evidence.Kind,evidence.Quote,Label(evidence.Kind,french),
                row.Scene.Chapter,row.Revision,row.Other,row.Current) { French=french });
        }
        return notes;
    }

    private static string Label(string kind,bool french) => kind switch
    {
        "knows" => french ? "Je sais" : "I know",
        "suspects" => french ? "Je soupçonne" : "I suspect",
        "believes" => french ? "Je crois" : "I believe",
        "intends" => french ? "Mon intention" : "I intend",
        "pretends" => french ? "J’ai fait semblant devant" : "I pretended in front of",
        "withholds" => french ? "Je l’ai caché à" : "I kept this from",
        "tells" => french ? "J’ai dit à" : "I told",
        "heard" => french ? "J’ai entendu de la part de" : "I heard from",
        "estimates" => french ? "Ce que je pense que l’autre sait" : "What I think they know",
        "retracts" => french ? "J’ai retiré mes propos" : "I took this back",
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };
}
