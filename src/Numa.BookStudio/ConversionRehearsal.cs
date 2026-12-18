using System.Diagnostics;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.BookStudio;

// Only aggregate results leave the temporary workspace. The first compilation
// has no cast list, adaptation, provider or access to the repeat compilation.
public static class ConversionRehearsal
{
    public sealed record Result(int Version, string SourceSha256, int Sections, int Viewpoints,
        long FirstPlayableMilliseconds, string DraftFingerprint, string BookDigest, string WorldDigest,
        bool RepeatMatches, int CompletedRoutes, int ScenesVisited, int LaterChoicesPlayed,
        IReadOnlyDictionary<string, int> ComparedEffects, IReadOnlyDictionary<string, int> EditorialFindings,
        int ImportWarnings, int SourceSectionsPreserved, int PriorityFindings, int EarnedCallbacksPlayed,
        int CitedDecisions, int CitedDecisionsWithLaterEvidence, int AlternateEndingsPlayed);

    public static async Task<Result> RunAsync(string manuscript, string title, string author,
        CancellationToken token = default)
    {
        var root = Directory.CreateTempSubdirectory("numa-conversion-");
        try
        {
            var request = new StudioRequest(title, author, "", []);
            var clock = Stopwatch.StartNew();
            var first = await CompileAsync("first");
            var book = first.Package.Book;
            var opening = first.Package.StartReading();
            var entries = StoryEngine.Available(book, opening);
            var entry = entries.FirstOrDefault(e => e.To != null && book.FindScene(e.To)?.ViewpointId == FullBookCompiler.BaselineId)
                ?? throw new InvalidDataException("There is no complete-book route from the opening.");
            var chapter = StoryEngine.Apply(book, opening, entry.Id);
            if (book.FindScene(chapter.SceneId)?.Chapter != first.Source.Chapters[0].Number)
                throw new InvalidDataException("The first chapter could not be opened.");
            clock.Stop();

            var chapters = book.Scenes.Where(s => !s.Ending && s.ViewpointId == FullBookCompiler.BaselineId &&
                s.Id != book.StartScene).ToDictionary(s => s.Chapter);
            int preserved = first.Source.Chapters.Count(c => chapters.TryGetValue(c.Number, out var scene) &&
                scene.Passage == string.Join("\n\n", c.Paragraphs.Select(p => p.Text)));
            if (preserved != first.Source.Chapters.Count || chapters.Count != preserved)
                throw new InvalidDataException("The source route lost or changed a chapter.");

            var fingerprint = ConversionFingerprint.For(first.Draft);
            var repeat = await CompileAsync("repeat");
            var matches = first.Source.Sha256 == repeat.Source.Sha256 && fingerprint == ConversionFingerprint.For(repeat.Draft) &&
                first.Package.BookDigest.Span.SequenceEqual(repeat.Package.BookDigest.Span) &&
                first.Package.WorldDigest.Span.SequenceEqual(repeat.Package.WorldDigest.Span);
            var played = await EditionPlaytest.RunAsync(first.Package, first.Draft, token, first.Source);
            var cited = first.Draft.Scenes.SelectMany(s => s.Choices).Where(c => c.ChoiceEvidence != null).ToArray();
            return new(1, first.Source.Sha256, preserved, entries.Count, clock.ElapsedMilliseconds, fingerprint,
                Convert.ToHexString(first.Package.BookDigest.Span), Convert.ToHexString(first.Package.WorldDigest.Span),
                matches, played.RoutesCompleted, played.ScenesVisited, played.LaterChoicesPlayed,
                played.ChoiceComparisons.GroupBy(c => c.Effect).ToDictionary(g => g.Key, g => g.Count()),
                played.Quality!.Issues, first.Source.Warnings.Count, preserved, played.Quality.PriorityCount,
                played.EarnedCallbacksPlayed, cited.Length, cited.Count(c => c.CallbackTarget != null),
                played.AlternateEndingsPlayed);

            async Task<(ImportedBook Source, StudioDraft Draft, StoryPackage Package)> CompileAsync(string name)
            {
                token.ThrowIfCancellationRequested();
                var source = await ManuscriptImporter.ImportAsync(manuscript, token, useOcr: false);
                var draft = FullBookCompiler.CreateDraft(source, request, token: token);
                var roles = draft.Scenes.Select(s => s.Viewpoint).Where(id => id != FullBookCompiler.BaselineId)
                    .Distinct(StringComparer.Ordinal).ToArray();
                var directory = Path.Combine(root.FullName, name);
                EditionCompiler.Write(directory, "conversion-trial", "1.0", title, author, draft, source, roles);
                return (source, draft, BookCatalog.LoadEditionFolder(directory).Package);
            }
        }
        finally { root.Delete(recursive: true); }
    }
}
