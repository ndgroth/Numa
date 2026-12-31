using Numa.Web.Services;
using static Numa.BookStudio.StudioSource;

namespace Numa.BookStudio;

public sealed partial class StudioAnalysis(IStoryProvider provider)
{
    public async Task<StudioDraft> GenerateAsync(ImportedBook source, StudioRequest request, string cacheDirectory,
        IProgress<StudioProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        Require(Short(request.Title, 200) && Short(request.Author, 160), "Enter a book title and author.");
        Require(request.PeriodGuidance is { Length: <= 1200 } && request.Viewpoints is { Count: <= 8 } && request.Viewpoints.All(v => Short(v, 120)),
            "Enter up to eight character names and at most 1,200 characters of period guidance.");
        if (!provider.Enabled) throw new InvalidOperationException("Book analysis needs the configured OpenRouter provider. Enable Numa AI and configure its server-side key.");
        if (request.Threads is null)
            request=request with {Threads=await StudioStoryThreads.AnalyzeAsync(source,provider,Path.Combine(cacheDirectory,"thread-cache"),progress,cancellationToken)};
        AnalyzedVoice? analyzed = null;
        if (request.Voice is null)
        {
            analyzed = await ManuscriptVoiceAnalysis.AnalyzeAsync(source,provider,Path.Combine(cacheDirectory,"voice-cache"),progress,cancellationToken);
            request = request with { Voice=analyzed.Voice };
        }
        var windows = StudioSource.Windows(source).ToArray();
        Require(windows.Length > 0, "No readable paragraphs were found.");
        var directory = Directory.CreateDirectory(Path.Combine(cacheDirectory, Convert.ToHexStringLower(
            System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(source.Sha256))))).FullName;
        var calls = new StudioModelCalls(provider, directory);
        var people = new List<StudioPerson>();
        var beats = new List<TracedBeat>();
        var settingClues = new List<SettingSignal>();

        for (var index = 0; index < windows.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var window = windows[index];
            progress?.Report(new("Reading the source", index, windows.Length, $"Chapter {window.Chapter} · {window.Heading}"));
            var recent = people.TakeLast(8);
            var text = string.Join(' ', window.Paragraphs.Select(p => p.Text));
            var recognized = people.Where(p => p.Aliases.Any(a => text.Contains(a, StringComparison.OrdinalIgnoreCase)));
            var roster = recognized.OrderByDescending(p => p.Appearances).Concat(recent).Distinct().Take(40)
                .Select(p => new { p.Name, aliases = p.Aliases.Take(5) }).ToArray();
            var citations = new StudioCitations(window.Paragraphs);
            var input = new { request.Title, request.Author, requestedNames = request.Viewpoints, window.Chapter, window.Heading, knownCast = roster, paragraphs = citations.Paragraphs };
            var prompt = calls.HasCheckpoint("source extraction", StoryTask.Reasoning, ExtractPrompt, input) ? ExtractPrompt :
                calls.HasCheckpoint("source extraction", StoryTask.Reasoning, EnsemblePrompt, input) ? EnsemblePrompt :
                calls.HasCheckpoint("source extraction", StoryTask.Reasoning, EnsemblePrompt + StudioCasting.Instructions, input)
                    ? EnsemblePrompt + StudioCasting.Instructions
                    : EnsemblePrompt + StudioCasting.Instructions + CastEvidence.Instructions;
            if (!calls.HasCheckpoint("source extraction", StoryTask.Reasoning, prompt, input))
                prompt += CapabilityPreparation.PhysicalEvidence;
            var notes = await calls.ReadAsync<WindowNotes>("source extraction", StoryTask.Reasoning, prompt, input,
                value => CheckNotes(value, citations), cancellationToken);
            var windowCast = new Dictionary<string, StudioPerson>(StringComparer.Ordinal);
            foreach (var signal in notes.People)
            {
                var nameKey = Key(signal.Name);
                var person = StudioPerson.Resolve(signal, people, windowCast.Values, index);
                person.Observe(signal, index);
                windowCast.Add(nameKey, person);
            }
            settingClues.AddRange(notes.Setting);
            foreach (var beat in notes.Beats)
            {
                var participants = beat.Viewpoints.Select(name => windowCast[Key(name)]).Distinct().ToList();
                foreach (var person in participants) person.Appearances++;
                var views = participants.Select(p => p.Id).ToList();
                var present = (beat.Present ?? beat.Viewpoints).Select(name => windowCast[Key(name)].Id).Concat(views).Distinct().ToList();
                beats.Add(new(beats.Count + 1, index, window, beat, present, views));
            }
        }
        progress?.Report(new("Reading the source", windows.Length, windows.Length, $"{beats.Count} episodes traced"));
        if (beats.Count==0 && request.Viewpoints.Count==0)
        {
            // A discursive selection can be read and explored through its own narrator.
            var selected = FullBookCompiler.CreateDraft(source,request,token:cancellationToken);
            return selected with { Cast=selected.Cast.Where(p=>p.Id==FullBookCompiler.BaselineId).ToList(),
                Scenes=selected.Scenes.Where(s=>s.Viewpoint==FullBookCompiler.BaselineId).ToList(),
                VoiceAnalysis=analyzed?.Analysis, Threads=request.Threads! };
        }
        var protagonists = Select(people, request.Viewpoints);
        var selectedIds = protagonists.Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
        var routes = protagonists.ToDictionary(p => p.Id, p => RouteFor(beats, p.Id, request.KeyScenesOnly));
        var participating = routes.Values.SelectMany(route => route).SelectMany(b => b.Cast).ToHashSet(StringComparer.Ordinal);
        var all = people.Where(p => participating.Contains(p.Id)).ToList();
        var profiles = new List<CastProfile>();
        var setting = await BuildSettingAsync(request, windows, settingClues, calls, cancellationToken);
        for (var index = 0; index < all.Count; index++)
        {
            var person = all[index];
            progress?.Report(new("Building profiles", index, all.Count, person.Name));
            var profile = await BuildProfileAsync(person, selectedIds.Contains(person.Id), calls, cancellationToken);
            profiles.Add(person.Evidence.Apply(profile with { ReadingVoice = person.ReadingVoice ?? StudioCasting.Local(profile) }));
        }
        CastEvidence.ReadLocal(source, profiles, cancellationToken);
        var scenes = new List<AdaptedScene>();
        var total = routes.Values.Sum(r => r.Length);
        foreach (var main in protagonists)
        {
            var route = routes[main.Id];
            var previous = new Queue<AdaptedScene>();
            for (var i = 0; i < route.Length; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var beat = route[i];
                progress?.Report(new("Adapting and checking scenes", scenes.Count, total, $"{main.Name} · Chapter {beat.Window.Chapter} · {beat.Beat.Title}"));
                var scene = await BuildSceneAsync(beat, i + 1 < route.Length ? route[i + 1] : null, main, all, setting,
                    request.Voice, StudioStoryThreads.At(request.Threads,beat.Window.Chapter,beat.Beat.Evidence), previous, calls, cancellationToken);
                scenes.Add(scene);
                if (scene.ReviewFindings.Count == 0)
                {
                    previous.Enqueue(scene);
                    if (previous.Count > 3) previous.Dequeue();
                }
            }
        }
        progress?.Report(new("Adapting and checking scenes", total, total, "Source-grounded viewpoints ready"));
        var result = new StudioDraft(setting, profiles, scenes.OrderBy(s => s.Order).ToList())
            { AuthorPolicy=request.AuthorPolicy, Voice=request.Voice, VoiceAnalysis=analyzed?.Analysis, Threads=request.Threads! };
        return request.DeferParticipation ? result : ParticipationImport.Prepare(result, source, cancellationToken);
    }

    private static TracedBeat[] RouteFor(List<TracedBeat> beats, string person, bool keyScenesOnly)
    {
        var route = beats.Where(b => b.Witnesses.Contains(person));
        if (!keyScenesOnly) return route.ToArray();
        return route.GroupBy(b => b.Window.Chapter).Select(chapter =>
            chapter.OrderByDescending(b => b.Beat.Significance ?? 2)
                .ThenByDescending(b => b.Beat.Evidence.Count).ThenByDescending(b => b.Cast.Count)
                .ThenByDescending(b => b.Beat.Summary.Length).First()).OrderBy(b => b.Order).ToArray();
    }

    private static List<StudioPerson> Select(List<StudioPerson> people, IReadOnlyList<string> requested)
    {
        var available = people.Where(p => p.Appearances > 0).OrderByDescending(p => p.Appearances).ToList();
        Require(available.Count > 0, "The import found no narrative episodes with characters who could witness them.");
        if (requested.Count == 0) return available.Take(3).ToList();
        var selected = new List<StudioPerson>();
        foreach (var name in requested)
        {
            var matches = available.Where(p => p.Aliases.Any(a => Key(a) == Key(name))).ToArray();
            Require(matches.Length == 1, $"The requested viewpoint “{name}” did not identify one participating character. Source names include {string.Join(", ", available.Take(20).Select(p => p.Name))}.");
            if (!selected.Contains(matches[0])) selected.Add(matches[0]);
        }
        return selected;
    }

    private static void CheckNotes(WindowNotes notes, StudioCitations citations)
    {
        Require(notes.People is { Count: <= 20 } && notes.Setting is { Count: <= 8 } && notes.Beats is { Count: <= 6 },
            "Return at most 20 people, 8 setting clues and 6 episodes per source window.");
        var names = new HashSet<string>();
        for (var i = 0; i < notes.People.Count; i++)
        {
            var p = notes.People[i];
            Require(p is not null && Short(p.Name,120) && Key(p.Name).Length > 0 && names.Add(Key(p.Name)) &&
                p.Aliases is { Count: <= 10 } && p.Aliases.All(a => Short(a,120)) &&
                Short(p.PublicDescription) && p.Psychology is {Length:<=500}, "Cast names must be distinct with a concise visible description; psychology may be empty.");
            notes.People[i] = p! with { Evidence = citations.Resolve(p!.Evidence) };
        }
        for (var i = 0; i < notes.Setting.Count; i++)
        {
            var setting = notes.Setting[i];
            Require(setting is not null && Short(setting.Observation), "Each setting observation needs a description.");
            notes.Setting[i] = setting! with { Evidence = citations.Resolve(setting!.Evidence) };
        }
        for (var i = 0; i < notes.Beats.Count; i++)
        {
            var b = notes.Beats[i];
            Require(b is not null && Short(b.Title, 120) && Short(b.Location, 120) && Short(b.Summary, 700),
                $"Episode {i + 1} needs a title and location up to 120 characters and summary up to 700.");
            Require(b!.Viewpoints is { Count: > 0 and <= 12 }, $"Episode {i + 1} needs 1–12 participating viewpoints.");
            List<string> ResolveNames(List<string> values)
            {
                var resolved = new List<string>();
                foreach (var name in values)
                {
                    Require(Short(name, 120), $"Episode {i + 1} has an empty or overlong participant name.");
                    var candidates = notes.People.Where(p => Key(p.Name) == Key(name)).ToList();
                    if (candidates.Count == 0) candidates = notes.People.Where(p => p.Aliases.Any(a => Key(a) == Key(name))).ToList();
                    Require(candidates.Count == 1, $"Episode {i + 1} names '{name}'. Use exactly one name from the people array: {string.Join(", ", notes.People.Select(p => p.Name))}.");
                    if (!resolved.Contains(candidates[0].Name)) resolved.Add(candidates[0].Name);
                }
                return resolved;
            }
            citations.ResolveList(b.Evidence);
            Require(b.Present is null or {Count: <= 20} && b.Significance is null or >= 1 and <= 3,
                "Each episode may have up to 20 participants and a significance rank between 1 and 3.");
            var witnesses = ResolveNames(b.Viewpoints);
            var present = b.Present is null ? null : ResolveNames(b.Present).Concat(witnesses).Distinct().ToList();
            Require(present is null or { Count: <= 20 }, "Select at most 20 individually identified people present.");
            notes.Beats[i] = b with { Viewpoints = witnesses, Present = present };
        }
    }

    private const string ExtractPrompt = """
        STUDIO_EXTRACT. Read the supplied novel paragraphs in order. Extract grounded story evidence for an author.
        Recognize the requested characters across spelling variants, titles and translations only when the text supports their identity.
        Reuse known character names; keep namesakes and people merely mentioned distinct. Include a requested name as an alias when it identifies this person.
        For each person give only an introduction-safe visible description and brief psychology AT THIS EVENT supported by behavior or dialogue.
        Extract concrete clues to era, geography, material culture, available objects and social relations; flag uncertain inferences in their wording.
        Summarize up to six key episodes in chronological reading order. Preserve developments in whatever the source follows,
        including practical work, arguments and discoveries. Record psychological or relational change only if evidenced.
        List viewpoints only for physically present participants or the explicit viewpoint character. A sender mentioned in a letter is not in the room.
        Skip front matter, tables of contents, publisher ads, footnotes and non-narrative pages; return empty arrays when appropriate.
        Return exactly {"people":[{"name":"...","aliases":[],"publicDescription":"...","psychology":"...","evidence":{"paragraphId":"...","quote":"..."}}],
        "setting":[{"observation":"...","evidence":{"paragraphId":"...","quote":"..."}}],
        "beats":[{"title":"...","summary":"...","location":"...","viewpoints":["name"],"evidence":[{"paragraphId":"...","quote":"..."}]}]}.
        For every evidence citation copy a supplied paragraph id and the matching span ref, e.g. {"paragraphId":"p0002-001","quote":"q1"}.
        The editor inserts the exact wording of that span. Each episode's viewpoints must exactly match name values in this reply's people array.
        Keep the object compact. Use an empty psychology string if the passage supplies no evidence for a disposition.
        """;

    private const string EnsemblePrompt = ExtractPrompt + """

        Include supporting speakers, family members and other scene partners in people, including those outside the requested viewpoints.
        For EACH beat add "present":["exact person name"] for physically present participants (including scene partners) and "significance":1, 2 or 3.
        3 means a decisive development in the section's concerns, 2 means a meaningful step, and 1 means connective action.
        Viewpoints lists the people whose own experience can anchor a playable scene. A present person need not have their own route.
        """;
}
