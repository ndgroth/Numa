using System.Text;
using System.Text.RegularExpressions;
using Numa.Core;

namespace Numa.BookStudio;

public static partial class EditionCompiler
{
    // Reports editorial problems before the compiler writes any output. An anchored inference
    // identifies its inspiration; an anchor alone does not establish historical truth.
    public static List<string> Check(StudioDraft draft, ImportedBook source, IReadOnlyList<string> playableIds)
    {
        var problems = new List<string>();
        problems.AddRange(StudioStoryThreads.Problems(draft.Threads,source));
        problems.AddRange(LiteraryAnalysis.Problems(draft.Literary, source));
        problems.AddRange(CharacterStudies.Problems(draft, source));
        if (problems.Count == 0) problems.AddRange(AlternativeHistories.Problems(draft,source));
        if (problems.Count == 0) problems.AddRange(AmbitionReview.Problems(draft,source));
        var paragraphs = source.Chapters.SelectMany(ch => ch.Paragraphs.Select(p => (p.Id, ch.Number, Text: NormalizeSourceText(p.Text))))
            .ToDictionary(p => p.Id, StringComparer.Ordinal);
        void Evidence(string where, List<StudioEvidence>? evidence, int? chapter = null, bool local = false)
        {
            if (evidence is null || evidence.Count == 0) { problems.Add($"{where} needs a source passage."); return; }
            var inChapter = false;
            foreach (var item in evidence)
            {
                if (item is null || string.IsNullOrWhiteSpace(item.ParagraphId) || !paragraphs.TryGetValue(item.ParagraphId, out var paragraph))
                { problems.Add($"{where} cites an unknown paragraph."); continue; }
                var quote = NormalizeSourceText(item.Quote ?? "");
                if (quote.Length == 0 || !paragraph.Text.Contains(quote, StringComparison.Ordinal))
                    problems.Add($"{where} cites text that does not occur in {item.ParagraphId}.");
                if (chapter.HasValue && paragraph.Number > chapter.Value)
                    problems.Add($"{where} uses later evidence from {item.ParagraphId}.");
                inChapter |= chapter == paragraph.Number;
            }
            if (local && !inChapter) problems.Add($"{where} needs a citation in chapter {chapter}.");
        }

        if (draft.Setting is not { } setting || draft.Cast is null || draft.Scenes is null)
            return ["A draft needs a setting, cast and scene list."];
        if (draft.ApprovedTreatments!=null && draft.Scenes.All(s=>s!=null && s.Evidence!=null && s.Choices!=null))
        {
            try { TreatmentReview.Validate(draft,source); }
            catch (InvalidDataException ex) { problems.Add(ex.Message); }
        }
        if (draft.ApprovedExpansions!=null && draft.Scenes.All(s=>s!=null && s.Evidence!=null && s.Choices!=null))
        {
            try { ExpansionReview.Validate(draft,source); }
            catch (InvalidDataException ex) { problems.Add(ex.Message); }
        }
        if (draft.Scenes.All(s=>s is {Evidence:not null,Details:not null,Possessions:not null,Choices:not null,Present:not null}))
        {
            problems.AddRange(MaterialContinuity.Problems(draft,source));
            if(draft.Cast.All(c=>c!=null) && draft.Threads!=null && draft.Threads.All(t=>t?.Beats!=null) &&
                draft.Scenes.All(s=>s.Choices.All(c=>c!=null)))
                problems.AddRange(TransferPreparation.Problems(draft,source));
        }
        if (draft.Voice is { IsValid:false })
            problems.Add("The manuscript voice needs concise technique descriptions and valid inventory placeholders.");
        if (!Fits(setting.Place, 300) || !Fits(setting.Period, 280) ||
            setting.Constraints is null || setting.Constraints.Count is < 1 or > 19 || setting.Constraints.Any(s => !Fits(s, 300)))
            problems.Add("Supply the setting, period and historical or cultural constraints.");
        Evidence("Setting", setting.Evidence);
        var excluded = setting.ExcludedTerms ?? [];
        if (excluded.Count > 500 || excluded.Any(x => string.IsNullOrWhiteSpace(x) || x.Length > 60))
            problems.Add("Period exclusions must be short, concrete terms (up to 60 characters each and 500 terms).");
        var patterns = excluded.Where(x => !string.IsNullOrWhiteSpace(x) && x.Length <= 60).Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(x => (Term: x, Pattern: new Regex(@"(?<![\p{L}\p{N}])" + Regex.Escape(x.Trim()) + @"(?![\p{L}\p{N}])",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1)))).ToArray();
        void CheckPeriod(string where, IEnumerable<string?> fields)
        {
            var text = string.Join("\n", fields);
            foreach (var (term, pattern) in patterns)
                if (pattern.IsMatch(text)) problems.Add($"{where} uses “{term}”, excluded by this edition’s setting.");
        }

        foreach (var response in draft.ApprovedResponses)
            if (response?.DevelopmentPlan?.Plan is { } development)
                foreach (var option in development.Paths)
                    if (option?.Recall is { } recall)
                        CheckPeriod("Later character initiative", [option.Action,recall.Label,recall.Passage]);
        foreach (var answer in draft.ApprovedReplies ?? [])
        {
            if (answer == null) problems.Add("An approved reply needs an alternate line.");
            else CheckPeriod("Approved reply", [answer.Label, answer.Words]);
        }
        foreach (var talk in draft.ApprovedConversations ?? [])
        {
            if (talk?.Opening == null || talk.Reply == null) problems.Add("An approved conversation needs two lines.");
            else CheckPeriod("Approved conversation", [talk.Topic, talk.Opening.Text, talk.Reply.Text]);
        }
        var cast = new HashSet<string>(StringComparer.Ordinal);
        foreach (var person in draft.Cast)
        {
            if (person is null || !ValidId(person.Id)) { problems.Add("Each cast member needs a stable identifier."); continue; }
            if (!cast.Add(person.Id)) problems.Add($"Cast ID {person.Id} is repeated.");
            if (person.PickerRole != null && !Fits(person.PickerRole,110))
                problems.Add($"Give {person.Id} a short role of at most 110 characters.");
            if (person.CastObservations is null) problems.Add($"Missing observations for {person.Id}.");
            else foreach (var citation in person.CastObservations) Evidence($"Cast observation for {person.Id}", [citation]);
            if (!Fits(person.Name, 120) || !Fits(person.PublicDescription, 600) || person.PrivateProfile is null ||
                person.Motivation is null || person.Aliases is null || person.Aliases.Any(a => !Fits(a, 120)))
                problems.Add($"Complete {person.Id}’s name and public description. Unsupported private material may be empty.");
            Evidence($"Profile {person.Id}", person.Evidence);
            if (person.CharacterDetails is not { Count: <= CastEvidence.Limit } || person.Communication is not { Count: <= CastEvidence.Limit } ||
                person.Id == FullBookCompiler.BaselineId && (person.CharacterDetails.Count > 0 || person.Communication.Count > 0))
                problems.Add($"Invalid character observations for {person.Id}.");
            else
            {
                foreach (var detail in person.CharacterDetails)
                    if (!CastEvidence.Valid(detail)) problems.Add($"Character details for {person.Id} need a short label and exact source wording.");
                    else Evidence($"Character detail for {person.Id}", [detail.Evidence]);
                foreach (var observation in person.Communication)
                    if (!CastEvidence.Valid(observation)) problems.Add($"Communication for {person.Id} needs a supported language or signal and source wording.");
                    else Evidence($"Communication for {person.Id}", [observation.Evidence]);
            }
            if (person.ReadingVoice is { } voice)
            {
                if (person.Id == FullBookCompiler.BaselineId || voice.Profile is not { IsValid: true })
                    problems.Add($"Invalid read-aloud voice for {person.Id}.");
                Evidence($"Read-aloud voice for {person.Id}", [voice.Evidence]);
            }
            if(person.Phases is null || person.Phases.Count>0 && !person.Phases.Select(phase=>phase?.Chapter??-1).SequenceEqual(person.Phases.Select(phase=>phase?.Chapter??-1).Order()))
                problems.Add($"Psychological phases for {person.Id} must be in source order.");
            foreach(var phase in person.Phases??[])
            {
                if(phase is null || !Fits(phase.Disposition,410) || phase.Evidence is null || phase.Outlook?.IsValid == false)
                {problems.Add($"Invalid psychological phase for {person.Id}.");continue;}
                Evidence($"Psychology for {person.Id}, chapter {phase.Chapter}",[phase.Evidence],phase.Chapter,local:true);
                CheckPeriod($"Psychology for {person.Id}",(phase.Outlook?.Fields() ?? []).Prepend(phase.Disposition));
            }
            CheckPeriod($"Profile {person.Id}", [person.PublicDescription, person.Motivation, person.PrivateProfile]);
        }
        if (playableIds.Count == 0 || playableIds.Distinct(StringComparer.Ordinal).Count() != playableIds.Count)
            problems.Add("Choose at least one character and select each character once.");
        foreach (var id in playableIds)
        {
            if (!cast.Contains(id)) problems.Add($"Unknown playable character {id}.");
            if (!draft.Scenes.Any(s => s?.Viewpoint == id)) problems.Add($"No source scene follows {id}.");
        }
        if (draft.PairedRoutes is not { Count: <= 48 } || draft.PairedRoutes.Any(route => route?.Story is null))
            problems.Add("Supply up to 48 valid paired routes.");
        else
        {
            var available = (draft.IncludesCompleteSource ? draft.Scenes.Where(s => s is not null).Select(s => s.Viewpoint) : playableIds)
                .ToHashSet(StringComparer.Ordinal);
            available.Remove(FullBookCompiler.BaselineId);
            var pairedCast = new BookEdition { Characters = available.Select(id => new StoryCharacter { Id = id }).ToList() };
            foreach (var route in draft.PairedRoutes)
            {
                Evidence($"Paired story {route.Story.Title}", [route.Evidence]);
                try { PairedRoutePreparation.ValidateStory(route.Story, pairedCast); }
                catch (InvalidDataException ex) { problems.Add(ex.Message); }
            }
        }

        if (draft.Situations is null) problems.Add("Supply a list of situations or an empty list.");
        var known = new HashSet<string>(StringComparer.Ordinal);
        foreach (var definition in draft.Situations ?? [])
        {
            if (definition is null || !known.Add(definition.Id) || !cast.Contains(definition.SubjectId) ||
                definition.CounterpartyId is { } other && !cast.Contains(other))
            {
                problems.Add("Each authored situation needs a distinct ID and known participants.");
                continue;
            }
            try { Situations.Validate(definition); }
            catch (BookValidationException ex) { problems.Add(ex.Message); continue; }
            CheckPeriod(definition.Id,[definition.Label,definition.Unit,..definition.Levels.Select(l => l.Label)]);
        }
        SceneEvidenceIndex? participation = null;
        DialogueIdentityIndex? dialogueCast = null;
        var measures = new Dictionary<(string Owner,string Key),CitedSituation>();
        SceneWorldPreparation.Routes? routes = null;
        var chapters = source.Chapters.Select(c => c.Number).ToHashSet();
        foreach (var group in draft.Scenes.Where(s => s?.EncounterId is not null).GroupBy(s => (s.Chapter,s.EncounterId)))
            if (!ValidId(group.Key.EncounterId) || group.Select(s => s.Viewpoint).Distinct().Count() != group.Count())
                problems.Add($"Encounter '{group.Key.EncounterId}' needs a valid identifier and one scene per viewpoint.");
        foreach (var scene in draft.Scenes)
        {
            if (scene is null) { problems.Add("A scene is missing."); continue; }
            var where = $"Chapter {scene.Chapter}, {scene.Title} ({scene.Viewpoint})";
            if (scene.MapPlace is { } mapped)
                Evidence($"{where}, map location", [mapped.Evidence], scene.Chapter, local: true);
            if (scene.InterventionAfter is { } decisionParagraph && (!paragraphs.TryGetValue(decisionParagraph,out var sourceAnchor) ||
                sourceAnchor.Number!=scene.Chapter || scene.Viewpoint==FullBookCompiler.BaselineId))
                problems.Add($"{where} needs an intervention anchor from this source section.");
            else if (scene.InterventionQuote is { } decisionQuote && (scene.InterventionAfter is null ||
                !source.Chapters.Any(c=>c.Number==scene.Chapter && SourceInterventions.Boundary(c,scene.InterventionAfter,decisionQuote,allowSectionEnd:true)!=null)))
                problems.Add($"{where} needs a unique intervention quote ending before the paragraph's outcome.");
            if (scene.ReviewFindings is null)
                problems.Add($"{where} has an invalid list of review findings.");
            else
                foreach (var finding in scene.ReviewFindings)
                    problems.Add($"{where} needs editorial review. {finding}");
            if (!cast.Contains(scene.Viewpoint) || !chapters.Contains(scene.Chapter) || scene.Order < 0 ||
                !Fits(scene.Title, 300) || !Fits(scene.Location, 300) || string.IsNullOrWhiteSpace(scene.Passage))
                problems.Add($"{where} has incomplete scene metadata or an unknown chapter/viewpoint.");
            if (scene.Present is null || scene.Present.Any(p => !cast.Contains(p)) || scene.Present.Distinct().Count() != scene.Present.Count ||
                scene.Present.Count(p => p != scene.Viewpoint) > 20) problems.Add($"{where} has invalid people present.");
            if (scene.Traits is null || scene.Traits.Any(t => !Fits(t, 300)))
                problems.Add($"{where} needs concise traits or an empty list.");
            Evidence(where, scene.Evidence, scene.Chapter, local: true);
            if (scene.SituationEvidence is { Count: > 0 } entries && scene.Choices is not null &&
                scene.Present is not null && scene.Choices.All(c => c?.Outcome is not null))
            {
                var local = new HashSet<string>(StringComparer.Ordinal);
                foreach (var entry in entries)
                {
                    if (SituationPreparation.Problem(scene,entry) is { } issue)
                    {
                        problems.Add($"{where}. {issue}");
                        continue;
                    }
                    var key = (scene.Viewpoint,entry.Key);
                    if (entry.Routine != null && measures.ContainsKey(key))
                        problems.Add($"{where} cannot start a second clock for the same measure.");
                    if (!local.Add(entry.Key) || measures.TryGetValue(key,out var prior) &&
                        !SituationPreparation.Compatible(prior,entry))
                        problems.Add($"{where} needs distinct situations and consistent identities across encounters.");
                    measures[key] = entry;
                    Evidence(where,[entry.Evidence],scene.Chapter,local:true);
                    if (scene.Viewpoint != FullBookCompiler.BaselineId && (!paragraphs.TryGetValue(entry.Evidence.ParagraphId,out var anchor) ||
                        !CitedEmotionalReaction.AvailableBy(entry.Evidence,scene.Evidence ?? [],anchor.Text)))
                        problems.Add($"{where} needs situation evidence available at this encounter.");
                    CheckPeriod(where,[entry.Label,entry.Unit,entry.Stage,entry.Wording?.Alternative]);
                }
                if (local.Count == entries.Count && !SituationPreparation.HasAlternative(scene,entries))
                    problems.Add($"{where} needs an unguarded way forward.");
            }
            foreach (var claim in scene.LocationClaims)
            {
                if (claim is null || !ValidId(claim.ItemId) || !Fits(claim.Alternative,500) || claim.Evidence is null)
                { problems.Add($"{where} needs a supported location claim and fallback."); continue; }
                Evidence(where,[claim.Evidence],scene.Chapter,local:true);
                CheckPeriod(where,[claim.Alternative]);
            }
            if (scene.SocialNotes is { } notes)
            {
                if (notes.Count > 4 || notes.Any(note => note is null || !note.IsValid) || scene.Viewpoint == FullBookCompiler.BaselineId)
                    problems.Add($"{where} needs bounded viewpoint-specific social notes.");
                foreach (var note in notes.Where(note => note is not null && note.IsValid))
                {
                    Evidence(where, [note.Evidence], scene.Chapter, local: true);
                    if (!paragraphs.TryGetValue(note.Evidence.ParagraphId, out var paragraph) ||
                        !CitedEmotionalReaction.AvailableBy(note.Evidence, scene.Evidence ?? [], paragraph.Text))
                        problems.Add($"{where} needs social notes supported by evidence available at this encounter.");
                    CheckPeriod(where, [note.Text]);
                }
            }
            if (scene.Exploration is { } exploration)
            {
                if (!exploration.IsValid || exploration.ConflictsWith((scene.Choices ?? []).Where(c=>c?.Label is not null).Select(c=>c.Label)))
                    problems.Add($"{where} needs two complete optional turns with prompts distinct from its other choices.");
                else CheckPeriod(where, [exploration.Opening.Label, exploration.Opening.Passage, exploration.Followup.Label, exploration.Followup.Passage]);
            }
            if (scene.AdditionalExploration is { } extra)
            {
                if (scene.Exploration is not { IsValid:true } prior || scene.Viewpoint==FullBookCompiler.BaselineId ||
                    !extra.IsValid || extra.ConflictsWith(prior.Phrases().Concat((scene.Choices ?? []).Where(c=>c?.Label!=null).Select(c=>c.Label))))
                    problems.Add($"{where} needs distinct commands for the additional exploration.");
                else CheckPeriod(where,[extra.Opening.Label,extra.Opening.Passage,extra.Followup.Label,extra.Followup.Passage]);
            }
            if (scene.PlaceId is not null && !ValidId(scene.PlaceId) || scene.Surfaces is null ||
                scene.Surfaces.Count > 32 || scene.Surfaces.Any(s => !Fits(s,60)) ||
                scene.Surfaces.Distinct(StringComparer.OrdinalIgnoreCase).Count() != scene.Surfaces.Count)
                problems.Add($"{where} has an invalid place or list of surfaces.");
            if (scene.Possessions is null || scene.Possessions.Count > 32)
                problems.Add($"{where} has an invalid list of possessions.");
            foreach (var prop in scene.Possessions ?? [])
            {
                if (prop is null || !ValidId(prop.Id) || !Fits(prop.Name,60) || prop.Basis is not ("source" or "inferred" or "invented") ||
                    prop.HolderId != scene.Viewpoint && scene.Present?.Contains(prop.HolderId) != true)
                { problems.Add($"{where} needs a named possession and a present initial holder."); continue; }
                Evidence($"{where}, {prop.Name}", [prop.Evidence], scene.Chapter);
                CheckPeriod(where, [prop.Name]);
            }
            CheckPeriod(where, scene.Surfaces ?? []);
            if (scene.Containers is null || scene.Containers.Count > 32 || scene.Containers.Any(c => !Fits(c,60)) ||
                scene.Containers.Distinct(StringComparer.OrdinalIgnoreCase).Count() != scene.Containers.Count)
                problems.Add($"{where} needs distinct names for accessible personal containers.");
            CheckPeriod(where, scene.Containers ?? []);
            if (scene.Participants is null || scene.Participants.Count > 20 || scene.Participants.Any(p => p is null)
                || scene.Participants.DistinctBy(p => p.PersonId).Count() != scene.Participants.Count)
                problems.Add($"{where} has invalid or duplicate participant responses.");
            else foreach (var actor in scene.Participants)
            {
                if (scene.Present?.Contains(actor.PersonId) != true || actor.PersonId == scene.Viewpoint || actor.Agency is { IsValid: false })
                    problems.Add($"{where} has invalid agency or an absent participant.");
                Evidence($"{where}, {actor.PersonId}'s response", actor.Evidence, scene.Chapter, local: true);
                if (actor.ImportedRole is { } proof)
                {
                    var local = scene.Evidence == null ? [] : (participation ??= new(source)).Through(scene,
                        proof.FromExchange ? DialogueAttribution.Lookback : 2);
                    var ongoing = proof.FromExchange && local.Count > 0 && scene.Passage != null &&
                        new DialogueAttribution((dialogueCast ??= new(draft)).At(scene.Chapter))
                        .Ongoing(scene, local).Any(t => t.Actor == actor.PersonId && actor.Evidence?.Contains(t.Evidence) == true);
                    if (scene.Evidence?.FirstOrDefault() != proof.Anchor || actor.Evidence is not { Count: > 0 } ||
                        actor.Evidence.Any(e => e == null || string.IsNullOrEmpty(e.Quote) ||
                            !local.Any(p => p.ParagraphId == e.ParagraphId && p.Text.Contains(e.Quote, StringComparison.Ordinal))) ||
                        proof.FromExchange && !ongoing ||
                        proof.FromSignal && (!actor.CanConverse ||
                            !ParticipationImport.HasSignalEvidence(scene, actor, local, (dialogueCast ??= new(draft)).At(scene.Chapter))) ||
                        proof.AddedPresence && !ongoing && !actor.Evidence.Any(e => scene.Passage?.Contains(e.Quote, StringComparison.Ordinal) == true))
                        problems.Add($"{where} needs fresh local evidence for the imported role of {actor.PersonId}.");
                }
                if (actor.SpeechCue is { } speechCue)
                {
                    if (!actor.CanConverse || !Fits(speechCue,240)) problems.Add($"{where} needs a concise cue for a speaker present in conversation.");
                    CheckPeriod(where, [speechCue]);
                }
                if (actor.Agency is { } a)
                    CheckPeriod($"{where}, {actor.PersonId}'s response", [a.OfferPassage, a.RequestPassage, a.CautiousPassage, .. a.SoughtItems ?? []]);
            }
            CheckPeriod(where, new[] {scene.Title, scene.Location, scene.Passage}.Concat(scene.Traits ?? []));
            if (scene.Details is null) problems.Add($"{where} is missing the details list.");
            foreach (var detail in scene.Details ?? [])
            {
                if (detail is null) { problems.Add($"{where} has a missing detail."); continue; }
                if (!Fits(detail.Name, 120) || !Fits(detail.Kind, 60) || string.IsNullOrWhiteSpace(detail.Description) ||
                    detail.Basis is not ("source" or "inferred" or "invented") || detail.Kind == "prop" && !Fits(detail.Name, 60))
                    problems.Add($"{where} must attribute detail “{detail.Name}” as source, inferred or invented.");
                Evidence($"{where}, {detail.Name}", detail.Evidence, scene.Chapter);
                if (detail.InitialSurface != null && (detail.Kind!="prop" || scene.Surfaces?.Contains(detail.InitialSurface,StringComparer.OrdinalIgnoreCase)!=true))
                    problems.Add($"{where} needs an accessible surface for the loose {detail.Name}.");
                if (detail.PlacedItemId != null && (detail.InitialSurface == null || !ValidId(detail.PlacedItemId)))
                    problems.Add($"{where} needs an accessible surface and a valid identifier for {detail.Name}.");
                if (detail.WhenAbsent is { } alternative)
                {
                    if (detail.InitialSurface is null || detail.PlacedItemId is null || alternative.Evidence is null ||
                        detail.Evidence?.Contains(alternative.Evidence) != true || !StudioSource.Short(alternative.Text,500) ||
                        alternative.Text.Any(char.IsControl) || alternative.Text == alternative.Evidence.Quote)
                        problems.Add($"{where} needs a cited replacement for the location of {detail.Name}.");
                    else Evidence(where,[alternative.Evidence],scene.Chapter,local:true);
                    CheckPeriod(where,[alternative.Text]);
                }
                CheckPeriod($"{where}, {detail.Name}", [detail.Name, detail.Description]);
            }
            if (scene.Capabilities != null || scene.ItemUses is { Count:>0 })
            {
                string? SourceAt(string id) => paragraphs.TryGetValue(id, out var item) && item.Number == scene.Chapter ? item.Text : null;
                if (CapabilityPreparation.Problem(scene, scene.Capabilities, scene.ItemUses,
                    CapabilityPreparation.Reachable(scene), SourceAt) is { } problem)
                    problems.Add($"{where}. {problem}");
                else
                {
                    if (scene.Capabilities?.Profile is { } profile) CheckPeriod(where, profile.Abilities);
                    foreach (var action in scene.ItemUses ?? [])
                        CheckPeriod(where, [action.Use.Label, action.Use.Passage, ..action.Use.Aliases]);
                }
            }
            if (scene.World is { } world)
            {
                routes ??= new(draft);
                string? SourceAt(string id) => paragraphs.TryGetValue(id,out var item) && item.Number == scene.Chapter ? item.Text : null;
                if (SceneWorldPreparation.Problem(scene,world,routes,SceneWorldPreparation.Items(scene),SourceAt) is { } issue)
                    problems.Add($"{where}. {issue}");
                else
                    CheckPeriod(where, world.DevelopmentText().Concat(world.SocialText()).Concat(world.ReviewReality().Select(d=>d.Description))
                        .Concat(world.Perceptions.Select(c => c.Rule.Text))
                        .Concat(world.Exposures.SelectMany(c => new[]{ c.Rule.Condition,c.Rule.Observation })));
            }
            if (scene.Direction is {} direction && (scene.Passage==null || scene.Evidence==null || !direction.Valid(scene)))
                problems.Add($"{where} needs a verified scene direction, a local cue and recognised technique settings.");
            if (scene.Direction?.Revisit is {} revisit && (draft.Scenes.FirstOrDefault(s=>s.Viewpoint==scene.Viewpoint &&
                s.Order==revisit.EarlierOrder) is not {} earlierMoment || !revisit.Matches(earlierMoment,scene)))
                problems.Add($"{where} needs a reviewed earlier decision and matching later choice.");
            if (scene.ContentNotice is {Valid:false}) problems.Add($"{where} needs a valid public notice.");
            if (scene.Choices is null || scene.Choices.Count == 0) problems.Add($"{where} needs a playable choice.");
            if (scene.Choices?.Any(choice => choice?.Forecast != null) == true &&
                PlanForecast.Problem(scene.Choices.Select(choice => choice?.Forecast).OfType<PlanForecast>(),
                    scene.Viewpoint, id => id == scene.Viewpoint || scene.Present?.Contains(id) == true,
                    scene.Passage) is { } forecastProblem)
                problems.Add($"{where} · {forecastProblem}");
            var labels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var choice in scene.Choices ?? [])
            {
                if (choice is null) { problems.Add($"{where} has a missing choice."); continue; }
                if (choice.Hearing is {} hearing)
                {
                    var voices=draft.Cast.Where(p=>p!=null && (scene.Viewpoint==p.Id || scene.Present?.Contains(p.Id)==true))
                        .Select(p=>new SpeakerCandidate(p.Id,p.Name,p.Aliases)).ToArray();
                    if (choice.Account!=null || choice.Quiet || choice.Timing!=null || choice.Participation!=null ||
                        choice.Inspection!=null || choice.Discretion!=null || choice.Message!=null)
                        problems.Add($"{where} needs an ordinary gesture or spoken outcome for an authored audience.");
                    if (hearing.Problem(scene.Viewpoint,choice.Label,scene.Passage,choice.Outcome,voices,
                        scene.World?.Reality?.Rule) is {} issue) problems.Add($"{where} · {issue}");
                    else if (choice.Motives is {} readings && (readings.Count is 0 or >12 || readings.Any(m=>
                        m==null || !m.Valid(choice.Label,choice.Outcome,hearing.Sight) ||
                        scene.Present?.Contains(m.ObserverId)!=true || !hearing.CanSupport(scene.Viewpoint,m))))
                        problems.Add($"{where} needs a received line or visible act for each proposed motive.");
                }
                if (choice.ChoiceEvidence is { } citation)
                {
                    if (!(scene.Evidence ?? []).Contains(citation))
                        problems.Add($"{where} needs its choice citation in the current scene.");
                    Evidence($"Choice for {where}", [citation], scene.Chapter, local:true);
                }
                if ((choice.Participation != null || choice.ParticipationRequires != null) &&
                    (choice.ChoiceEvidence == null || scene.Viewpoint == FullBookCompiler.BaselineId ||
                     choice.Participation is { } step && (step.Scope == null || scene.Present?.Contains(step.Scope.PartnerId) != true)))
                    problems.Add($"{where} needs local evidence and a present counterpart for a participation decision.");
                if (choice.AlternateEnding is { } ending)
                {
                    if (scene.Viewpoint == FullBookCompiler.BaselineId || choice.ChoiceEvidence is null ||
                        choice.CallbackTarget is null || choice.Local || choice.OptionalInteraction ||
                        choice.TargetOrder > choice.CallbackTarget.Order)
                        problems.Add($"{where} needs a cited character decision and a reachable later response for an alternate ending.");
                    if (!Fits(ending.Label, 300) || !Fits(ending.Outcome, 1200) || !Fits(ending.Title, 300) ||
                        !Fits(ending.Passage, 4000) || ending.Passage.Trim().Equals("The end.", StringComparison.OrdinalIgnoreCase) ||
                        ending.Passage.Trim() == ending.Outcome.Trim() ||
                        ending.Label.Trim().Equals(choice.CallbackLabel?.Trim(), StringComparison.OrdinalIgnoreCase))
                        problems.Add($"{where} needs a distinct ending decision, outcome, title and closing passage.");
                    CheckPeriod(where, [ending.Label, ending.Outcome, ending.Title, ending.Passage]);
                }
                if (choice.Hearing==null && choice.Motives is { } motives && (motives.Count is 0 or > 12 ||
                    string.IsNullOrWhiteSpace(choice.Label) || string.IsNullOrWhiteSpace(choice.Outcome) ||
                    ParticipantAnalysis.PublicAction(choice.Label) is not { } signal ||
                    motives.Any(m => m == null || !m.Valid(choice.Label, choice.Outcome, signal) ||
                        !(scene.Participants ?? []).Any(p => p.PersonId == m.ObserverId &&
                            (p.ObservesActions || p.HearsSpeech && ParticipantAnalysis.IsAudible(choice.Label))))))
                    problems.Add($"{where} needs an evidenced action and an identified observer for each interpretation.");
                if (choice.OptionalInteraction && (choice.EmotionalReaction is null || scene.Viewpoint == FullBookCompiler.BaselineId ||
                    !string.IsNullOrEmpty(choice.CallbackLabel) || choice.Exchange is not null))
                    problems.Add($"{where} needs a direct, in-place reaction for an optional social interaction.");
                if (!Fits(choice.Label, 300) || !labels.Add(choice.Label.Trim()) || string.IsNullOrWhiteSpace(choice.Outcome))
                    problems.Add($"{where} needs distinct choice labels and concrete outcomes.");
                if (string.IsNullOrWhiteSpace(choice.CallbackLabel) != string.IsNullOrWhiteSpace(choice.CallbackOutcome))
                    problems.Add($"{where}, “{choice.Label}” needs both parts of the later consequence.");
                if (choice.EmotionalReaction is { } reaction)
                {
                    var target = draft.Cast.FirstOrDefault(p => p is not null && p.Id==reaction.Effect?.CharacterId &&
                        scene.Present?.Contains(p.Id)==true && scene.Viewpoint!=FullBookCompiler.BaselineId);
                    var otherNames = draft.Cast.Where(p=>p is not null && p!=target && (p.Id==scene.Viewpoint || scene.Present?.Contains(p.Id)==true))
                        .SelectMany(p=>(p.Aliases ?? []).Append(p.Name));
                    var problem = reaction.Problem(choice,scene.Viewpoint,target is null ? [] : (target.Aliases ?? []).Append(target.Name),otherNames);
                    if (problem is not null) problems.Add($"{where}, {choice.Label}: {problem}");
                    else
                    {
                        Evidence(where,[reaction.Evidence],scene.Chapter,local:true);
                        if (!paragraphs.TryGetValue(reaction.Evidence.ParagraphId,out var anchor) ||
                            !reaction.IsWithinEpisode(scene.Evidence ?? [],anchor.Text))
                            problems.Add($"{where}, {choice.Label} needs emotional evidence available by this episode.");
                        CheckPeriod(where,reaction.Wording());
                    }
                }
                foreach (var change in choice.ArcChanges.Where(c => c.Evidence is not null))
                    if (!paragraphs.TryGetValue(change.Evidence!,out var anchor) || anchor.Number > scene.Chapter)
                        problems.Add($"{where}, “{choice.Label}” needs an arc citation available at this encounter.");
                var other = choice.RelationshipTo;
                if (!string.IsNullOrWhiteSpace(other) && (other == scene.Viewpoint || scene.Present?.Contains(other) != true) ||
                    string.IsNullOrWhiteSpace(other) != string.IsNullOrWhiteSpace(choice.RelationshipState))
                    problems.Add($"{where}, “{choice.Label}” needs a present counterpart and a directed relationship state.");
                CheckPeriod($"{where}, “{choice.Label}”", [choice.Label, choice.Outcome, choice.Knowledge,
                    choice.RelationshipState, choice.CallbackLabel, choice.CallbackOutcome]);
            }
        }
        foreach (var role in draft.Scenes.Where(s => s is not null).GroupBy(s => s.Viewpoint))
        {
            var route = role.OrderBy(s => s.Order).ToArray();
            if (route.DistinctBy(s => s.Order).Count() != route.Length || !route.Select(s => s.Chapter).SequenceEqual(route.Select(s => s.Chapter).Order()))
                problems.Add($"{role.Key}’s route has duplicate beats or moves backward through source chapters.");
            if (route[^1].Choices?.Any(a => !string.IsNullOrWhiteSpace(a?.CallbackLabel)) == true)
                problems.Add($"{role.Key}’s final scene offers a callback with no later scene.");
            var endingLabels = new Dictionary<int, HashSet<string>>();
            foreach (var episode in route)
            foreach (var choice in episode.Choices ?? [])
            {
                if (choice?.CallbackTarget is not { } link) continue;
                var target = route.FirstOrDefault(s => s.Order == link.Order && s.Order > episode.Order);
                if (target is null || string.IsNullOrWhiteSpace(choice.CallbackLabel) || link.Evidence is null ||
                    !(target.Evidence ?? []).Concat((target.Details ?? []).Where(d => d is not null).SelectMany(d => d.Evidence ?? []))
                    .Any(e => e?.ParagraphId == link.Evidence.ParagraphId && !string.IsNullOrWhiteSpace(link.Evidence.Quote) &&
                        e?.Quote?.Contains(link.Evidence.Quote, StringComparison.Ordinal) == true))
                    problems.Add($"A callback from {episode.Title} needs cited evidence in a later scene on {role.Key}’s route.");
                else Evidence($"Callback from {episode.Title}", [link.Evidence], target.Chapter, local:true);
                if (target != null && choice.AlternateEnding is { Label: { } label })
                {
                    if (!endingLabels.TryGetValue(target.Order, out var seen))
                        endingLabels[target.Order] = seen = new(StringComparer.OrdinalIgnoreCase);
                    if (!seen.Add(label.Trim()) || (target.Choices ?? []).Any(c =>
                            label.Trim().Equals(c?.Label?.Trim(), StringComparison.OrdinalIgnoreCase)))
                        problems.Add($"An alternate ending at {target.Title} needs a unique action label.");
                }
            }
        }
        if (draft.IncludesCompleteSource)
        {
            var baseline = draft.Scenes.Where(s => s?.Viewpoint == FullBookCompiler.BaselineId).OrderBy(s => s.Order).ToArray();
            if (baseline.Length != source.Chapters.Count || !baseline.Select(s => s.Chapter).SequenceEqual(source.Chapters.Select(c => c.Number)) ||
                !baseline.Select(s => s.Passage).SequenceEqual(source.Chapters.Select(c => string.Join("\n\n", c.Paragraphs.Select(p => p.Text)))))
                problems.Add("The complete-book route must contain all imported paragraphs in their original order.");
        }
        if (problems.Count == 0) problems.AddRange(InitiativeReview.Problems(draft,source));
        return problems.Distinct(StringComparer.Ordinal).ToList();
    }

    internal static string NormalizeSourceText(string value) =>
        string.Join(" ", value.Normalize(NormalizationForm.FormKC).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    private static bool Fits(string? value, int max) => !string.IsNullOrWhiteSpace(value) && value.Length <= max;
    private static bool ValidId(string? value) => Fits(value, 120) && char.IsAsciiLetterOrDigit(value![0]) &&
        value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
}
