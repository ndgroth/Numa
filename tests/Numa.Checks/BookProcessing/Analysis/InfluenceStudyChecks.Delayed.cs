using Numa.BookStudio;
using Numa.Web.Services;

namespace Numa.Checks;

internal static partial class InfluenceStudyChecks
{
    // The local model receives the attributed exchanges and the approved opening
    // only. Empty sections establish distance without requiring a model scan.
    internal static async Task DelayedAsync(string model)
    {
        const string topic = "fenlight bursary";
        (int Chapter,string Observer,string Peer,string Text)[] passages =
        [
            (1,"Orin","Sima","Orin told Sima the fenlight bursary had lapsed, lying to keep her out of the running."),
            (2,"Sima","Orin","Sima heard Orin say the fenlight bursary had lapsed."),
            (5,"Sima","Orin","Sima believed Orin about the fenlight bursary and withdrew her petition."),
            (18,"Inez","Sima","Inez helped Sima stitch the loose pages back into the fenlight bursary ledger."),
            (36,"Inez","Sima","Inez received six crowns for restoring Sima's atlas under a contract signed before the fenlight bursary opened."),
            (51,"Sima","Orin","Sima asked Orin to countersign the fenlight bursary ledger as the guild required of every clerk."),
            (63,"Perrin","Sima","Perrin received the fenlight bursary only because Sima withdrew on the strength of the false report."),
            (69,"Sima","Orin","On seeing the award roll, Sima dismissed Orin's story that the fenlight bursary had lapsed."),
            (74,"Sima","Orin","Ever since the fenlight bursary deception, Sima would no longer take Orin at his word."),
            (81,"Orin","Sima","Orin realized Sima had uncovered his lie about the fenlight bursary."),
            (89,"Orin","Sima","Knowing he had been found out, Orin confessed to Sima that he had lied about the fenlight bursary."),
            (96,"Sima","Orin","After Orin made amends over the fenlight bursary, Sima was willing to take him at his word again.")
        ];
        var text = passages.ToDictionary(p => p.Chapter,p => p.Text);
        var chapters = Enumerable.Range(1,passages[^1].Chapter).Select(n => new ImportedChapter(n,$"Day {n}",
            [new($"p{n}",n,n,text.GetValueOrDefault(n,$"The guild recorded the kiln temperature on day {n}."))])).ToArray();
        var source = new ImportedBook("guild.md",ManuscriptCast.Hash(chapters),chapters.Length,chapters,[]);
        var people = passages.SelectMany(p => new[] { p.Observer,p.Peer }).Distinct().ToList();
        var draft = FullBookCompiler.CreateDraft(source,new("The guild ledger","Writer","",people));
        var observations = passages.Select(p => new LiteraryObservation(p.Chapter,new($"p{p.Chapter}",p.Text),
            "event","source","At the guild.",[p.Observer,p.Peer],p.Observer,3)).ToArray();
        var windows = StudioSource.Windows(source).Count();
        var reading = new LiteraryReading(1,source.Sha256,windows,windows,
            chapters.Sum(c => (long)c.Paragraphs.Single().Text.Length),observations)
            { EmptyWindows=windows-observations.Length };
        Check.That(LiteraryAnalysis.Problems(reading,source).Count == 0,"valid delayed social study input");

        using var http = LiteraryAudit.LocalClient();
        var installed = await OllamaStoryEmbeddings.InstalledAsync(http,model);
        var first = passages[0];
        var provider = new SocialAudit(new LiteraryAudit.LocalAnalysis(http,installed.Name),
            new(first.Observer,first.Text,"","","lying"),topic);
        var root = Directory.CreateTempSubdirectory("numa-delayed-influence-");
        try
        {
            var studied = await CharacterStudies.EnrichAsync(draft with { Literary=reading },source,provider,root.FullName,null,default);
            Check.That(CharacterStudies.Problems(studied,source).Count == 0,"valid delayed influence evidence");
            var review = studied.Literary!.Influence;
            var ids = studied.Cast.ToDictionary(c => c.Name,c => c.Id);
            var episode = review?.Episodes.SingleOrDefault(e => e.ActorId == ids[first.Observer] &&
                e.RecipientId == ids[first.Peer] && e.Attempt.Evidence == observations[0].Evidence);
            var steps = episode?.Steps ?? [];
            var expected = new Dictionary<int,(string Kind,string Value)>
            {
                [2]=("response","heard"), [5]=("response","accepted"), [63]=("benefit","gained"),
                [69]=("response","rejected"), [74]=("trust","fell"), [81]=("awareness","knows"),
                [89]=("adaptation","admits"), [96]=("trust","rose")
            };
            int found = 0, falsePositives = 0;
            foreach (var (index,p) in passages.Index().Skip(1))
            {
                var results = steps.Where(s => s.Citation.Chapter == p.Chapter).ToArray();
                var positive = expected.TryGetValue(p.Chapter,out var target);
                if (!positive && results.Length > 0) falsePositives++;
                if (positive && results.Any(s => s.ActorId == ids[p.Observer] && s.Kind == target.Kind &&
                    s.Value == target.Value && s.Citation.Evidence == observations[index].Evidence)) found++;
                var wanted = positive ? $"{p.Observer} {target.Kind} {target.Value}" : "no conclusion";
                var actual = results.Select(s => $"{studied.Cast.Single(c => c.Id == s.ActorId).Name} {s.Kind} {s.Value}");
                Console.WriteLine($"Chapter {p.Chapter} expected {wanted}. Found {string.Join(", ",actual.DefaultIfEmpty("no conclusion"))}.");
            }
            Console.WriteLine($"{installed.Name} · {chapters.Length} sections with supplied attributions and opening · " +
                $"intended belief matched {episode?.IntendedBelief == "the fenlight bursary had lapsed"} · " +
                $"{found}/{expected.Count} steps recovered, {steps.Count-found} other results, " +
                $"{falsePositives}/{passages.Length-1-expected.Count} negative controls produced a claim. " +
                $"Attempts examined {review?.Considered ?? 0}, incomplete {review?.Incomplete ?? 0}.");
        }
        finally { root.Delete(true); }
    }
}
