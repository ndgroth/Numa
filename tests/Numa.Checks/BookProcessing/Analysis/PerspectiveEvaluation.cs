using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

// Evaluate the private, independently approved study before playable-scene
// selection. The answer key is never part of a provider call or checkpoint.
internal static partial class PerspectiveEvaluation
{
    private sealed record Key(int Version,string SourceHash,IReadOnlyList<Expectation> Expectations);
    private sealed record Expectation(int Chapter,string Quote,string Observer,string Kind,string Topic,
        bool Supported,string? Toward=null,string? ParagraphId=null);

    private readonly record struct Role(string? Id,string? MissingName=null);
    private sealed record Label(StudioEvidence Evidence,Role Observer,string Kind,string Topic,Role? Toward);
    private enum Outcome { Found, MissingCitation, MissingObserver, MissingStudy, WrongObserver, WrongCounterpart,
        DifferentKind, DifferentTopic, Rejected, FalsePositive }
    private sealed record Result(IReadOnlyList<Outcome> Rows,int Unlabelled)
    {
        internal string Summary()
        {
            int Count(Outcome outcome) => Rows.Count(row => row == outcome);
            int found = Count(Outcome.Found);
            int falsePositives = Count(Outcome.FalsePositive);
            int controls = Count(Outcome.Rejected)+falsePositives;
            int positives = Rows.Count-controls;
            string expected = positives == 0 ? "No positive rows" :
                $"{found}/{positives} expected findings recovered · {positives-found} missed";
            string negative = controls == 0 ? "No negative controls" :
                $"{falsePositives}/{controls} negative controls approved";
            var misses = Rows.Index().Where(row => row.Item is not (Outcome.Found or Outcome.Rejected))
                .Select(row => $"{row.Index+1} {row.Item}").ToArray();
            return $"Character study · {expected} · {negative} · " +
                $"{Unlabelled} other findings unscored.{Environment.NewLine}" +
                $"Missing citations {Count(Outcome.MissingCitation)} · unidentified observers {Count(Outcome.MissingObserver)} · " +
                $"missing study entries {Count(Outcome.MissingStudy)} · " +
                $"different observers {Count(Outcome.WrongObserver)} · different counterparts {Count(Outcome.WrongCounterpart)} · " +
                $"different kinds {Count(Outcome.DifferentKind)} · different topics {Count(Outcome.DifferentTopic)}." +
                (misses.Length == 0 ? "" : Environment.NewLine + "Review key rows " + string.Join(", ",misses.Take(32)) +
                    (misses.Length <= 32 ? "." : $" and {misses.Length-32} more."));
        }
    }

    internal static async Task ReportAsync(string manuscript,string draft,string answerKey)
    {
        var source = await ManuscriptImporter.ImportAsync(Path.GetFullPath(manuscript),default,false);
        var study = await ReadAsync<StudioDraft>(draft,ManuscriptImporter.MaximumUploadBytes,StudioWorkspace.Json);
        Console.WriteLine((await EvaluateAsync(source,study,answerKey)).Summary());
    }

    internal static async Task LocalAsync(string manuscript,string sections,string model,string answerKey)
    {
        var imported = await ManuscriptImporter.ImportAsync(Path.GetFullPath(manuscript),default,false);
        var source = StudioSections.Select(imported,sections) with
            { WorldHints=null, WorldFingerprints=null, RevisionReviewKeys=null };
        using var http = LiteraryAudit.LocalClient();
        var installed = await OllamaStoryEmbeddings.InstalledAsync(http,model);
        var provider = new LiteraryAudit.LocalAnalysis(http,installed.Name,quiet:true);
        var temporary = Directory.CreateTempSubdirectory("numa-perspective-review-");
        try
        {
            var cache = temporary.FullName;
            var cast = await ManuscriptCast.ReadAsync(source,null,provider,cache,readLiterature:true);
            var assessed = await CloseReading.AssessAsync(source,cast.Literary!,provider,cache,null,null,default);
            var literary = await LiteraryAnalysis.AnalyzeAsync(source,assessed,provider,cache,null,default);
            var request = new StudioRequest(source.DocumentTitle ?? "Manuscript",source.DocumentAuthor ?? "","",[])
                { Threads=literary.Threads,DeferParticipation=true };
            var draft = FullBookCompiler.CreateDraft(source,request,analysis:cast) with { Literary=literary.Reading };
            var study = await CharacterStudies.EnrichAsync(cast.Reconcile(draft,source),source,provider,cache,null,default);
            var result = await EvaluateAsync(source,study,answerKey);
            Console.WriteLine($"Local model {installed.Name} · {installed.Digest} · {source.Chapters.Count} sections.");
            Console.WriteLine(result.Summary());
        }
        finally { temporary.Delete(recursive:true); }
    }

    private static async Task<T> ReadAsync<T>(string path,long limit,JsonSerializerOptions options) where T:class
    {
        await using var stream = File.OpenRead(path);
        if (stream.Length is 0 || stream.Length > limit) throw new InvalidDataException("Check the size of the review input.");
        try
        {
            return await JsonSerializer.DeserializeAsync<T>(stream,options)
                ?? throw new InvalidDataException("Missing review input.");
        }
        catch (JsonException) { throw new InvalidDataException("Check the JSON fields and types in the review input."); }
    }

    private static async Task<Result> EvaluateAsync(ImportedBook source,StudioDraft draft,string keyPath) =>
        Score(source,draft,await ReadAsync<Key>(keyPath,256*1024,StudioModelCalls.Options));

    private static IReadOnlyList<(Label Label,bool Supported)> Bind(ImportedBook source,CastProfile[] people,Key key)
    {
        if (key.Version != 1 || key.SourceHash is not { Length:64 } || !key.SourceHash.All(char.IsAsciiHexDigit) ||
            !string.Equals(key.SourceHash,source.Sha256,StringComparison.OrdinalIgnoreCase) ||
            key.Expectations is not { Count:>0 and <=512 })
            throw new InvalidDataException("Supply a version 1 answer key for this exact manuscript, with 1 to 512 rows.");
        var names = ManuscriptCast.UniqueNames(people);
        var known = people.SelectMany(p => p.Aliases.Append(p.Name)).Select(StudioSource.Key).ToHashSet();
        var chapters = source.Chapters.ToDictionary(c => c.Number);
        var text = new Dictionary<int,string>();
        var labels = new HashSet<Label>();
        var rows = new List<(Label Label,bool Supported)>();
        foreach (var (index,row) in key.Expectations.Index())
        {
            InvalidDataException Invalid() => new($"Check the citation, actor, category, topic and direction on key row {index+1}.");
            if (row == null || !chapters.TryGetValue(row.Chapter,out var chapter) ||
                !PerspectiveEvidence.Valid(row.Kind,row.Topic,row.Quote) ||
                PerspectiveEvidence.Directed(row.Kind) != (row.Toward != null)) throw Invalid();
            var matches = chapter.Paragraphs.Where(p => (row.ParagraphId == null || p.Id == row.ParagraphId) &&
                p.Text.Contains(row.Quote,StringComparison.Ordinal)).Take(2).ToArray();
            if (matches.Length != 1 || matches[0].Text.IndexOf(row.Quote,StringComparison.Ordinal) !=
                matches[0].Text.LastIndexOf(row.Quote,StringComparison.Ordinal)) throw Invalid();

            Role Resolve(string name)
            {
                if (!StudioSource.Short(name,120) || name != name.Trim() || name.Any(char.IsControl) ||
                    !name.Any(char.IsLetter)) throw Invalid();
                var normalized = StudioSource.Key(name);
                if (names.TryGetValue(normalized,out var person)) return new(person.Id);
                // A genuinely missed character must still count in the denominator.
                // Ambiguous aliases cannot be assigned to a role by the evaluator.
                if (known.Contains(normalized)) throw Invalid();
                if (!text.TryGetValue(row.Chapter,out var passage))
                    text[row.Chapter] = passage = " " + StudioSource.Key(string.Join(' ',chapter.Paragraphs.Select(p => p.Text))) + " ";
                if (!passage.Contains(" " + normalized + " ",StringComparison.Ordinal)) throw Invalid();
                return new(null,normalized);
            }

            var label = new Label(new(matches[0].Id,row.Quote),Resolve(row.Observer),row.Kind,row.Topic,
                row.Toward == null ? null : Resolve(row.Toward));
            if (label.Observer == label.Toward || !labels.Add(label)) throw Invalid();
            rows.Add((label,row.Supported));
        }
        return rows;
    }

    private static Result Score(ImportedBook source,StudioDraft draft,Key key)
    {
        if (draft.Cast == null || draft.Cast.Any(p => p?.Id == null || p.Name == null || p.Aliases == null ||
                p.Aliases.Contains(null!)) || draft.Cast.DistinctBy(c => c.Id).Count() != draft.Cast.Count ||
            draft.Literary == null || LiteraryAnalysis.Problems(draft.Literary,source).Count != 0 ||
            CharacterStudies.Problems(draft,source).Count != 0)
            throw new InvalidDataException("The private study must have valid evidence for this manuscript.");
        var people = draft.Cast.Where(p => p.Id != FullBookCompiler.BaselineId).ToArray();
        var rows = Bind(source,people,key);
        var labels = rows.Select(r => r.Label).ToHashSet();

        var approved = new HashSet<Label>();
        foreach (var person in people)
        foreach (var finding in person.Study?.Findings ?? [])
            if (finding.Perspective is { } p)
                approved.Add(new(finding.Evidence,new(person.Id),p.Kind,p.Topic,
                    finding.Toward == null ? null : new Role(finding.Toward)));
        var cast = ManuscriptCast.UniqueNames(people);
        var observed = draft.Literary.Observations.ToLookup(o => o.Evidence);
        var positives = rows.Where(r => r.Supported).Select(r => r.Label).ToHashSet();
        var unmatched = approved.Where(a => !positives.Contains(a)).ToLookup(a => a.Evidence);
        Outcome Evaluate(Label expected,bool supported)
        {
            if (!supported) return approved.Contains(expected) ? Outcome.FalsePositive : Outcome.Rejected;
            if (approved.Contains(expected)) return Outcome.Found;
            if (!observed.Contains(expected.Evidence)) return Outcome.MissingCitation;
            var observers = observed[expected.Evidence].Where(o => o.Observer != null)
                .Select(o => cast.GetValueOrDefault(StudioSource.Key(o.Observer!))?.Id).OfType<string>();
            if (!observers.Any()) return Outcome.MissingObserver;
            if (!observers.Contains(expected.Observer.Id)) return Outcome.WrongObserver;
            var others = unmatched[expected.Evidence];
            if (others.Any(a => a.Kind == expected.Kind && a.Topic == expected.Topic && a.Observer == expected.Observer))
                return Outcome.WrongCounterpart;
            if (others.Any(a => a.Kind == expected.Kind && a.Topic == expected.Topic)) return Outcome.WrongObserver;
            if (others.Any(a => a.Observer == expected.Observer && a.Toward == expected.Toward && a.Kind == expected.Kind))
                return Outcome.DifferentTopic;
            if (others.Any(a => a.Observer == expected.Observer && a.Topic == expected.Topic)) return Outcome.DifferentKind;
            return Outcome.MissingStudy;
        }
        return new(rows.Select(r => Evaluate(r.Label,r.Supported)).ToArray(),approved.Count(a => !labels.Contains(a)));
    }
}
