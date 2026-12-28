using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

// These isolated journal branches use the application's loopback-only client.
// Neither the chapter replay nor the seven policy journeys use this reader.
internal static class ProfileConductTrials
{
    private sealed record Result(string Availability, string Status, string Source = "-", string Keys = "-");

    // Sight trials can only send a reviewed excerpt. Private trials require
    // an explicitly selected decision, never an entire scene or manuscript.
    private sealed class SelectedOnly(Scene scene, VisibleAction sight, bool witnessed, OllamaConductReader local) : IConductReader
    {
        internal ConductSample? Sent { get; private set; }

        public Task<IReadOnlyList<ConductCue>?> ReadAsync(ConductSample sample, CancellationToken token)
        {
            if (sample.Public != witnessed) return Task.FromResult<IReadOnlyList<ConductCue>?>(null);
            Check.That(Sent == null && sample.Actor == scene.ViewpointName && sample.Passage == sight.Excerpt &&
                (sample.Target == null || scene.People.Any(p => (!witnessed || p.Id == sight.TargetId) && !p.Masked &&
                    p.Name == sample.Target && sight.Excerpt.Contains(p.Name, StringComparison.Ordinal))),
                "Only the selected action evidence and public identities can reach the trial model.");
            Sent = sample;
            return local.ReadAsync(sample, token);
        }
    }

    internal static async Task RunAsync(PublishedBook edition, IConfiguration config, CancellationToken token)
    {
        using var services = new ServiceCollection().AddSingleton(config).AddPersonalBookProcessing().BuildServiceProvider();
        var local = new OllamaConductReader(services.GetRequiredService<IHttpClientFactory>(), config,
            services.GetRequiredService<OllamaProfileReader>());
        var counts = new Dictionary<string, int>();
        var trials = edition.Book.VisibleActions.Values.ToList();
        if (Environment.GetEnvironmentVariable("NUMA_CONDUCT_ACTIONS") is { Length: > 0 and <= 4096 } selected)
        {
            foreach (var item in (JsonSerializer.Deserialize<PriorDecision[]>(selected, JsonSerializerOptions.Web) ?? []).Take(12))
            {
                var action = edition.Scene(item.SceneId).Actions.Single(a => a.Id == item.ActionId);
                if (!edition.Book.VisibleActions.ContainsKey((item.SceneId, item.ActionId)))
                    trials.Add(new(item.SceneId, item.ActionId, action.Passage));
            }
        }
        foreach (var sight in trials)
        {
            token.ThrowIfCancellationRequested();
            var scene = edition.Scene(sight.SceneId);
            Result result;
            var timer = System.Diagnostics.Stopwatch.StartNew();
            try { result = await Play(edition, scene, sight, local, token); }
            catch (InvalidOperationException ex) when (!ex.Message.StartsWith("Check failed", StringComparison.Ordinal))
            {
                result = new("blocked", "unplayed");
            }
            counts[result.Status] = counts.GetValueOrDefault(result.Status) + 1;
            Console.WriteLine($"Conduct · chapter {scene.Chapter} · {scene.ViewpointName} · {result.Availability} · " +
                $"{result.Status} · {result.Source} · {result.Keys} · {timer.ElapsedMilliseconds}ms");
        }
        Console.WriteLine($"Conduct · {trials.Count} selected · " +
            string.Join(" · ", new[] { "unplayed", "no-excerpt", "unavailable", "rated", "insufficient" }
                .Select(s => $"{counts.GetValueOrDefault(s)} {s}")));
    }

    private static async Task<Result> Play(PublishedBook edition, Scene scene, VisibleAction sight,
        OllamaConductReader local, CancellationToken token)
    {
        var book = edition.Book;
        var before = await Web.Services.ChapterReading.ReplayAsync(edition, scene.Chapter, scene.ViewpointId, token, scene.Id);
        var here = scene.At(before.State);
        var actions = ReadingControls.AfterInterventions(here, StoryEngine.Available(book, before.State));
        if (actions.FirstOrDefault(a => a.Id == sight.ActionId) is not { } action ||
            !action.Passage.Contains(sight.Excerpt, StringComparison.Ordinal))
            return new("ineligible", "unplayed");
        var menu = MenuComposer.Decisions(book, before.State, before.Moments[^1].Menu ?? MenuComposer.Local(edition, before.State), actions);
        bool suggested = menu.Any(c => c.Id == action.Id && c.Label == action.Label);
        var extra = suggested || here.Interventions.Count != 0 ? null :
            ReaderSubjects.AdditionalChoices(book, here, before.State, actions, menu).FirstOrDefault(c => c.Id == action.Id);
        if (!suggested && extra == null) return new("not offered", "unplayed");
        string availability = suggested ? "menu" : "related";
        bool witnessed = book.VisibleActions.ContainsKey((scene.Id, action.Id));
        var guard = new SelectedOnly(here, sight, witnessed, local);
        var reader = new ReaderTurn(() => null, (b, s, _) => Task.FromResult(MenuComposer.Local(b, s)), (_, _, _) => null,
            conductReader: guard);
        var submission = new TurnSubmission(Guid.NewGuid(), before.State.Revision, action.Id, false, null, null)
            { RelatedLabel = extra?.Label };
        var played = await reader.AdvanceAsync(edition, before, submission, null, token: token);
        if (guard.Sent is not { } sample) return new(availability, "no-excerpt");

        var restored = JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(played))!;
        var state = restored.State;
        var turn = state.Turns[^1];
        var saved = turn.ObservedConduct ?? throw new InvalidDataException("A submitted gesture lost its saved assessment.");
        var actor = scene.ViewpointId;
        var observers = state.CharacterMemories.Where(m => m.Revision == turn.Revision && m.SceneId == scene.Id &&
            m.SubjectId == actor && m.Kind == "witnessed-action" && m.TriggerActionId == sight.ActionId &&
            m.Item == sight.Excerpt).Select(m => m.CharacterId).ToHashSet();
        Check.That(PersonalSignal.Performed(scene, action, turn) && saved.ActorId == actor &&
            (witnessed ? saved.Kind == "witnessed" && observers.Count > 0 &&
                saved.TargetId == (sample.Target == null ? null : sight.TargetId) : saved.Kind == "decision") &&
            restored.Moments[^1].Text == played.Moments[^1].Text &&
            (witnessed ? PassageLayout.Current(book, restored).Any(b => b.Text.Contains(sight.Excerpt, StringComparison.Ordinal)) :
                restored.Moments[^1].Text.Contains(sight.Excerpt, StringComparison.Ordinal)) &&
            (saved.Cues == null || ProfileTimeline.ValidConduct(sample, saved.Cues)),
            "The committed action must preserve its visible excerpt, performer and audience on reload.");
        var status = saved.Cues == null ? "unavailable" : saved.Cues.Count == 0 ? "insufficient" : "rated";
        var current = ProfileTimeline.RecentAssessments(book, state).FirstOrDefault(a => a.Revision == turn.Revision);
        int chapter = edition.Scene(state.SceneId).Chapter;
        bool SameOwner(string id, string? other) => book.ProfileIdentities.At(id, other, scene.Chapter) ==
            book.ProfileIdentities.At(id, other, chapter);
        Check.That(SameOwner(actor, saved.TargetId) ? current != null && current.Status == status &&
            current.Kind == saved.Kind && current.ActorId == actor && current.TargetId == saved.TargetId &&
            current.Cues.SequenceEqual(saved.Cues ?? []) : current == null,
            "Only the original role holder can retain the assessment.");
        foreach (var cue in saved.Cues ?? [])
        foreach (var person in here.People.Where(p => p.Id != actor))
        {
            var trait = ProfileCharacteristic.Find(cue.Trait)!;
            var view = ProfileTimeline.Perception(book, state, person.Id, actor, cue.Trait);
            bool recipient = observers.Contains(person.Id) && (!trait.Directed || person.Id == saved.TargetId) &&
                SameOwner(person.Id, actor) && (trait.Group != "Feelings" || chapter == scene.Chapter);
            Check.That(view == ProfileTimeline.Perception(book, played.State, person.Id, actor, cue.Trait) &&
                (recipient ? view != null && view.LatestRevision == turn.Revision && view.Source == saved.Kind &&
                    view.Expressed == cue.Value && view.Evidence == cue.Evidence : view?.LatestRevision != turn.Revision) &&
                ProfileTimeline.Perception(book, state, actor, person.Id, cue.Trait)?.LatestRevision != turn.Revision,
                "Only the correct observers and direction can receive a new perception.");
        }
        return new(availability, status, saved.Kind, saved.Cues is { Count: > 0 }
            ? string.Join(", ", saved.Cues.Select(c => c.Trait)) : "-");
    }
}
