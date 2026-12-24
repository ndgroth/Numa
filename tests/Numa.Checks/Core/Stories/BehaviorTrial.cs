using Numa.Core;
using Numa.BookStudio;
using Numa.Web.Services;

namespace Numa.Checks;

// The answer key is used only after the two model calls. Each sample
// receives one observed passage and one later passage, with no cast notes.
internal static class BehaviorTrial
{
    private sealed record Example(string Earlier,string Later,string? Kind);
    private static readonly Example[] Cases =
    [
        new("Orin tucked the ledger into a flour sack.",
            "Orin confessed he had hidden the book to keep the collectors from finding the names.",
            "concealment"),
        new("Mara greeted her brother as a stranger at the platform.",
            "Mara told him she had known him at once but could not risk letting the guard see.",
            "recognition-disclosed"),
        new("Belen refused to let the ferry leave the dock.",
            "Belen explained that she had delayed the departure to give the rescue boat a clear channel.",
            "purpose-revealed"),
        new("Ravi had voted against the night crossing.",
            "Ravi said the new charts had changed his mind and he now favored the voyage.",
            "changed-mind"),
        new("Sabine insisted the children must remain inside the school.",
            "Sabine led them outside because a fire had started in the kitchen.",
            "changed-circumstances"),
        new("Iris told the clerk she had never been inside the archive.",
            "Iris later described signing the register at the archive desk on her first visit a year earlier.",
            "conflicting-accounts"),
        new("Orin tucked the ledger into a flour sack.",
            "Orin bought a new pair of boots for the winter.",null),
        new("Tomas would not tell the guard where the dog had gone.",
            "Tomas sat beside the empty kennels, still silent.",null)
    ];

    internal static async Task LocalAsync(string model)
    {
        using var http = LiteraryAudit.LocalClient();
        var installed = await OllamaStoryEmbeddings.InstalledAsync(http,model);
        var writer = new StoryWriter(new LiteraryAudit.LocalAnalysis(http,installed.Name));
        int correct=0, matched=0;
        foreach (var sample in Cases)
        {
            var match = await writer.ReviewConnectionAsync(sample.Later,
                [new(1,sample.Earlier.Split(' ')[0],sample.Earlier,null)],considerBehavior:true);
            var behavior = match?.Behavior;
            if (sample.Kind == null ? match == null : behavior?.Kind == sample.Kind) correct++;
            if (behavior != null)
            {
                matched++;
                Check.That(behavior.SupportedBy(sample.Earlier,sample.Later) &&
                    match?.Quote == sample.Later,"local interpretation keeps exact anchors");
            }
            Console.WriteLine($"Expected {sample.Kind ?? "abstain"} · observed {behavior?.Kind ?? match?.Relation ?? "abstain"} · {behavior?.Basis}");
            if (behavior != null) Console.WriteLine(behavior.Explanation + " " + behavior.Alternative);
        }
        Console.WriteLine($"{installed.Name} · {correct}/{Cases.Length} category or abstention checks, {matched} explanations.");
    }

    // This is an editorial benchmark of two preselected citations, not a
    // character review. Read from the master without writing a source copy.
    internal static async Task ImportAsync(string model,string path)
    {
        var source = await ManuscriptImporter.ImportAsync(Path.GetFullPath(path),default,false);
        var earlier = source.Chapters.Single(c => c.Number == 33);
        var later = source.Chapters.Single(c => c.Number == 84);
        var a = earlier.Paragraphs.Single(p => p.Text.Contains("said scarf to see",StringComparison.Ordinal));
        var b = later.Paragraphs.Single(p => p.Text.Contains("Since you told me it was my coat",StringComparison.Ordinal));
        var first = a.Text[..(a.Text.IndexOf("correct her.",StringComparison.Ordinal)+"correct her.".Length)];
        var pair = source with
        {
            Chapters=[earlier with { Paragraphs=[a] },later with
                { Paragraphs=[..later.Paragraphs.TakeWhile(p=>p.Id!=b.Id).TakeLast(6),b] }],
            WorldHints=null, WorldFingerprints=null, RevisionReviewKeys=null
        };
        var windows = StudioSource.Windows(pair).Count();
        var reading = new LiteraryReading(1,pair.Sha256,windows,windows,pair.Chapters.SelectMany(c=>c.Paragraphs).Sum(p=>(long)p.Text.Length),
        [
            new(earlier.Number,new(a.Id,first),"choice","source","An earlier exchange.",[],null,3),
            new(later.Number,new(b.Id,b.Text),"event","source","A later exchange.",[],null,3)
        ]);
        using var http = LiteraryAudit.LocalClient();
        var installed = await OllamaStoryEmbeddings.InstalledAsync(http,model);
        var cache = Directory.CreateTempSubdirectory("numa-behavior-audit-");
        try
        {
            var analysis = await LiteraryAnalysis.AnalyzeAsync(pair,reading,
                new LiteraryAudit.LocalAnalysis(http,installed.Name),cache.FullName,null,default);
            Check.That(LiteraryAnalysis.Problems(analysis.Reading,pair).Count == 0,
                "the selected source citations must survive editorial validation");
            Console.WriteLine($"Nika 33 → 84 · {analysis.Threads.Count} retained developments · {analysis.Reading.UnverifiedGroups} incomplete reviews.");
            foreach (var review in analysis.Reading.Reviews)
                Console.WriteLine($"{review.Decision} · {review.Relation} · {review.Behavior?.Kind ?? "no reader explanation"}");
        }
        finally { cache.Delete(true); }
    }
}
