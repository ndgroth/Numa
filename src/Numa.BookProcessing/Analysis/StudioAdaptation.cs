using System.Text.RegularExpressions;
using Numa.Web.Services;
using static Numa.BookStudio.StudioSource;

namespace Numa.BookStudio;

public sealed partial class StudioAnalysis
{
    private sealed record CharacterSketch(string PublicDescription, string Motivation, string PrivateProfile, List<StudioEvidence> Evidence);
    private sealed record SceneWriting(string Title, string Location, string Passage, List<string> Traits, List<StudioEvidence> Evidence,
        List<SceneDetail> Details, List<SceneChoice> Choices, string? Ambience = null,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        List<SceneParticipant>? Participants = null, PreparedExploration? Exploration = null,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        System.Text.Json.JsonElement? Speech = null);
    private sealed record CoherenceVerdict(bool Accept, List<string> Problems);

    private static async Task<SettingProfile> BuildSettingAsync(StudioRequest request, ReadingWindow[] windows,
        List<SettingSignal> clues, StudioModelCalls calls, CancellationToken token)
    {
        var context = Sample(clues.DistinctBy(c => c.Evidence).ToArray(), 45);
        var samples = Sample(windows, 12).Select(w => w.Paragraphs[0]).Select(s =>
            new SourceSlice(s.Id, s.Text[..Math.Min(s.Text.Length, 360)])).ToArray();
        var evidence = context.Select(c => new SourceSlice(c.Evidence.ParagraphId, c.Evidence.Quote)).Concat(samples).ToArray();
        var citations = new StudioCitations(evidence);
        var excerptsInput = new { request.Title, request.Author, request.PeriodGuidance, context, paragraphs = citations.Paragraphs };
        const string instruction = """
            STUDIO_SETTING. Establish the source's setting for adaptation based on the provided direct evidence.
            Give period, geography, material culture, communication methods, social conventions, and any documented changes of era or setting.
            Respect the author's period guidance; if unsupported by this edition, express the uncertainty. For a mixed-period or fantasy book
            describe the local distinctions. When evidence cannot date the book, say so and restrict inventions to the observed world.
            Give brief practical constraints for scene writing. Excluded terms must be literal names of incompatible props or technologies
            in the language of the proposed scenes, only if excluded throughout the story. No counterexamples or negations in reader-facing prose.
            For each evidence quote copy the matching q-reference from the supplied paragraph; the editor inserts its exact wording.
            Return {"period":"...","place":"...","constraints":["..."],"excludedTerms":["..."],"evidence":[{"paragraphId":"...","quote":"..."}]}.
            """;
        // Some editions put all dates and locations in book/chapter headings, not the paragraph text.
        // A resumed project keeps the setting its existing scenes were generated with.
        var headings = Sample(windows.Select(w => w.Heading).Distinct().ToArray(), 40);
        object input = calls.HasCheckpoint("period and setting", StoryTask.Reasoning, instruction, excerptsInput)
            ? excerptsInput : new { request.Title, request.Author, request.PeriodGuidance, context, paragraphs = citations.Paragraphs, headings };
        return await calls.ReadAsync<SettingProfile>("period and setting", StoryTask.Reasoning, instruction, input, value =>
        {
            Require(Short(value.Period, 280) && Short(value.Place, 300) && value.Constraints is { Count: > 0 and <= 16 } &&
                value.Constraints.All(x => Short(x, 300)) && value.ExcludedTerms is { Count: <= 40 } && value.ExcludedTerms.All(x => Short(x, 60)),
                "The setting needs a period, place and brief enforceable constraints.");
            citations.ResolveList(value.Evidence, 48);
        }, token);
    }

    private static async Task<CastProfile> BuildProfileAsync(StudioPerson person, bool playable, StudioModelCalls calls, CancellationToken token)
    {
        var first = person.History[0].Signal;
        var aliases = person.Aliases.Where(s => !s.Equals(person.Name, StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal).ToList();
        if (!playable) return new(person.Id, person.Name, aliases, first.PublicDescription, first.Psychology, first.Psychology, [first.Evidence]);
        var timeline = Sample(person.History, 18);
        var excerpts = timeline.Select(h => new SourceSlice(h.Signal.Evidence.ParagraphId, h.Signal.Evidence.Quote)).ToArray();
        var citations = new StudioCitations(excerpts);
        var sketch = await calls.ReadAsync<CharacterSketch>("character profile", StoryTask.Reasoning, """
            STUDIO_PROFILE. Build an author dossier grounded in observations in reading order. publicDescription is one outward detail
            safe from the first introduction; do not reveal identity twists, future events, secrets or a private motive there.
            Distinguish motivations, coping behavior and changing beliefs over the course of the story. Use tentative phrasing for
            psychological inference and avoid clinical diagnoses. Both motivation and privateProfile may be empty if the source only establishes an observable role. Record changes only when evidenced.
            Return {"publicDescription":"...","motivation":"...","privateProfile":"...","evidence":[{"paragraphId":"...","quote":"..."}]}.
            For each evidence quote copy a q-reference from the cited paragraph; the editor inserts its exact wording.
            """, new { person.Name, aliases, timeline, paragraphs = citations.Paragraphs }, value =>
        {
            Require(Short(value.PublicDescription) && value.Motivation is {Length:<=700} && value.PrivateProfile is {Length:<=1800}, "Provide a concise visible description, motivation and private psychological profile.");
            citations.ResolveList(value.Evidence);
        }, token);
        // The global, reader-facing description comes exclusively from the source window in which
        // this person was first identified. The psychology derived from the entire arc stays private.
        return new(person.Id, person.Name, aliases, first.PublicDescription, sketch.Motivation, sketch.PrivateProfile,
            sketch.Evidence.Prepend(first.Evidence).Distinct().ToList());
    }

    private static async Task<AdaptedScene> BuildSceneAsync(TracedBeat beat, TracedBeat? following, StudioPerson main,
        List<StudioPerson> cast, SettingProfile setting, Numa.Core.ManuscriptVoice? voice, string[] threads,
        Queue<AdaptedScene> previous, StudioModelCalls calls, CancellationToken token)
    {
        var present = cast.Where(p => beat.Cast.Contains(p.Id)).Select(p => new { p.Id, p.Name }).ToArray();
        var local = beat.Window.Paragraphs;
        var citations = new StudioCitations(local);
        // Only give the author model psychological evidence from this episode or earlier. The complete dossier is for the editor.
        var priorSignals = main.History.Where(h => h.Order <= beat.WindowIndex).TakeLast(6).Select(h => h.Signal).ToArray();
        var context = new
        {
            setting, voice, threads, viewpoint = new { main.Id, main.Name }, present, beat.Window.Chapter, beat.Window.Heading,
            episode = beat.Beat, sourceParagraphs = citations.Paragraphs, priorSignals,
            previousScenes = previous.Select(s => new { s.Title, s.Location, s.Traits,
                choices=s.Choices.Select(c=>new { c.Label, c.Outcome, c.Knowledge, c.RelationshipTo, c.RelationshipState }) }).ToArray(),
            nextBaseline = following is null ? null : new { following.Beat.Title, following.Beat.Location, following.Beat.Summary }
        };
        string[] corrections = [];
        SceneWriting? previousAttempt = null;
        SceneWriting? lastValidated = null;
        try
        {
            for (var revision = 0; revision < 3; revision++)
            {
                var input = new { context, corrections, previousAttempt };
                var prompt = calls.HasCheckpoint("viewpoint scene", StoryTask.Prose, ScenePrompt, input) ? ScenePrompt : ScenePrompt + ParticipantPrompt;
                if (present.Any(person=>person.Id!=main.Id)) prompt += "\n" + CitedEmotionalReaction.Instructions;
                if (voice is not null) prompt += "\n" + PreparedExploration.Instructions;
                if (!calls.HasCheckpoint("viewpoint scene", StoryTask.Prose, prompt, input)) prompt += "\n" + StudioSpeech.Instructions;
                if (!calls.HasCheckpoint("viewpoint scene", StoryTask.Prose, prompt, input)) prompt += CastEvidence.Contact;
                if (!calls.HasCheckpoint("viewpoint scene", StoryTask.Prose, prompt, input)) prompt += CapabilityPreparation.Agency;
                var scene = await calls.ReadAsync<SceneWriting>("viewpoint scene", StoryTask.Prose, prompt, input, candidate =>
                {
                    Require(Short(candidate.Title, 160) && Short(candidate.Location, 160) && Short(candidate.Passage, 2800) &&
                        candidate.Traits is { Count: <= 6 } && candidate.Traits.All(t => Short(t, 280)), "Supply a viewpoint passage. Include concise traits only when supported.");
                    citations.ResolveList(candidate.Evidence);
                    Require(candidate.Details is { Count: > 0 and <= 6 }, "Supply source observations and a plausible enrichment.");
                    foreach (var detail in candidate.Details)
                    {
                        Require(detail is not null && Short(detail.Kind, 32) && Short(detail.Name, 60) && Short(detail.Description, 500) &&
                            detail.Basis is "source" or "inferred", "A detail needs its kind, name, observable description, basis and evidence.");
                        citations.ResolveList(detail!.Evidence);
                    }
                    Require(candidate.Choices is { Count: >= 1 and <= 3 }, "Supply one to three meaningful choices.");
                    Require(candidate.Exploration is not { IsValid:false }, "Supply two complete local exploration turns with distinct prompt aliases.");
                    var ids = cast.Where(p => beat.Cast.Contains(p.Id) && p.Id != main.Id).ToArray();
                    if (candidate.Participants is { } participants)
                    {
                        Require(participants.Count <= ids.Length && participants.All(p => p is not null && ids.Any(i => i.Id == p.PersonId)
                            && p.Agency is not { IsValid: false }) && participants.DistinctBy(p => p.PersonId).Count() == participants.Count,
                            "Each participant response needs a distinct, present counterpart's exact id and a valid response.");
                        foreach (var p in participants) citations.ResolveList(p.Evidence, 6);
                    }
                    var labels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    for (int i = 0; i < candidate.Choices.Count; i++)
                    {
                        var choice = candidate.Choices[i];
                        var where = $"Choice {i+1}";
                        Require(choice is not null && Short(choice.Label, 160) && labels.Add(choice.Label.Trim()), $"{where}.label must be distinct and 1–160 characters.");
                        Require(Short(choice!.Outcome, 650), $"{where}.outcome needs a concrete consequence of at most 650 characters.");
                        Require(choice.Participation == null && choice.ParticipationRequires == null,
                            $"{where}. Participation decisions and boundaries require editorial review.");
                        Require(choice.Knowledge.Length <= 300, $"{where}.knowledge is longer than 300 characters.");
                        if (!string.IsNullOrWhiteSpace(choice.RelationshipTo))
                        {
                            var key = Key(choice.RelationshipTo);
                            var matches = ids.Where(p => p.Id.Equals(choice.RelationshipTo.Trim(), StringComparison.OrdinalIgnoreCase) || p.Aliases.Append(p.Name).Any(a => Key(a) == key)).ToArray();
                            Require(matches.Length == 1, $"{where}.relationshipTo '{choice.RelationshipTo}' must identify another present person. Allowed IDs: {string.Join(", ", ids.Select(p => p.Id))}. Use null for both relationship fields when nobody else is present.");
                            Require(Short(choice.RelationshipState, 300), $"{where}.relationshipState needs the viewpoint’s attitude toward the named person, up to 300 characters.");
                            choice = choice with { RelationshipTo = matches[0].Id };
                        }
                        else Require(string.IsNullOrWhiteSpace(choice.RelationshipState), $"{where}.relationshipState is present without a counterpart.");
                        if (choice.EmotionalReaction is { } reaction)
                        {
                            var counterpart = ids.FirstOrDefault(p => p.Id == reaction.Effect?.CharacterId);
                            var otherNames = ids.Where(p=>p!=counterpart).Append(main).SelectMany(p=>p.Aliases.Append(p.Name));
                            var problem = reaction.Problem(choice,main.Id,counterpart is null ? [] : counterpart.Aliases.Append(counterpart.Name),otherNames);
                            Require(problem is null,problem ?? "");
                            var evidence = citations.Resolve(reaction.Evidence);
                            reaction=reaction with { Evidence=evidence };
                            Require(local.Any(p=>p.Id==evidence.ParagraphId && reaction.IsWithinEpisode(candidate.Evidence,p.Text)),
                                "Cite a source span available by the scene's focal event to support this emotional response.");
                            choice = choice with { EmotionalReaction = reaction };
                        }
                        if (following is null) choice = choice with { CallbackLabel = "", CallbackOutcome = "" };
                        Require(choice.CallbackLabel.Length <= 160 && choice.CallbackOutcome.Length <= 650 &&
                            string.IsNullOrWhiteSpace(choice.CallbackLabel) == string.IsNullOrWhiteSpace(choice.CallbackOutcome),
                            $"{where} needs both callbackLabel (up to 160 characters) and callbackOutcome (up to 650), or two empty strings.");
                        candidate.Choices[i] = choice;
                    }
                    var readerText = new[] { candidate.Title, candidate.Location, candidate.Passage }.Concat(candidate.Traits)
                        .Concat(candidate.Details.SelectMany(d => new[] { d.Name, d.Description }))
                        .Concat(candidate.Choices.SelectMany(c => new[] { c.Label, c.Outcome, c.Knowledge, c.RelationshipState ?? "", c.CallbackLabel, c.CallbackOutcome }))
                        .Concat(candidate.Choices.SelectMany(c => c.EmotionalReaction?.Wording() ?? []));
                    foreach (var word in setting.ExcludedTerms)
                        Require(!readerText.Any(t => Regex.IsMatch(t, @"(?<![\p{L}\p{Nd}])" + Regex.Escape(word) + @"(?![\p{L}\p{Nd}])", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)),
                            $"A scene contains a period-incompatible term from the setting: {word}.");
                }, token);

                lastValidated = scene;
                var review = await calls.ReadAsync<CoherenceVerdict>("coherence check", StoryTask.Reasoning, """
                    STUDIO_COHERENCE. Audit the proposed scene against the supplied source and setting as an editor.
                    Check exact identity and actual presence, chronology, prior knowledge under the chosen viewpoint, consistency with prior episodes,
                    psychology grounded in action, period-specific vocabulary, props, institutions and social behavior. Compare every source-labelled detail to its quote.
                    Invented ordinary detail may elaborate what the evidence permits; it cannot change the event, contradict the setting, invent a known motive,
                    resolve a mystery early, or attribute another character's private thoughts to the viewpoint. Check that optional choices are never assumed later.
                    Verify that observations and callbacks make sense at their respective places and that callbacks restrict themselves to this character's path.
                    Compare the narrative, choice outcomes and optional exploration with the local source and manuscript voice.
                    Flag a shift to generic explanatory prose, mismatched diction or a change of narrative person unsupported by this perspective.
                    Detailed actionable violence or instructions for harm must be replaced with a non-operational narrative choice.
                    Return {"accept":true,"problems":[]} only if ready. Otherwise return {"accept":false,"problems":["specific defect and correction"]}.
                    """ + "\n" + CitedEmotionalReaction.Review, new { context, scene }, verdict =>
                {
                    Require(verdict.Problems is { Count: <= 8 } && verdict.Problems.All(p => Short(p, 500))
                        && verdict.Accept == (verdict.Problems.Count == 0), "Each coherence objection needs a specific defect. An accepted scene has no objections.");
                }, token);
                if (review.Accept || revision == 2)
                {
                    return new AdaptedScene(beat.Order, beat.Window.Chapter, main.Id, scene.Title, scene.Location, scene.Passage,
                        beat.Cast, scene.Traits, scene.Evidence, scene.Details, scene.Choices)
                    { Ambience = StudioAmbience(scene.Ambience), Participants = scene.Participants ?? [], Exploration = scene.Exploration,
                        Speech = StudioSpeech.Read(scene.Speech), ReviewFindings = review.Problems };
                }
                corrections = review.Problems.ToArray();
                previousAttempt = scene;
            }
        }
        catch (InvalidDataException ex)
        {
            var findings = corrections.Append(ex.Message).Distinct().ToList();
            var retained = lastValidated;
            if (retained is null)
            {
                // A failed model response cannot erase a traced episode or turn guesses into playable facts.
                findings.Add("This scene contains the source extraction only. Adapt the passage, psychology and choices to this viewpoint before resolving this finding.");
                var signal = priorSignals.Last();
                retained = new(beat.Beat.Title, beat.Beat.Location, beat.Beat.Summary, string.IsNullOrWhiteSpace(signal.Psychology) ? [] : [signal.Psychology], beat.Beat.Evidence,
                    [], [new SceneChoice("Recall this moment", beat.Beat.Summary, "", null, null, "", "")]);
            }
            return new AdaptedScene(beat.Order, beat.Window.Chapter, main.Id, retained.Title, retained.Location, retained.Passage,
                beat.Cast, retained.Traits, retained.Evidence, retained.Details, retained.Choices) { Ambience = StudioAmbience(retained.Ambience),
                    Participants = retained.Participants ?? [], Speech = StudioSpeech.Read(retained.Speech), ReviewFindings = findings };
        }
        throw new InvalidOperationException("The scene review loop did not finish.");
    }

    private static string? StudioAmbience(string? value) => value is not null && Numa.Core.StorySound.Ambiences.Contains(value) ? value : null;

    private const string ParticipantPrompt = """

        Include an optional participants array for present supporting people when there is concrete local evidence of attention or intent.
        Each entry has personId, observesActions, hearsSpeech, agency, evidence. observesActions means this person is paying attention to the viewpoint's visible actions.
        Use hearsSpeech for a present listener addressed from out of sight. They can remember an audible question without seeing what the reader handled.
        Set canConverse only for a person the viewpoint can identify and engage directly at this moment, with source evidence.
        Watching from a concealed position or merely overhearing someone does not make them available for direct conversation.
        For agency use null if uncertain; otherwise supply {"offers":"accept or decline","requests":"lend or decline"} based on what occupies
        that person here, with optional offerPassage/requestPassage showing their outward action. Use {item} for an unspecified ordinary object,
        and optional soughtItems to restrict willingness to the specific ordinary objects this person wants.
        Each response applies only to offers or requests for ordinary possessions at this moment. Exclude private knowledge and future events.
        Include the exact paragraph id and q-reference supporting each entry. A mention elsewhere in the source is insufficient.
        """;

    private const string ScenePrompt = """
        STUDIO_SCENE. Adapt one episode from the viewpoint of the specified character, using only what this character could know at this point.
        Write an actual scene a reader can inhabit in 1–3 short paragraphs in the source language. Maintain the author's tense and viewpoint distance.
        For narrative, decisions, conversations and later recollections, use the manuscript voice and the actual local passage together.
        Let the local mode govern dialogue, imagery and sentence movement. Write fresh language appropriate to this moment.
        Preserve the pivotal baseline action and source outcome, leaving room for a different reaction. No editorial remarks. The next baseline
        is private planning material for optional callbacks only. Earlier choices are alternatives, never assume that the reader took one.
        Local threads refer to this episode's own evidence. Consider what actually carries the scene, including practical
        work, an idea, a puzzle, social convention or a place. A quiet episode can remain quiet.
        Use traits only for current dispositions directly supported by the scene. When a character is simply doing their job or observing, traits may be empty.
        Build inspectable locations, social customs and props. Include at least one source-grounded detail, and add an ordinary plausible enrichment
        when the setting supports it. Mark invented material 'inferred' and cite the source passage grounding its setting, never claim it occurred in the source.
        Use 'prop' only for portable, available, incidental objects. Fixed objects or crucial evidence use 'object'. Other kinds include 'place' and 'lore'.
        Exclude technology, materials, terms or social customs inconsistent with the local era. Keep speculative or dangerous acts narrative and non-operational.
        Supply one to three different optional actions with immediate consequences. An action can simply affect the immediate experience.
        relationshipTo is a supplied present person's exact ID, relationshipState is the viewpoint's attitude toward them; use null for both when absent.
        A callback is an optional action in the NEXT scene of THIS viewpoint, unlocked only by the earlier choice. Supply one when grounded in that later scene.
        If there is no plausible next-scene connection or the route ends here, use empty strings for both callback fields.
        Choose an audible background only when physically present in the scene: room (near-silent interior), wind (foliage), birds, rain, hearth, stream, murmur (a gathering), machine, hoofbeats, or silence. Prefer silence when uncertain or when focused conversation needs quiet.
        Return {"ambience":"silence","title":"...","location":"...","passage":"...","traits":["..."],"evidence":[{"paragraphId":"...","quote":"..."}],
        "details":[{"kind":"...","name":"...","description":"...","basis":"source or inferred","evidence":[{"paragraphId":"...","quote":"..."}]}],
        "choices":[{"label":"...","outcome":"...","knowledge":"...","relationshipTo":null,"relationshipState":null,"callbackLabel":"","callbackOutcome":""}]}.
        For each evidence cite a sourceParagraphs id and its q-reference in the quote field. The editor inserts the exact words.
        Limit detail descriptions to what is visible here.
        """;
}
