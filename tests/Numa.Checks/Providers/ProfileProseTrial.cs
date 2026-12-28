using System.Net.Http.Json;
using System.Text.Json;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

// Only this explicit command contacts a model. The same fixture and the
// normal reader fallback run offline under --character-profiles.
internal static class ProfileProseTrial
{
    private const string Private = "The unused annotation inside the sealed file.";
    private const string Later = "A visitor arrived with a folded newspaper.";
    private const string Outcome =
        "Nell used the blue pencil to draw a circle around the incorrect date. There was a small pile of blue dust where the line ended.";
    private const double DraftTemperature = 0.15;
    private const double RepeatPenalty = 1.05;

    internal static async Task RunAsync(string model)
    {
        if (string.IsNullOrWhiteSpace(model) || model.Length > 96 || model.Any(char.IsControl) ||
            model.Contains("cloud", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Choose an installed local Ollama model.");
        using var http = LiteraryAudit.LocalClient();
        using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(6));
        var local = await OllamaStoryEmbeddings.InstalledAsync(http, model, limit.Token);
        Console.WriteLine(FormattableString.Invariant($"Ollama {local.Name} ({local.Digest}), seed 13, draft temperature {DraftTemperature}, repeat penalty {RepeatPenalty}."));
        await CompareAsync(new LocalWriter(http, local.Name), limit.Token);
    }

    internal static Task OfflineAsync() => CompareAsync(null, default);

    // The local extraction preset encourages exact copying. Use a fixed
    // creative sample for drafts only, retaining the usual neutral reviewer.
    private sealed class LocalWriter(HttpClient http, string model) : IStoryProvider
    {
        private readonly LiteraryAudit.LocalAnalysis reviewer = new(http, model, quiet: true, editorial: true, context: 4096);
        private static readonly JsonElement Approval = StoryWriter.VerdictSchema(["approved"]);
        public bool Enabled => true;

        public async Task<JsonElement?> AskAsync(StoryTask task, string instruction, object input, int maxTokens,
            CancellationToken cancellationToken = default)
        {
            if (task == StoryTask.Reasoning && input is not JsonElement)
                return await reviewer.AskStructuredAsync(task, instruction, input, Approval, maxTokens, cancellationToken);
            if (task == StoryTask.Reasoning)
                return await reviewer.AskAsync(task, instruction, input, maxTokens, cancellationToken);
            if (task != StoryTask.Prose) throw new InvalidOperationException("The trial composes prose only.");
            // The dialogue contract permits either speech or silence. Use
            // JSON mode and let the reader validate the single chosen field.
            object format = input is JsonElement payload && WritingContract.Schema(task, payload) is { } schema
                ? schema : "json";
            using var response = await http.PostAsJsonAsync("/api/chat", new
            {
                model, stream = false, think = false, format,
                messages = new[] { new { role = "system", content = instruction },
                    new { role = "user", content = JsonSerializer.Serialize(input, JsonSerializerOptions.Web) } },
                options = new { temperature = DraftTemperature, seed = 13, num_ctx = 4096, num_predict = maxTokens,
                    repeat_penalty = RepeatPenalty, repeat_last_n = 512 }
            }, cancellationToken);
            response.EnsureSuccessStatusCode();
            var result = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);
            var stop = result.ValueKind == JsonValueKind.Object && result.TryGetProperty("done_reason", out var reason) &&
                reason.ValueKind == JsonValueKind.String ? reason.GetString() : null;
            if (stop != "stop")
            {
                Console.WriteLine($"  Ollama draft incomplete. Stop reason {stop ?? "unavailable"}.");
                return null;
            }
            if (!result.TryGetProperty("message", out var message) || message.ValueKind != JsonValueKind.Object ||
                !message.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.String ||
                string.IsNullOrWhiteSpace(content.GetString()))
            {
                Console.WriteLine("  Ollama returned no draft content.");
                return null;
            }
            var text = content.GetString()!;
            try { return JsonSerializer.Deserialize<JsonElement>(text); }
            catch (JsonException e)
            {
                Console.WriteLine($"  Invalid draft JSON on line {e.LineNumber}, byte {e.BytePositionInLine}. " +
                    $"First character U+{(int)text[0]:X4}, length {text.Length}.");
                return null;
            }
        }
    }

    private sealed class TrialWriter(IStoryProvider? model, CancellationToken token, string? approved = null) : IStoryProvider
    {
        private readonly bool dialogue = approved == null;
        public bool Enabled => true;
        internal string? FirstInstruction { get; private set; }
        internal string? Resolution { get; private set; }
        internal int Calls { get; private set; }
        private int attempt;
        internal List<(int Attempt, string Text)> Drafts { get; } = [];
        internal string ReplyStatus { get; private set; } = "no reply";

        public async Task<JsonElement?> AskAsync(StoryTask task, string instruction, object input, int maxTokens,
            CancellationToken cancellationToken = default)
        {
            token.ThrowIfCancellationRequested();
            cancellationToken.ThrowIfCancellationRequested();
            var payload = JsonSerializer.SerializeToElement(input, JsonSerializerOptions.Web);
            if (++Calls > (dialogue ? 2 : 4) || !dialogue && WritingContract.Schema(task, payload) is null)
                throw new InvalidOperationException("Unexpected prose trial request.");
            var raw = payload.GetRawText();
            Check.That(!new[] { Private, Later, "profileEdits", "profileInfluences", "97%" }
                .Any(term => raw.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                    instruction.Contains(term, StringComparison.OrdinalIgnoreCase)),
                "The local trial never sends profile notes, raw scores or the next scene.");
            if (task == StoryTask.Prose)
            {
                attempt++;
                FirstInstruction ??= instruction;
                Resolution ??= raw;
                Check.That(raw == Resolution && (dialogue || payload.GetProperty("approvedOutcome").GetString() == approved),
                    "The approved action and its evidence stay fixed through a repair.");
                if (!dialogue)
                    Check.That(!payload.TryGetProperty("previous", out _) &&
                        !payload.TryGetProperty("currentPublishedPassage", out _) && payload.TryGetProperty("localStyle", out _),
                        "A self-contained local turn inherits style measurements without a second event to narrate.");
            }
            else Check.That(task == StoryTask.Reasoning && Resolution != null &&
                (dialogue || payload.GetProperty("resolution").GetRawText() == Resolution) &&
                !instruction.Contains("wording preferences", StringComparison.Ordinal),
                "The independent reviewer receives the original evidence without the writing cue.");
            if (model == null) return null;
            var answer = await model.AskAsync(task, instruction, input, maxTokens, token);
            if (dialogue) ReplyStatus = DescribeReply(task, answer);
            if (task == StoryTask.Prose && answer is { ValueKind: JsonValueKind.Object } draft &&
                draft.TryGetProperty(dialogue ? "reply" : "passage", out var passage) && passage.ValueKind == JsonValueKind.String)
                Drafts.Add((attempt, passage.GetString()!));
            return answer;
        }

        private static string DescribeReply(StoryTask task, JsonElement? answer)
        {
            var stage = task == StoryTask.Prose ? "draft" : "review";
            if (answer is not { ValueKind: JsonValueKind.Object } obj) return $"{stage} missing or not an object";
            var fields = obj.EnumerateObject().ToArray();
            if (fields.Length != 1) return $"{stage} returned {fields.Length} fields";
            return (task, fields[0].Name, fields[0].Value.ValueKind) switch
            {
                (StoryTask.Prose, "silent", JsonValueKind.True) => "silent",
                (StoryTask.Prose, "reply", JsonValueKind.String) => "line rejected before review",
                (StoryTask.Reasoning, "approved", JsonValueKind.False) => "review rejected line",
                (StoryTask.Reasoning, "approved", JsonValueKind.True) => "review passed",
                _ => $"{stage} returned an unsupported field or type"
            };
        }
    }

    private static async Task CompareAsync(IStoryProvider? model, CancellationToken token)
    {
        var book = new BookEdition
        {
            Id = "proofs", Edition = "1.0", Title = "The evening shift", Description = "An evening at the press.",
            Author = "Author", Cover = "cover.png", StartScene = "workroom", FormatVersion = 6, IncidentalPolicy = new(),
            NarrativeStyle = new() { Perspective = "Close third person", Tense = "Past", Tone = "Plain" },
            Characters = [new() { Id = "editor", Name = "Nell" }],
            Scenes = [
                new() { Id = "workroom", Chapter = 1, Title = "Last proof", Location = "Print shop",
                    ViewpointId = "editor", ViewpointName = "Nell",
                    Passage = "Nell had turned forty that spring. The last proof lay under the lamp on her desk. " +
                        "A blue pencil rested across the margin.",
                    Actions = [new() { Id = "mark", Label = "Circle the wrong date", Passage = Outcome },
                        new() { Id = "finish", Label = "Finish the shift", Passage = "Nell put the proof aside.", To = "door" }] },
                new() { Id = "door", Chapter = 2, Title = "Late edition", Location = "Print shop",
                    ViewpointId = "editor", ViewpointName = "Nell", Passage = Later, Ending = true }
            ]
        };
        Check.That(RepeatsOpening(book.Scenes[0].Passage, Outcome, "Forty springs passed for Nell.") &&
            !RepeatsOpening(book.Scenes[0].Passage, Outcome, "Nell circled the wrong date in blue pencil."),
            "The trial flags repeated opening details even when the words have moved.");
        await Narration(model, token, book, book.Scenes[0].Actions[0], null,
            [[], ["ambition", "recklessness"], ["grief", "selfControl"], ["imagination", "mischief"]]);

        var harbour = CommunicationChecks.Book();
        var dock = harbour.Scenes[0];
        dock.People.RemoveAll(p => p.Id != "echo");
        var help = new StoryAction { Id = "w4", Label = "Help Echo",
            Passage = "Ari held the ladder steady for Echo. Echo secured the top hook." };
        dock.Actions.Add(help);
        await Narration(model, token, harbour, help, "echo", [["kindness"], ["suspicion"]]);
        await Dialogue(model, token, "I lose my place every time I read a proof. What would you ask me first?");
        await Dialogue(model, token, "I'm thinking of leaving. Is there anything you want to ask me?");
    }

    private static async Task Narration(IStoryProvider? model, CancellationToken token, BookEdition book,
        StoryAction action, string? target, string[][] cases)
    {
        var opening = StoryEngine.Start(book);
        var edition = new PublishedBook(book, new(), book.Id, new Dictionary<string, string>());
        var room = book.Scenes[0];
        string outcome = action.Passage;
        var moment = new Moment(room.Title, room.Id, room.Location, room.Chapter, opening.Minute,
            opening.Facts, room.Passage, null, null, "authored", ViewpointId: room.ViewpointId);
        string? reference = null;
        var instructions = new HashSet<string>();
        var accepted = new List<string>();
        int recapFlags = 0;
        if (model != null) Console.WriteLine($"Approved outcome: {outcome}");
        foreach (var traits in cases)
        {
            var points = traits.Select(key => new ProfilePoint(room.ViewpointId, target, key, room.Chapter, 0,
                97, Step: true, Evidence: Private)).ToArray();
            var state = opening with { ProfileEdits = points.Length > 0 ? points : null };
            var save = new SavedRun(state, edition.Digest, [moment], []);
            var next = StoryEngine.Apply(book, state, action.Id);
            var provider = new TrialWriter(model, token, outcome);
            var diagnostics = new List<WritingDiagnostic>();
            var writer = new StoryWriter(provider, diagnostics: diagnostics.Add);
            var rendered = await ReaderActions.RenderAsync(edition, save, action, next, null, () => writer, fullyDynamic: true);
            reference ??= provider.Resolution;
            Check.That(reference != null && reference == provider.Resolution && provider.FirstInstruction != null &&
                instructions.Add(provider.FirstInstruction) && next.Turns[^1].Passage == outcome && action.Passage == outcome,
                "Each trial uses the same event, facts and request with a distinct wording instruction.");
            if (rendered.Source == "ai")
            {
                Check.That(model != null && diagnostics.LastOrDefault()?.Reason == "approved",
                    "Only a reviewed draft can replace the display wording.");
                accepted.Add(rendered.Text);
            }
            else Check.That(rendered.Source == "authored" && rendered.Text == outcome,
                "Unavailable or rejected drafts keep the approved prose verbatim.");
            if (model != null)
            {
                var name = traits.Length == 0 ? "Original" : string.Join(" + ", traits);
                var verdict = diagnostics.LastOrDefault()?.Reason;
                Console.WriteLine($"{name} ({rendered.Source}, {verdict}, {provider.Calls} calls): {rendered.Text}");
                if (rendered.Source == "ai" && RepeatsOpening(room.Passage, outcome, rendered.Text))
                {
                    recapFlags++;
                    Console.WriteLine("  Trial observation only. The reader approved a possible recap of the opening.");
                }
                // This diagnostic is confined to the synthetic fixture.
                foreach (var (attempt, draft) in provider.Drafts)
                {
                    var reason = diagnostics.FirstOrDefault(d => d.Attempt == attempt)?.Reason;
                    if (reason == "approved") continue;
                    Console.WriteLine($"  Rejected attempt {attempt} ({reason}) {JsonSerializer.Serialize(draft[..Math.Min(draft.Length, 500)])}");
                }
            }
        }
        if (model != null)
            Console.WriteLine($"{accepted.Count} of {cases.Length} compositions approved. {accepted.Distinct().Count()} distinct approved passages. " +
                $"{recapFlags} possible opening recaps flagged by the trial.");
    }

    // A conservative check for this small English fixture only. Two salient
    // terms from the setup, absent from the outcome, flag a possible recap.
    // This final trial check never replaces the normal continuity review.
    private static bool RepeatsOpening(string opening, string outcome, string candidate)
    {
        static IEnumerable<string> Terms(string text) => StoryEngine.NormalizeWords(text).Split(' ')
            .Where(s => s.Length >= 4 && s is not ("that" or "under" or "across" or "with" or "from"))
            .Select(s => s.TrimEnd('s'));
        return Terms(opening).Except(Terms(outcome)).Intersect(Terms(candidate)).Take(2).Count() == 2;
    }

    private static async Task Dialogue(IStoryProvider? model, CancellationToken token, string question)
    {
        var book = CommunicationChecks.Book();
        var dock = book.Scenes[0];
        dock.People.RemoveAll(p => p.Id != "echo");
        var opening = StoryEngine.Start(book);
        var edition = new PublishedBook(book, new(), "landing", new Dictionary<string, string>());
        var moment = new Moment(dock.Title, dock.Id, dock.Location, dock.Chapter, opening.Minute,
            opening.Facts, dock.Passage, null, null, "authored", ViewpointId: dock.ViewpointId);
        string? reference = null;
        if (model != null) Console.WriteLine($"Spoken request: {question}");
        foreach (var trait in new[] { "attention", "recklessness" })
        {
            var state = opening with { ProfileEdits = [new("echo", null, trait, dock.Chapter, 0, 97, true, Private)] };
            var provider = new TrialWriter(model, token);
            var writer = new StoryWriter(provider);
            var response = await ReaderActions.SpeakAsync(edition, new(state, edition.Digest, [moment], []),
                "echo", question, () => writer);
            reference ??= provider.Resolution;
            Check.That(reference != null && provider.Resolution == reference &&
                response.State.Turns[^1].Passage == response.Action.Passage &&
                (!response.Action.HasGeneratedReply || provider.Calls == 2),
                "Only the listener's reviewed wording can follow the same delivered question.");
            var fallback = SocialDynamics.Transcript(response.State)?.Detail;
            if (model == null)
            {
                var offline = await ReaderActions.SpeakAsync(edition, new(state, edition.Digest, [moment], []),
                    "echo", question, () => null);
                Check.That(fallback is { Length: > 0 } && SocialDynamics.Transcript(offline.State)?.Detail == fallback,
                    "When a draft is unavailable the listener gives the same locally validated reply as in offline play.");
                continue;
            }
            var result = response.Action.HasGeneratedReply ? "approved" :
                fallback != null ? $"local fallback, {provider.ReplyStatus}" : $"kept original, {provider.ReplyStatus}";
            Console.WriteLine($"{trait} ({result}, {provider.Calls} calls): {response.Action.Passage} {fallback}");
            if (!response.Action.HasGeneratedReply && provider.Drafts.FirstOrDefault().Text is { } rejected)
                Console.WriteLine($"  Rejected line {JsonSerializer.Serialize(rejected)}");
        }
    }
}
