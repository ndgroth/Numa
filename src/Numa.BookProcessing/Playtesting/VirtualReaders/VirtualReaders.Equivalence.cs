using Numa.Core;
using Numa.Web.Services;
using System.Text.Json;

namespace Numa.BookStudio;

public sealed record EquivalentReading(string Name, string[] Common, string[] Left, string[] Right,
    string[] Same, string[] Different)
{
    public string? Scenario { get; init; }
    public string? Recall { get; init; }
    public string[] Continue { get; init; } = [];
}

public sealed record ComparisonResult(string Name, bool Passed, string[] Differences, string[] Failed,
    string? Branch = null, int? Step = null);

public static partial class VirtualReaders
{
    private static readonly string[] Measures =
        ["place", "time", "facts", "choices", "menu", "passage", "inventory", "attitudes",
            "claims", "knowledge", "recall", "messages", "predictions", "motives", "answers", "team",
            "work","deductions","agreements","findings","intentions","impacts"];

    // The test author declares which aspects must agree and which must differ.
    // The report exposes the categories, never an actor's private evidence.
    public static async Task<IReadOnlyList<ComparisonResult>> CompareAsync(StoryPackage package,
        IReadOnlyList<EquivalentReading> comparisons, CancellationToken token = default)
    {
        if (comparisons.Count is < 1 or > 32)
            throw new InvalidDataException("Provide between one and 32 comparisons.");
        var edition = Edition(package);
        var results = new List<ComparisonResult>();
        var names = new HashSet<string>();
        int budget = 4096;
        foreach (var test in comparisons)
        {
            token.ThrowIfCancellationRequested();
            if (test == null || string.IsNullOrWhiteSpace(test.Name) || test.Name.Length > 120 ||
                test.Name.Any(char.IsControl) || !names.Add(test.Name) ||
                test.Scenario != null && !package.Book.Scenarios.Any(s => s.Id == test.Scenario) ||
                test.Recall?.Length > 500 || test.Common == null || test.Left == null || test.Right == null ||
                test.Continue == null || test.Same == null || test.Different == null)
                throw new InvalidDataException("A comparison needs a distinct name, an available start and two action lists.");
            var checks = test.Same.Concat(test.Different).ToArray();
            budget -= test.Common.Length + test.Left.Length + test.Right.Length + test.Continue.Length * 2;
            if (budget < 0 || checks.Length == 0 || checks.Distinct().Count() != checks.Length ||
                checks.Except(Measures).Any() || checks.Contains("recall") && string.IsNullOrWhiteSpace(test.Recall) ||
                test.Common.Concat(test.Left).Concat(test.Right).Concat(test.Continue)
                    .Any(text => string.IsNullOrWhiteSpace(text) || text.Length > 600 || text.Any(char.IsControl)))
                throw new InvalidDataException($"'{test.Name}' needs valid actions and distinct checks within the 4,096-command budget.");

            string branch = "common";
            int step = 0;
            async Task<SavedRun> Play(SavedRun start, IEnumerable<string> commands)
            {
                var run = start;
                step = 0;
                foreach (var input in commands)
                {
                    token.ThrowIfCancellationRequested();
                    step++;
                    var choice = run.Moments[^1].Menu?.Any(c => c.Id == input) == true;
                    var text = choice ? null :
                        StoryEngine.Available(edition.Book,run.State).FirstOrDefault(a => a.Id == input)?.Label ?? input;
                    run = await PreviewNavigation.AdvanceAsync(edition, run, choice ? input : null,
                        text, () => null);
                }
                return run;
            }

            try
            {
                var start = PreviewNavigation.Open(edition, package.StartReading(test.Scenario));
                var common = await Play(start, test.Common);
                var snapshot = JsonSerializer.SerializeToUtf8Bytes(common, Json);
                SavedRun Fork() => JsonSerializer.Deserialize<SavedRun>(snapshot, Json)!;
                branch = "left";
                var left = await Play(Fork(), test.Left.Concat(test.Continue));
                branch = "right";
                var right = await Play(Fork(), test.Right.Concat(test.Continue));
                branch = "comparison";
                var differences = checks.Where(c => !Matches(edition, left, right, c, test.Recall)).ToArray();
                var failed = test.Same.Intersect(differences).Concat(test.Different.Except(differences)).ToArray();
                results.Add(new(test.Name, failed.Length == 0, differences, failed));
            }
            catch (InvalidOperationException)
            {
                results.Add(new(test.Name, false, [], ["unavailable"], branch, step));
            }
        }
        return results;
    }

    private static bool Matches(PublishedBook edition, SavedRun left, SavedRun right, string measure, string? recall)
    {
        var book = edition.Book;
        var a = left.State;
        var b = right.State;
        Scene Current(Reading state) => edition.Scene(state.SceneId).At(state);
        IEnumerable<string> Choices(Reading state) =>
            StoryEngine.Available(book, state).Select(action => action.Label).Order(StringComparer.Ordinal);
        IEnumerable<string> Facts(Reading state)
        {
            var scene = Current(state);
            return FactVisibility.ForPrompt(book, scene, state).Select(f => f.Id)
                .Concat(SceneContinuity.VisibleConditions(book,scene,state)).Order(StringComparer.Ordinal);
        }
        IEnumerable<string> Knowledge(Reading state)
        {
            var actor = Current(state).ViewpointId;
            return state.CharacterMemories.Where(m => m.CharacterId == actor &&
                m.Revision <= state.Revision && ReadingConcepts.Remembered(state,m))
                .Select(m => JsonSerializer.Serialize(new { m.Kind,m.SubjectId,m.Item,m.Topic,m.ReportedBy,
                    stale = KnowledgeHistory.Stale(state,m) }))
                .Distinct().Order(StringComparer.Ordinal);
        }
        IEnumerable<string> Findings(Reading state)
        {
            var scene = Current(state);
            return CharacterReality.ReasoningFindings(scene,state,scene.ViewpointId)
                .OrderBy(f=>f.Key,StringComparer.Ordinal)
                .Select(f=>JsonSerializer.Serialize(new { f.Key, f.Kind, f.State, f.Text, f.Value, f.Unit }));
        }
        IEnumerable<string> Intentions(Reading state) =>
            ReaderIntentions.Visible(book,Current(state),state)
                .Select(c=>JsonSerializer.Serialize(new { c.Label, c.ReadyAction, c.Order }))
                .Order(StringComparer.Ordinal);
        IEnumerable<string> Impacts(Reading state) =>
            CorrectionHistory.Impacts(state,Current(state).ViewpointId)
                .Select(c=>JsonSerializer.Serialize(new { c.SceneId, c.ActionId, c.Topic }))
                .Order(StringComparer.Ordinal);
        IEnumerable<string> Inventory(Reading state) => state.PersonalItems
            .Where(item => !item.Consumed && item.HolderId == Current(state).ViewpointId)
            .Select(item => JsonSerializer.Serialize(new { item.SourceId, item.Name, item.Container, item.CarrierId, item.LentBy }))
            .Order(StringComparer.Ordinal);
        IEnumerable<string> Social(Reading state) => state.SocialHistory.Where(change => measure switch
            {
                "attitudes" => change.Attitude != null,
                "motives" => change.Interpretations != null,
                "answers" => change.Inquiry != null,
                "team" => change.Team != null && change.ActorId == Current(state).ViewpointId,
                _ => change.Prediction?.Succeeded != null
            }).Select(change => JsonSerializer.Serialize(new { change.ActorId, change.SubjectId, change.Key,
                change.Attitude, change.Interpretations, change.Prediction?.Adjustment, change.Prediction?.Assessment,
                change.Inquiry?.Explanation, change.Team, change.Response }))
            .Order(StringComparer.Ordinal);
        IEnumerable<string> Messages(Reading state) => state.SocialHistory.Where(c => c.Message != null)
            .Select(c => c.Key).Distinct().Select(id => (Id:id, Value:Correspondence.Status(state,id,Current(state).ViewpointId)))
            .Where(m => m.Value != null).Select(m => m.Id + "/" + m.Value).Order(StringComparer.Ordinal);
        IEnumerable<string> Work(Reading state) => state.Directives.AsEnumerable().Reverse()
            .Where(d => d.ActorId == Current(state).ViewpointId && d.Job != null)
            .DistinctBy(d => (d.Job!.SceneId,d.Job.ActionId)).Select(d => JsonSerializer.Serialize(d.Job))
            .Order(StringComparer.Ordinal);
        IEnumerable<string> Deductions(Reading state) => state.ExperienceHistory.AsEnumerable().Reverse()
            .Where(e => e.ActorId == Current(state).ViewpointId && e.Kind == "deduction")
            .DistinctBy(e => (e.SceneId,e.Key)).Where(e => !(e.Expires <= state.Minute))
            .Select(e => JsonSerializer.Serialize(new {e.Key,e.State,e.Detail})).Order(StringComparer.Ordinal);
        IEnumerable<string> Duties(Reading state) => Negotiations.Known(state,Current(state).ViewpointId)
            .Select(p => JsonSerializer.Serialize(new { p.Debtor,p.Creditor,p.Terms,p.Deadline,p.Status }))
            .Order(StringComparer.Ordinal);
        bool SameRecall()
        {
            var first = CharacterRecall.Assess(book,a,recall!);
            var second = CharacterRecall.Assess(book,b,recall!);
            return first.Kind == second.Kind && first.Evidence.SequenceEqual(second.Evidence);
        }
        static bool SameClaims(Reading first, Reading second)
        {
            var one = first.SocialHistory.Where(c => c.Claim != null).ToArray();
            var two = second.SocialHistory.Where(c => c.Claim != null).ToArray();
            if (one.Length != two.Length) return false;
            foreach (var (a, b) in one.Zip(two))
            {
                if (a.ActorId != b.ActorId || a.SubjectId != b.SubjectId || a.Key != b.Key || a.Kind != b.Kind)
                    return false;
                var days = a.Claim!.PaidDaysPerWeek == b.Claim!.PaidDaysPerWeek ? a.Claim.PaidDaysPerWeek : null;
                if (!StatementMeaning.Equivalent(a.Claim.Text, b.Claim.Text, days)) return false;
            }
            return true;
        }

        return measure switch
        {
            "place" => (a.SceneId, Current(a).ViewpointId) == (b.SceneId, Current(b).ViewpointId),
            "time" => a.Minute == b.Minute,
            "facts" => Facts(a).SequenceEqual(Facts(b)),
            "knowledge" => Knowledge(a).SequenceEqual(Knowledge(b)),
            "choices" => Choices(a).SequenceEqual(Choices(b)),
            "menu" => (left.Moments[^1].Menu ?? []).Select(m => m.Label)
                .SequenceEqual((right.Moments[^1].Menu ?? []).Select(m => m.Label)),
            "passage" => left.Moments[^1].Text == right.Moments[^1].Text,
            "inventory" => Inventory(a).SequenceEqual(Inventory(b)),
            "messages" => Messages(a).SequenceEqual(Messages(b)),
            "work" => Work(a).SequenceEqual(Work(b)),
            "findings" => Findings(a).SequenceEqual(Findings(b)),
            "intentions" => Intentions(a).SequenceEqual(Intentions(b)),
            "impacts" => Impacts(a).SequenceEqual(Impacts(b)),
            "deductions" => Deductions(a).SequenceEqual(Deductions(b)),
            "agreements" => Duties(a).SequenceEqual(Duties(b)),
            "attitudes" or "motives" or "predictions" or "answers" or "team" => Social(a).SequenceEqual(Social(b)),
            "claims" => SameClaims(a,b),
            "recall" => SameRecall(),
            _ => throw new InvalidDataException("Unknown comparison.")
        };
    }
}
