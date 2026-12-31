using System.Diagnostics.CodeAnalysis;

namespace Numa.Core;

internal static partial class BookValidator
{
    internal static void Validate(BookEdition book)
    {
        Identifier(book.Id, "book.id");
        if (book.Pronunciations is { } pronunciations &&
            (book.FormatVersion < 5 || pronunciations.Count is 0 or > 512 ||
            pronunciations.Any(p => p.Key.Length is 0 or > 48 || !p.Key.All(char.IsLetter) ||
                p.Value is not { Length: > 0 and <= 36 } || !char.IsLetter(p.Value[0]) ||
                !char.IsLetter(p.Value[^1]) || p.Value.Any(c => !char.IsLetter(c) && c != '-'))))
            throw new BookValidationException("Pronunciations require format 5 and up to 512 single words with short, hyphenated respellings.");
        if (book.FormatVersion is < 1 or > BookEdition.LegacyFormat) throw new BookValidationException("Unsupported book format version.");
        if (book.SoundFiles is { } files)
        {
            if (book.FormatVersion < StoryRecording.FormatVersion || files.Count is 0 or > StoryRecording.MaximumFiles)
                throw new BookValidationException("Sound files require format 13 and a list of up to 64 recordings.");
            var recordings = new Dictionary<StoryRecording,string>();
            foreach (var file in files)
                if (StoryRecording.Parse(file) is not { } recording || !recordings.TryAdd(recording,file))
                    throw new BookValidationException("Each sound file must name a distinct cue or chapter cue.");
            book.Recordings = recordings;
        }
        if (book.FormatVersion >= 2 && (book.NarrativeStyle is null || book.IncidentalPolicy is null))
            throw new BookValidationException("This format needs a narrative style and an incidental policy.");
        if (book.NarrativeStyle is { } style)
        {
            if (style.Voice is { IsValid: false }) throw new BookValidationException("Invalid manuscript voice profile.");
            Required(style.Perspective, "narrativeStyle.perspective");
            Required(style.Tense, "narrativeStyle.tense");
            Required(style.Tone, "narrativeStyle.tone");
            if (style.Perspective.Length > 300 || style.Tense.Length > 300 || style.Tone.Length > 300 ||
                style.Guidelines is null || style.Guidelines.Count > 20 || style.Guidelines.Any(x => string.IsNullOrWhiteSpace(x) || x.Length > 300))
                throw new BookValidationException("Narrative style guidelines are invalid.");
            if (new[] { style.PickupTemplate, style.StoreTemplate, style.GiveTemplate, style.PlaceInTemplate, style.PlaceOnTemplate, style.RetrieveTemplate }
                .Any(value => value is not null && (string.IsNullOrWhiteSpace(value) || value.Length > 500)))
                throw new BookValidationException("Narrative style action templates are invalid.");
            if ((style.PickupTemplate is not null && !style.PickupTemplate.Contains("{item}", StringComparison.Ordinal)) ||
                (style.StoreTemplate is not null && (!style.StoreTemplate.Contains("{item}", StringComparison.Ordinal) || !style.StoreTemplate.Contains("{container}", StringComparison.Ordinal))) ||
                (style.GiveTemplate is not null && (!style.GiveTemplate.Contains("{item}", StringComparison.Ordinal) || !style.GiveTemplate.Contains("{recipient}", StringComparison.Ordinal))))
                throw new BookValidationException("Narrative style action templates need their item, container and recipient placeholders.");
        }
        var environments = new HashSet<string>(StringComparer.Ordinal);
        if (book.IncidentalPolicy is { } policy)
        {
            if (policy.ProtectedTerms is null || policy.CommonObjects is null || policy.Environments is null ||
                policy.ProtectedTerms.Count > 500 || policy.CommonObjects.Count > 500 || policy.Environments.Count > 100 ||
                policy.ProtectedTerms.Concat(policy.CommonObjects).Any(x => string.IsNullOrWhiteSpace(x) || x.Length > 60))
                throw new BookValidationException("The incidental policy has invalid terms.");
            foreach (var environment in policy.Environments)
            {
                if (environment is null) throw new BookValidationException("The incidental policy contains a null environment.");
                Identifier(environment.Id, "incidentalPolicy.environments.id");
                if (!environments.Add(environment.Id) || environment.Objects is null || environment.Objects.Count > 500 ||
                    environment.Objects.Any(x => string.IsNullOrWhiteSpace(x) || x.Length > 60))
                    throw new BookValidationException("The incidental policy contains an invalid or repeated environment.");
            }
        }
        Required(book.Edition, "book.edition");
        Required(book.Title, "book.title");
        Required(book.Author, "book.author");
        Required(book.Description, "book.description");
        Asset(book.Cover, "book.cover");

        var scenes = Index(book.Scenes, scene => scene.Id, "book.scenes");
        var arcs = Index(book.Arcs, arc => arc.Id, "book.arcs");
        var characters = Index(book.Characters, character => character.Id, "book.characters");
        var facts = Index(book.Facts, fact => fact.Id, "book.facts");
        var factIds = facts.Keys.ToHashSet(StringComparer.Ordinal);
        var sceneIds = scenes.Keys.ToHashSet(StringComparer.Ordinal);
        var locations = scenes.Values.Select(s => s.Location).ToHashSet(StringComparer.Ordinal);
        var localActionIds = new HashSet<string>(StringComparer.Ordinal);
        var effects = new Dictionary<(string, string), EmotionalEffect>();
        var reactions = new Lazy<ILookup<(string Actor,string Contact),string>>(() =>
            book.Scenes.SelectMany(s=>s.Actions.Where(a=>a.EmotionalEffect!=null)
                .Select(a=>(s.ViewpointId,Effect:a.EmotionalEffect!)))
                .ToLookup(item=>(item.Effect.CharacterId,item.ViewpointId),item=>item.Effect.Emotion));
        void CheckEffect(Scene scene, StoryAction action)
        {
            if (action.EmotionalEffect is not { } effect) return;
            if (!effect.IsValid || scene.ViewpointId == effect.CharacterId || !scene.People.Any(p => p.Id == effect.CharacterId))
                throw new BookValidationException($"Emotional effect on '{scene.Id}.{action.Id}' needs a complete response from a present counterpart.");
            effects.Add((scene.Id,action.Id),effect);
        }
        var scenarios = Index(book.Scenarios, scenario => scenario.Id, "book.scenarios");
        if (!scenes.ContainsKey(book.StartScene))
            throw new BookValidationException($"Unknown start scene '{book.StartScene}'.");
        foreach (var arc in arcs.Values)
        {
            Required(arc.Title, $"{arc.Id}.title");
            if (arc.Kind is not null && (string.IsNullOrWhiteSpace(arc.Kind) || arc.Kind.Length > 100 || arc.Kind.Any(char.IsControl)))
                throw new BookValidationException($"{arc.Id}.kind needs a short, nonempty description.");
            var beats = Index(arc.Beats, beat => beat.Id, $"{arc.Id}.beats");
            if (beats.Count == 0) throw new BookValidationException($"{arc.Id} needs at least one beat.");
            foreach (var beat in beats.Values)
            {
                Required(beat.Title, $"{beat.Id}.title");
                if (beat.Scenes is null || beat.Scenes.Count == 0) throw new BookValidationException($"{beat.Id} needs at least one scene.");
                References(beat.Scenes, sceneIds, $"{beat.Id}.scenes");
                if (beat.Requires is null || beat.Forbids is null)
                    throw new BookValidationException($"{beat.Id} has invalid fact conditions.");
                References(beat.Requires, factIds, $"{beat.Id}.requires");
                References(beat.Forbids, factIds, $"{beat.Id}.forbids");
                Disjoint(beat.Requires, beat.Forbids, $"{beat.Id} requires and forbids");
            }
        }
        foreach (var character in characters.Values)
        {
            if (character.Communication is { } communication && (book.FormatVersion < 6 || !communication.IsValid))
                throw new BookValidationException($"{character.Id}.communication needs a valid profile in book format 6.");
            if (character.ReadingVoice is { } voice && (book.FormatVersion < 5 || !voice.IsValid))
                throw new BookValidationException($"{character.Id}.readingVoice needs a valid performance profile in book format 5.");
            if (character.Portrait is not null) Asset(character.Portrait, $"{character.Id}.portrait");
            Required(character.Name, $"{character.Id}.name");
            if (character.Name.Length > 120 || character.PublicDescription is { Length: > 600 } ||
                character.Aliases is null || character.Aliases.Any(alias => string.IsNullOrWhiteSpace(alias) || alias.Length > 120) ||
                character.ViewpointTraits is null || character.ViewpointTraits.Any(trait => string.IsNullOrWhiteSpace(trait) || trait.Length > 300))
                throw new BookValidationException($"{character.Id} has invalid profile data.");
        }

        foreach (var fact in facts.Values)
        {
            Required(fact.Kind, $"{fact.Id}.kind");
            Required(fact.Label, $"{fact.Id}.label");
            if (fact.Assertions is { } assertions && (assertions.Count > 12 ||
                assertions.Any(text => string.IsNullOrWhiteSpace(text) || text.Length > 1800 || !text.Any(char.IsLetterOrDigit))))
                throw new BookValidationException($"'{fact.Id}' needs concise, nonempty state assertions.");
            if (fact.KnownTo is null || fact.KnownTo.Distinct(StringComparer.Ordinal).Count() != fact.KnownTo.Count)
                throw new BookValidationException($"{fact.Id}.knownTo needs distinct viewpoint IDs.");
            foreach (var viewpoint in fact.KnownTo) Identifier(viewpoint, $"{fact.Id}.knownTo");
            if (fact.Relationship is { } relation)
            {
                Identifier(relation.Aspect, $"{fact.Id}.relationship.aspect");
                if (!characters.ContainsKey(relation.From) || !characters.ContainsKey(relation.To) || relation.From == relation.To)
                    throw new BookValidationException($"{fact.Id} needs two distinct character profiles for its relationship.");
                if (fact.Kind != "relationship" || fact.KnownTo.Count != 0)
                    throw new BookValidationException($"{fact.Id} uses kind 'relationship'. Its holder determines who knows it.");
            }
        }

        foreach (var scene in scenes.Values)
        {
            if (scene.Ambience is not null && !StorySound.Ambiences.Contains(scene.Ambience))
                throw new BookValidationException($"Unknown ambience on scene {scene.Id}.");
            Required(scene.Title, $"{scene.Id}.title");
            Required(scene.Location, $"{scene.Id}.location");
            if (scene.PlaceId is not null) Identifier(scene.PlaceId, $"{scene.Id}.placeId");
            if (scene.Surfaces is null || scene.Surfaces.Count > 32 ||
                scene.Surfaces.Any(surface => !IncidentalActions.ValidSurface(surface)) ||
                scene.Surfaces.Distinct(StringComparer.OrdinalIgnoreCase).Count() != scene.Surfaces.Count)
                throw new BookValidationException($"{scene.Id}.surfaces needs distinct surface names of up to 60 characters.");
            if (scene.InitialPlacements is null || scene.InitialPlacements.Count>32)
                throw new BookValidationException($"{scene.Id} has invalid initial object placements.");
            foreach (var prop in Index(scene.InitialPlacements,p=>p.Id,$"{scene.Id}.initialPlacements").Values)
                if (!IncidentalActions.ValidSurface(prop.Name) || !scene.Surfaces.Contains(prop.Surface,StringComparer.OrdinalIgnoreCase))
                    throw new BookValidationException($"{scene.Id} needs a named loose object and an accessible surface.");
            Required(scene.Passage, $"{scene.Id}.passage");
            if (scene.PassageSounds is { } sounds && (book.FormatVersion < 9 || scene.Ending ||
                sounds.Count > StorySound.MaximumPassageSounds || sounds.Any(sound => sound is null ||
                    !StorySound.IsPassageCue(sound,book.FormatVersion) || sound.Length is < 1 or > StorySound.MaximumSoundEvidenceLength ||
                    sound.Start < 0 || sound.Start > scene.Passage.Length - sound.Length) ||
                sounds.Distinct().Count() != sounds.Count))
                throw new BookValidationException($"{scene.Id} has invalid passage sound cues.");
            Identifier(scene.ViewpointId, $"{scene.Id}.viewpointId");
            if (scene.ViewpointId != "protagonist") Required(scene.ViewpointName, $"{scene.Id}.viewpointName");
            if (scene.AllowInferredPersonalStorage && (!scene.AllowIncidentalItems || scene.ViewpointId=="source-narrator" || scene.Ending))
                throw new BookValidationException($"Inferred personal storage requires a playable character in {scene.Id}.");
            if (scene.ViewpointTraits is null || scene.ViewpointTraits.Any(string.IsNullOrWhiteSpace))
                throw new BookValidationException($"{scene.Id}.viewpointTraits is invalid.");
            if (scene.IncidentalItems is null || scene.IncidentalItems.Any(item => string.IsNullOrWhiteSpace(item) || item.Length > 60) ||
                scene.IncidentalItems.Distinct(StringComparer.OrdinalIgnoreCase).Count() != scene.IncidentalItems.Count)
                throw new BookValidationException($"{scene.Id}.incidentalItems needs distinct item names of at most 60 characters.");
            if (scene.People is null || scene.People.Count > 20) throw new BookValidationException($"{scene.Id}.people is invalid.");
            if (scene.ViewpointPortrait is not null) Asset(scene.ViewpointPortrait, $"{scene.Id}.viewpointPortrait");
            if (scene.Speakers is null) throw new BookValidationException($"{scene.Id}.speakers is invalid.");
            foreach (var speaker in Index(scene.Speakers,s=>s.Id,$"{scene.Id}.speakers").Values)
            {
                Required(speaker.Name,$"{scene.Id}.speakers.name");
                if (speaker.Portrait is not null) Asset(speaker.Portrait,$"{scene.Id}.speakers.portrait");
            }
            if (scene.Containers is null || scene.Containers.Any(item => string.IsNullOrWhiteSpace(item) || item.Length > 60))
                throw new BookValidationException($"{scene.Id}.containers has an unsupported value.");
            if (scene.Environments is null || scene.Environments.Distinct(StringComparer.Ordinal).Count() != scene.Environments.Count ||
                scene.Environments.Any(id => !environments.Contains(id)))
                throw new BookValidationException($"{scene.Id}.environments references an unknown or repeated environment.");
            var people = new HashSet<string>(StringComparer.Ordinal);
            foreach (var person in scene.People)
            {
                if (person is null) throw new BookValidationException($"{scene.Id}.people contains a null entry.");
                Identifier(person.Id, $"{scene.Id}.people.id");
                Required(person.Name, $"{scene.Id}.people.name");
                if (person.SpeechCue is { } cue && (!person.CanConverse || cue.Length > 240 || string.IsNullOrWhiteSpace(cue)))
                    throw new BookValidationException($"{scene.Id}.{person.Id} needs a concise, audible cue for an available conversation partner.");
                if (person.Portrait is not null) Asset(person.Portrait,$"{scene.Id}.people.portrait");
                if (person.Agency is { IsValid: false }) throw new BookValidationException($"{scene.Id}.{person.Id} needs valid offer and request responses.");
                if (person.Aliases is null || person.Aliases.Any(string.IsNullOrWhiteSpace)) throw new BookValidationException($"{scene.Id}.people aliases are invalid.");
                if (person.GuardedItems is null || person.GuardedItems.Any(string.IsNullOrWhiteSpace) ||
                    (person.NoticesPickup && (person.GuardedItems.Count == 0 || string.IsNullOrWhiteSpace(person.PickupReaction) || string.IsNullOrWhiteSpace(person.LaterBehavior))))
                    throw new BookValidationException($"{scene.Id}.people needs a clear observed response and later behaviour.");
                Identifier(person.PickupBeliefKind, $"{scene.Id}.people.pickupBeliefKind");
                Identifier(person.PickupTraitKind, $"{scene.Id}.people.pickupTraitKind");
                if (person.PickupBeliefDescription is { Length: > 300 } || person.PickupTraitDescription is { Length: > 300 })
                    throw new BookValidationException($"{scene.Id}.people reaction descriptions are too long.");
                if (!people.Add(person.Id)) throw new BookValidationException($"{scene.Id}.people repeats a character.");
            }
            if (scene.Direction is {} direction && (book.FormatVersion<BookEdition.ThematicDevelopmentFormat ||
                !direction.Valid(scene.Passage) || direction.RequiresMotiveFormat && book.FormatVersion<BookEdition.MotiveFormat ||
                direction.Return is {} change && !change.Valid(scenes,scene)))
                throw new BookValidationException($"{scene.Id} needs a verified local style cue and a valid earlier decision for a return.");
            if (scene.ContentNotice is {} notice && (book.FormatVersion<BookEdition.EncounterFormat || !notice.Valid ||
                notice.RequiresThematicFormat && book.FormatVersion<BookEdition.ThematicDevelopmentFormat))
                throw new BookValidationException($"{scene.Id} needs a short public content notice and levels from 0 to 3 in format 46.");
            if (scene.Communication is { } modes && (book.FormatVersion < 6 || modes.Count > 21 ||
                modes.Any(p => p.Value is not { IsValid: true } || p.Key != scene.ViewpointId && !people.Contains(p.Key))))
                throw new BookValidationException($"{scene.Id}.communication needs profiles for participants in book format 6.");
            if (scene.CharacterDetails is { } details && (book.FormatVersion < 6 || details.Count > 32 ||
                scene.ViewpointId == "source-narrator" || scene.Interventions.Count != 0 || scene.SourceEntryOffset is not null ||
                details.Any(d => d is null || d.CharacterId != scene.ViewpointId && !people.Contains(d.CharacterId) ||
                    d.Start < 0 || d.Length is <= 0 or > 240 || d.Start > scene.Passage.Length - d.Length ||
                    string.IsNullOrWhiteSpace(scene.Passage.Substring(d.Start,d.Length)))))
                throw new BookValidationException($"{scene.Id}.characterDetails must point to disclosed descriptions in a character scene.");
            if (scene.Chapter < 0)
                throw new BookValidationException($"{scene.Id}.chapter must be nonnegative.");
            if (scene.Image is not null)
                Asset(scene.Image, $"{scene.Id}.image");

            var actions = Index(scene.Actions, action => action.Id, $"{scene.Id}.actions");
            CheckSpeech(scene,scene.Passage,scene.Speech);
            if (scene.NarratedQuotes is { } narrated)
            {
                var starts = SpeechAttribution.QuotationRanges(scene.Passage).Select(range => range.Start.Value).ToHashSet();
                starts.ExceptWith(scene.Speech.Select(line => line.Start));
                if (book.FormatVersion < 5 || narrated.Count > 2048 || narrated.Any(start => !starts.Remove(start)))
                    throw new BookValidationException($"Invalid, repeated or already assigned narrator quotation in {scene.Id}.");
            }
            ValidateMedia(book,scene,reactions);
            foreach (var person in scene.People)
                CheckSpeech(scene,person.PickupReaction ?? "",person.PickupSpeech);
            if (scene.Ending && actions.Count > 0)
                throw new BookValidationException($"Ending scene '{scene.Id}' cannot offer actions.");
            foreach (var action in actions.Values)
            {
                ValidateAction(action, factIds, sceneIds, $"{scene.Id}.{action.Id}");
                CheckSpeech(scene,action.Passage,action.Speech,action.Hearing!=null);
                if (action.EmotionalEffect is { } effect)
                    CheckSpeech(scene,effect.FollowupPassage,effect.FollowupSpeech);
                CheckEffect(scene,action);
                localActionIds.Add(action.Id);
            }
        }

        ValidateIdentities(book);
        var globalIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var rule in book.Rules)
        {
            if (rule?.Action is null)
                throw new BookValidationException("Every edition-wide rule needs an action.");
            if (rule.Action.Hearing!=null)
                throw new BookValidationException("A hearing rule requires an identified local audience.");
            var id = rule.Action.Id;
            Identifier(id, "book.rules.action.id");
            if (localActionIds.Contains(id) || !globalIds.Add(id))
                throw new BookValidationException($"Edition-wide action '{id}' needs a unique ID.");
            References(rule.Scenes, sceneIds, $"{id}.scenes");
            References(rule.Locations, locations, $"{id}.locations");
            References(rule.Visited, sceneIds, $"{id}.visited");
            References(rule.Unvisited, sceneIds, $"{id}.unvisited");
            Disjoint(rule.Visited, rule.Unvisited, $"{id} requires visited and unvisited");
            ValidateAction(rule.Action, factIds, sceneIds, id);
            if (rule.Action.EmotionalEffect != null || rule.Action.Speech is not { Count:0 })
                foreach (var scene in book.Scenes.Where(rule.AppliesTo))
                {
                    CheckEffect(scene,rule.Action);
                    CheckSpeech(scene,rule.Action.Passage,rule.Action.Speech);
                    if (rule.Action.EmotionalEffect is { } effect)
                        CheckSpeech(scene,effect.FollowupPassage,effect.FollowupSpeech);
                }
        }

        foreach (var scenario in scenarios.Values)
        {
            Required(scenario.Title, $"{scenario.Id}.title");
            if (scenario.StartMinute < 0)
                throw new BookValidationException($"{scenario.Id}.startMinute must be nonnegative.");
            if (!scenes.ContainsKey(scenario.Scene))
                throw new BookValidationException($"Scenario '{scenario.Id}' opens in unknown scene '{scenario.Scene}'.");
            References(scenario.InitialFacts, factIds, $"{scenario.Id}.initialFacts");
        }

        ValidatePossessions(book);
        ValidateItems(book);
        PhysicalItems.ValidateFunctions(book);
        ValidateWorld(book,scenes,facts);
        foreach (var scene in book.Scenes)
        {
            if (scene.Capabilities is { } profile && (book.FormatVersion < 7 || !profile.IsValid || scene.ViewpointId == "source-narrator"))
                throw new BookValidationException($"{scene.Id} needs a valid viewpoint capability profile in book format 7.");
            PhysicalItems.ValidateUses(book,scene);
            Attention.Validate(book, scene);
            foreach (var action in scene.Actions) ActionHearing.Validate(book,scene,action);
            ReasoningQuestions.Index(scene);
            if (scene.Interventions is null || scene.Interventions.Count > 64)
                throw new BookValidationException($"Invalid source intervention list in {scene.Id}.");
            var registered = new HashSet<string>(StringComparer.Ordinal);
            foreach (var cut in scene.Interventions)
            {
                if (cut is null || scene.ViewpointId!="source-narrator" || string.IsNullOrWhiteSpace(cut.ParagraphId) ||
                    !cut.IsBoundary(scene.Passage) ||
                    !registered.Add(cut.ActionId) || !scene.Actions.Any(a=>a.Id==cut.ActionId) &&
                    !book.Rules.Any(r=>r.Action.Id==cut.ActionId && r.AppliesTo(scene)))
                    throw new BookValidationException($"Source intervention in {scene.Id} needs a paragraph boundary and a distinct action in that scene.");
            }
        }
        ValidateSituations(book);
        ValidateSceneContinuity(book, facts);
        DialogueReturn.Validate(book, scenes, facts);
        BindExclusiveStates(book, facts);
        EvidenceHistory.Validate(book, scenes);
        Correspondence.Validate(book);
        DeductionDialogue.Validate(book,scenes);
        Carriers.Validate(book, scenes);
        Inspection.Validate(book, scenes);
        ValidateHistoryScopes(book,scenes);
        ValidateLiteraryLinks(book,scenes);
        ValidatePerspectives(book,scenes);
        Cooperation.Validate(book, scenes);
        ParticipationRules.Validate(book);
        KnowledgeHistory.Validate(book);
        ObservableChanges.Validate(book, facts);
        EpisodeMemory.Validate(book);
        ActionTiming.Validate(book, scenes);
        ValidateEvents(book, scenes, facts);
        VolumeContinuity.Validate(book);
        ValidateProgress(book, arcs);
        StoryReachability.Validate(book, scenes);
        book.ScenesById = scenes;
        InteriorLife.Validate(book);
        ExchangeRule.Validate(book);
        ValidatePolicy(book,sceneIds,factIds);
        ConversationVoice.Index(book);
        CharacterReality.ValidateEvidence(book);
        book.FactsById = facts;
        book.RulesByAction = book.Rules.ToDictionary(rule => rule.Action.Id, StringComparer.Ordinal);
        GoalPlanning.ValidateMethods(book);
        book.Chapters = book.Scenes.ToLookup(s=>s.Chapter);
        book.CastById = characters;
        foreach (var scene in book.Scenes) ActionDiscovery.Index(book, scene);
        ExpansionRules.Validate(book);
        LiteraryTreatment.Validate(book);
        book.AdultReading=book.HasExpansions || book.Scenes.Any(s=>s.ContentNotice is {AdultsOnly:true} or {SexualContent:3} ||
            s.Actions.Any(a=>a.Participation?.Roles?.Intimate==true));
        book.ResponseIndex = ResponseIndex.Bind(book);
        book.Encounters = EncounterIndex.Bind(book);
        book.DisclosureIndex = PassageSafety.Index(book.Facts);
        book.PrivateTraits = PassageSafety.IndexTraits(book);
        book.EmotionalEffects = effects;
        book.BeatIndex = StoryEngine.IndexBeats(book, scenes, facts);
        StoryTime.Validate(book);
    }

    private static void CheckSpeech(Scene scene, string passage, List<SpokenSpan> speech,bool hearing=false)
    {
        if (speech is null) throw new BookValidationException($"{scene.Id} needs a valid speech list.");
        int end = 0;
        foreach (var line in speech)
        {
            if (line is null || line.Start < end || line.Length <= 0 || line.Start > passage.Length - line.Length ||
                line.Delivery is not null && (!hearing && scene.Media is null || !ReadingVoice.ValidDelivery(line.Delivery)) ||
                !ReadingVoice.ValidTake(line.Take) || line.Take.HasValue && scene.Media is null ||
                char.IsLowSurrogate(passage[line.Start]) || char.IsHighSurrogate(passage[line.Start+line.Length-1]) ||
                passage.AsSpan(line.Start,line.Length).IsWhiteSpace())
                throw new BookValidationException($"Invalid or overlapping dialogue in {scene.Id}.");
            if (line.CharacterId != scene.ViewpointId && !scene.People.Any(p=>p.Id==line.CharacterId) &&
                !scene.Speakers.Any(p=>p.Id==line.CharacterId) && !scene.Actions.Any(a=>a.Id.StartsWith($"enter-role.{line.CharacterId}.",StringComparison.Ordinal)))
                throw new BookValidationException($"Dialogue in {scene.Id} needs an identified speaker in this scene.");
            end = line.Start + line.Length;
        }
    }

    private static void ValidatePossessions(BookEdition book)
    {
        var known = new Dictionary<string, ScenePossession>(StringComparer.Ordinal);
        var cast = book.Characters.Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
        var privateEvents = book.Facts.Where(f => !f.ReaderVisible && f.Kind == "event").Select(f => f.Id).ToHashSet();
        var sourceLengths = book.Scenes.Where(s=>s.ViewpointId=="source-narrator" && !s.Ending)
            .ToLookup(s=>s.Chapter,s=>s.Passage.Length);
        bool Present(Scene scene, string id) => !string.IsNullOrWhiteSpace(id) && id != "source-narrator" &&
            (id == scene.ViewpointId || scene.People.Any(p => p.Id == id) || scene.ViewpointId == "source-narrator" && cast.Contains(id) &&
                (scene.Actions.Any(a => a.Handoff is { } h && (h.FromId == id || h.ToId == id)) ||
                    scene.SourceHandoffs.Any(e=>e.Transfer.FromId==id || e.Transfer.ToId==id)));
        foreach (var scene in book.Scenes)
        {
            if (scene.SourceEntryOffset is int at && (at < 0 || scene.ViewpointId=="source-narrator" ||
                scene.Ending || !sourceLengths[scene.Chapter].Any(length => at <= length)))
                throw new BookValidationException($"Invalid source entry position for {scene.Id}.");
            if (scene.SourceHandoffs is null || scene.SourceHandoffs.Count > 64 ||
                scene.SourceHandoffs.Count > 0 && (scene.ViewpointId != "source-narrator" || scene.Ending))
                throw new BookValidationException($"Invalid source handoffs in {scene.Id}.");
            int previousOffset = 0;
            var events = new HashSet<string>();
            foreach (var e in scene.SourceHandoffs)
            {
                if (e?.Transfer is not {} h || e.Quote is not {Length: > 0 and <= 350} || e.EndOffset < previousOffset ||
                    e.EndOffset < e.Quote.Length || e.EndOffset > scene.Passage.Length ||
                    !scene.Passage.AsSpan(0,e.EndOffset).EndsWith(e.Quote,StringComparison.Ordinal) ||
                    h.SourceEvent is null || !privateEvents.Contains(h.SourceEvent) || !events.Add(h.SourceEvent) ||
                    h.FromId == h.ToId || h.FromId=="source-narrator" || h.ToId=="source-narrator" ||
                    !cast.Contains(h.FromId) || !cast.Contains(h.ToId) || scene.Possessions?.Any(p=>p?.Id==h.ItemId)!=true)
                    throw new BookValidationException($"A source handoff in {scene.Id} needs a cited event, two characters and a local item.");
                previousOffset = e.EndOffset;
            }
            if (scene.Possessions is null || scene.Possessions.Count > 32)
                throw new BookValidationException($"Invalid possessions in {scene.Id}.");
            foreach (var prop in Index(scene.Possessions, p => p.Id, $"{scene.Id}.possessions").Values)
            {
                if (string.IsNullOrWhiteSpace(prop.Name) || prop.Name.Length > 60 ||
                    !Present(scene, prop.HolderId) && !(prop.HolderId == "source-narrator" && scene.ViewpointId == prop.HolderId))
                    throw new BookValidationException($"Possession '{prop.Id}' needs a name and a present initial holder.");
                if (prop.FirstHolderId is { } first && (!cast.Contains(first) || first == "source-narrator"))
                    throw new BookValidationException($"Possession '{prop.Id}' has an unknown original holder.");
                if (known.TryGetValue(prop.Id, out var previous) && (previous.Name != prop.Name ||
                    (previous.FirstHolderId ?? previous.HolderId) != (prop.FirstHolderId ?? prop.HolderId)))
                    throw new BookValidationException($"Possession '{prop.Id}' has conflicting definitions.");
                known[prop.Id] = prop;
            }
        }
        if (book.Rules.Any(r => r.Action.Exchange is not null || r.Action.Handoff is not null))
            throw new BookValidationException("An exchange needs a specific scene and a present counterpart.");
        foreach (var scene in book.Scenes.Where(s => s.Actions.Any(a => a.Exchange is not null || a.Handoff is not null)))
        {
            if (!scene.Actions.Any(a => a.Exchange is null && a.Handoff is null && a.Held is null && a.Requires.Count == 0 && a.Forbids.Count == 0))
                throw new BookValidationException($"Scene '{scene.Id}' needs an alternative when a trade is unavailable.");
            foreach (var action in scene.Actions.Where(a => a.Handoff is not null))
            {
                var h = action.Handoff!;
                if (action.Exchange is not null || string.IsNullOrEmpty(h.ItemId) || !known.ContainsKey(h.ItemId) ||
                    h.FromId == h.ToId || !Present(scene, h.FromId) || !Present(scene, h.ToId) ||
                    h.SourceEvent is not null && !privateEvents.Contains(h.SourceEvent))
                    throw new BookValidationException($"Handoff '{action.Id}' requires one named item and two present people.");
            }
            foreach (var deal in scene.Actions.Select(a => a.Exchange).OfType<ItemExchange>())
                if (string.IsNullOrEmpty(deal.GiveId) || string.IsNullOrEmpty(deal.ReceiveId) ||
                    deal.GiveId == deal.ReceiveId || !known.ContainsKey(deal.GiveId) || !known.ContainsKey(deal.ReceiveId) ||
                    deal.PersonId == scene.ViewpointId || !scene.People.Any(p => p.Id == deal.PersonId))
                    throw new BookValidationException($"Scene '{scene.Id}' exchanges unknown possessions or lacks its counterpart.");
        }
    }

    private static void BindExclusiveStates(BookEdition book, IReadOnlyDictionary<string, FactDefinition> facts)
    {
        // A relationship aspect and a physical fixture each have one current state.
        // Their groups are distinct even if an author reuses the same identifier.
        var states = facts.Values.Where(f => f.Relationship is not null || f.Fixture is not null)
            .ToLookup(f => (f.Relationship,f.Fixture), f => f.Id);
        book.ExclusiveFacts = states.SelectMany(g => g.Select(id => (Id: id, Other: g.Where(x => x != id).ToArray())))
            .ToDictionary(x => x.Id,x => x.Other,StringComparer.Ordinal);
        if (states.Count == 0) return;

        IEnumerable<FactDefinition> ChosenStates(IEnumerable<string> ids, string source)
        {
            var chosen = ids.Select(id => facts[id]).Where(f => f.Relationship is not null || f.Fixture is not null).ToArray();
            if (chosen.GroupBy(f => (f.Relationship,f.Fixture)).Any(group => group.Count() > 1))
                throw new BookValidationException($"{source} sets conflicting states of one relationship or fixture.");
            return chosen;
        }

        foreach (var scenario in book.Scenarios)
            _ = ChosenStates(scenario.InitialFacts, scenario.Id);
        foreach (var action in book.Scenes.SelectMany(scene => scene.Actions).Concat(book.Rules.Select(rule => rule.Action)))
        {
            var replacements = ChosenStates(action.Add, action.Id)
                .SelectMany(f => states[(f.Relationship,f.Fixture)].Where(id => id != f.Id)).ToArray();
            action.SetExclusiveRemovals(replacements);
        }
    }

    private static void ValidateAction(StoryAction action, IReadOnlySet<string> facts, IReadOnlySet<string> scenes, string where)
    {
        if (action.Id.StartsWith("emotional-followup-",StringComparison.Ordinal))
            throw new BookValidationException($"{where} uses an ID reserved for a remembered interaction.");
        Required(action.Label, $"{where}.label");
        Required(action.Passage, $"{where}.passage");
        if (action.WitnessSummary is not null && string.IsNullOrWhiteSpace(action.WitnessSummary))
            throw new BookValidationException($"{where}.witnessSummary cannot be empty.");
        if (action.Minutes < 0)
            throw new BookValidationException($"{where}.minutes must be nonnegative.");
        if (action.To is not null && !scenes.Contains(action.To))
            throw new BookValidationException($"{where}.to references unknown scene '{action.To}'.");
        foreach (var alias in action.Aliases)
            Required(alias, $"{where}.aliases");
        References(action.Requires, facts, $"{where}.requires");
        References(action.Forbids, facts, $"{where}.forbids");
        References(action.Add, facts, $"{where}.add");
        References(action.Remove, facts, $"{where}.remove");
        Disjoint(action.Requires, action.Forbids, $"{where} requires and forbids");
        Disjoint(action.Add, action.Remove, $"{where} adds and removes");
    }

    private static void Required([NotNull] string? value, string where)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new BookValidationException($"{where} needs a nonempty string.");
    }

    internal static void Identifier(string? id, string where)
    {
        Required(id, where);
        if (!id.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_' or '.') ||
            !char.IsAsciiLetterOrDigit(id[0]))
            throw new BookValidationException($"{where} has invalid identifier '{id}'.");
    }

    private static Dictionary<string, T> Index<T>(List<T> entries, Func<T, string> key, string where)
        where T : class
    {
        var result = new Dictionary<string, T>(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            if (entry is null)
                throw new BookValidationException($"{where} contains a null entry.");
            var id = key(entry);
            Identifier(id, where);
            if (!result.TryAdd(id, entry))
                throw new BookValidationException($"{where} repeats identifier '{id}'.");
        }
        return result;
    }

    private static void References(List<string> ids, IReadOnlySet<string> allowed, string where)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in ids)
        {
            if (id is null || !allowed.Contains(id))
                throw new BookValidationException($"{where} references unknown value '{id}'.");
            if (!seen.Add(id))
                throw new BookValidationException($"{where} repeats value '{id}'.");
        }
    }

    private static void Disjoint(List<string> first, List<string> second, string message)
    {
        var conflict = first.Intersect(second, StringComparer.Ordinal).FirstOrDefault();
        if (conflict is not null)
            throw new BookValidationException($"{message} the same fact '{conflict}'.");
    }

    private static void Asset(string path, string where)
    {
        Required(path, where);
        var decoded = Uri.UnescapeDataString(path);
        if (decoded.IndexOfAny(['\\', ':', '?', '#', '%']) >= 0 || decoded.Any(char.IsControl) ||
            decoded.Split('/').Any(part => part is "" or "." or ".."))
            throw new BookValidationException($"{where} must be a relative path inside the book's public assets.");
    }
}
