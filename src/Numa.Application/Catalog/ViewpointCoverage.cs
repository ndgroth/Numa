using Numa.Core;

namespace Numa.Web.Services;

public readonly record struct ChapterRun(int First, int Last)
{
    public int Length => Last - First + 1;
    internal IReadOnlyList<string>? Labels { get; init; }
    private string Display(int number) => Labels?[number-1] ?? number.ToString();
    public string Label => First == Last ? $"Chapter {Display(First)}" : $"Chapters {this}";
    public override string ToString() => First == Last ? Display(First) : $"{Display(First)}–{Display(Last)}";
}

public sealed record ViewpointCoverage(int Scenes, int TotalChapters, IReadOnlyList<ChapterRun> Runs)
{
    public int Count => Runs.Sum(run => run.Length);
    public bool Baseline { get; init; }
    public string Summary => TotalChapters == 0 ? SceneCount :
        $"{Count} of {TotalChapters} {(TotalChapters == 1 ? "chapter" : "chapters")}" + (Baseline ? "" : $" · {SceneCount}");
    private string SceneCount => $"{Scenes} {(Scenes == 1 ? "scene" : "scenes")}";
    public string Detail => Runs.Count == 0 ? "No numbered chapters" :
        $"{(Count == 1 ? "Chapter" : "Chapters")} {string.Join(", ", Runs)}";

    public static IEnumerable<int> Ticks(int chapters)
    {
        if (chapters <= 0) yield break;
        // Limit labels even on a narrow phone. Each tick sits over a chapter centre.
        var intervals = Math.Min(chapters - 1, 4);
        yield return 1;
        for (var i = 1; i <= intervals; i++)
            yield return 1 + (int)Math.Round((chapters - 1d) * i / intervals);
    }

    public IReadOnlyList<string>? ChapterLabels { get; init; }
    private static IEnumerable<Scene> PlayableScenes(BookEdition book) =>
        book.Scenes.Where(s => !s.Ending && s.HistoryScope == null && s.Id != "choose-viewpoint");
    internal static int ChapterCount(BookEdition book) =>
        PlayableScenes(book).Select(s => s.Chapter).DefaultIfEmpty().Max();

    internal static IReadOnlyDictionary<string, ViewpointCoverage> Index(BookEdition book, IReadOnlyList<string>? labels = null)
    {
        var scenes = PlayableScenes(book);
        int total = ChapterCount(book);
        var index = new Dictionary<string, ViewpointCoverage>(StringComparer.Ordinal);
        foreach (var group in scenes.GroupBy(s => s.ViewpointId))
            index.Add(group.Key, Summarize(group.Select(s => s.Chapter).ToArray(), total, labels));
        // A separate solo picker advertises routes. Count the chapters on each route,
        // including narrated interludes, without borrowing scenes from alternate starts.
        if (PovChoices.PickerScenario(book) is { } picker && book.FindScene(picker) is { } opening)
            foreach (var (person, choice) in PovChoices.ForOpening(book, opening))
                index[person.Id] = Summarize(Route(book, choice.To!).Select(s => s.Chapter).ToArray(), total, labels);
        foreach (var person in book.Characters)
            index.TryAdd(person.Id, new(0, total, []));
        return index;
    }

    internal static ViewpointCoverage Summarize(IReadOnlyCollection<int> chapters, int total, IReadOnlyList<string>? labels)
    {
        var runs = new List<ChapterRun>();
        foreach (var chapter in chapters.Where(n => n > 0).Distinct().Order())
        {
            if (runs.Count > 0 && runs[^1].Last == chapter - 1)
                runs[^1] = runs[^1] with { Last = chapter };
            else
                runs.Add(new(chapter, chapter) { Labels = labels });
        }
        return new(chapters.Count, total, runs) { ChapterLabels = labels };
    }

    private static IEnumerable<Scene> Route(BookEdition book, string first)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal) { first };
        var pending = new Stack<string>();
        pending.Push(first);
        while (pending.TryPop(out var id))
        {
            if (book.FindScene(id) is not { Ending: false, HistoryScope:null } scene || PovChoices.IsPicker(book, scene)) continue;
            yield return scene;
            foreach (var action in scene.Actions)
                if (action.To is { } next && seen.Add(next)) pending.Push(next);
        }
    }
}
