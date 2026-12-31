using System.Text.Json;
using System.Text.Json.Serialization;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.BookStudio;

public static partial class EditionCompiler
{
    private static readonly JsonSerializerOptions PackageJson = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static void Write(string outputDirectory, string bookId, string edition, string title, string author,
        StudioDraft draft, ImportedBook source, IReadOnlyList<string> playableIds, string? coverPath = null,string? approvedArtDirectory = null)
    {
        ValidateInput(bookId, edition, title, author, draft, source, playableIds);

        var target = Path.TrimEndingDirectorySeparator(Path.GetFullPath(outputDirectory));
        var parent = Path.GetDirectoryName(target) ?? throw new InvalidDataException("Choose an edition directory.");
        if (Directory.Exists(target) && Directory.EnumerateFileSystemEntries(target).Any())
            throw new IOException("That edition directory already contains files.");
        Directory.CreateDirectory(parent);
        // Stage beside the destination so the commit is a same-volume directory rename, even when
        // the system temporary directory is on a different drive.
        var staging = Directory.CreateDirectory(Path.Combine(parent, ".studio-" + Guid.NewGuid().ToString("N")));
        try
        {
            WritePackage(staging.FullName, bookId, edition, title, author, draft, source, playableIds, coverPath,approvedArtDirectory);
            if (Directory.Exists(target)) Directory.Delete(target, recursive: false);
            EditionDirectory.Commit(staging.FullName, target);
        }
        finally
        {
            if (Directory.Exists(staging.FullName) && Path.GetDirectoryName(staging.FullName) == parent && Path.GetFileName(staging.FullName).StartsWith(".studio-", StringComparison.Ordinal))
                Directory.Delete(staging.FullName, recursive: true);
        }
    }

    // Studio commits this version by replacing its project manifest after validation.
    // No directory rename is required under a live Windows file watcher.
    internal static void WriteVersion(string editionsDirectory, Guid revision, string bookId, string edition,
        string title, string author, StudioDraft draft, ImportedBook source, IReadOnlyList<string> playableIds)
    {
        ValidateInput(bookId, edition, title, author, draft, source, playableIds);
        var parent = Path.TrimEndingDirectorySeparator(Path.GetFullPath(editionsDirectory));
        var directory = Path.Combine(parent, revision.ToString("N"));
        if (Directory.Exists(directory)) throw new IOException("An edition with that build revision already exists.");
        Directory.CreateDirectory(directory);
        try
        {
            WritePackage(directory, bookId, edition, title, author, draft, source, playableIds, null,
                Path.Combine(Path.GetDirectoryName(parent)!,"approved-art"));
        }
        catch
        {
            // The manifest cannot reference an incomplete build. Remove only our fresh version.
            if (Path.GetDirectoryName(Path.GetFullPath(directory)) == parent && Path.GetFileName(directory) == revision.ToString("N"))
            {
                try { Directory.Delete(directory, recursive: true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            throw;
        }
    }

    private static void ValidateInput(string bookId, string edition, string title, string author, StudioDraft draft,
        ImportedBook source, IReadOnlyList<string> playableIds)
    {
        if (!ValidId(bookId) || !Version.TryParse(edition, out _) || !Fits(title, 300) || !Fits(author, 200))
            throw new InvalidDataException("Supply a book identifier, numeric edition, title and author.");
        var issues = Check(draft, source, playableIds);
        if (issues.Count > 0) throw new InvalidDataException(string.Join(Environment.NewLine, issues));
    }

    private static void WritePackage(string directory, string bookId, string edition, string title, string author,
        StudioDraft draft, ImportedBook source, IReadOnlyList<string> playableIds, string? coverPath,string? approvedArtDirectory)
    {
        var assets = Directory.CreateDirectory(Path.Combine(directory, "assets"));
        var cover = WriteCover(assets.FullName, coverPath);
        draft = Prepare(draft,source,out var conversations);
        var (book, guide, geography) = Build(bookId, edition, title, author, cover, draft, source, playableIds, conversations);
        WriteJson(directory, "book.json", book);
        WriteJson(directory, "world.json", guide);
        if (geography is not null)
        {
            Directory.CreateDirectory(Path.Combine(directory, "world"));
            WriteJson(directory, "world/geography.json", new { entries = Array.Empty<WorldEntry>(), geography });
        }
        var characterProfiles = draft.Cast.Where(c => c.Id != FullBookCompiler.BaselineId)
            .ToDictionary(c => c.Id, c => new CharacterIntro(c.PickerRole ?? ShortRole(c), c.PublicDescription));
        var pairedStories = draft.PairedRoutes.Where(route => route.Approved).Select(route => route.Story).ToArray();
        new CatalogMetadata { PairedStories = pairedStories }.ValidateSharedStories(book, geography);
        var sourceChapters = source.Chapters.SelectMany(chapter => chapter.Paragraphs.Select(p => (p.Id, chapter.Number)))
            .ToDictionary(pair => pair.Id, pair => pair.Number, StringComparer.Ordinal);
        var sourceScenes = draft.Scenes.Where(scene => scene.SourceContext is not null).ToLookup(scene => scene.Viewpoint);
        var baselineCastChapters = draft.Cast.Where(person => person.Id != FullBookCompiler.BaselineId).ToDictionary(person => person.Id,
            person => person.CastObservations.Select(citation => sourceChapters.GetValueOrDefault(citation.ParagraphId))
                .Concat(sourceScenes[person.Id].Select(scene => scene.Chapter)).Where(chapter => chapter > 0).Distinct().Order().ToArray());
        var published = StoryPackage.Load(directory);
        var weather = ManuscriptWeather.Analyze(published.Book);
        var lighting = ManuscriptLighting.Analyze(published.Book);
        WriteJson(directory, "catalog.json", new { author, catalogueOnly = false, includedWithAccount = true, sample = false,
            minimumAge=published.Book.AdultReading ? 18 : (int?)null,
            characterProfiles, baselineCastChapters, pairedStories, weatherByScene = weather.Count > 0 ? weather : null,
            lightingByScene = lighting.Count > 0 ? lighting : null });
        var editorial = Directory.CreateDirectory(Path.Combine(directory, "authoring")).FullName;
        WriteJson(editorial, "adaptation.json", new { formatVersion = 1, source.FileName, source.Sha256, source.PageCount, playableIds, draft });
        SemanticIndex.Write(published,Path.Combine(editorial,"semantics.json"));
        CopyReviewedImages(published.Book,assets.FullName,approvedArtDirectory);
    }

    private static StudioDraft Prepare(StudioDraft draft,ImportedBook source,out IReadOnlyList<StoryEventRule> conversations)
    {
        ExpansionReview.Validate(draft,source);
        TreatmentReview.Validate(draft,source);
        conversations = ConversationReview.Compile(draft,source);
        if (draft.IncludesCompleteSource) draft = SourceRecurrences.AnchorPersonas(draft, source);
        draft = MaterialContinuity.WithInterventionAnchors(draft);
        return ParticipantAnalysis.Enrich(draft, source);
    }

    // Exercise the same compiled rules as the publication without allocating
    // an edition directory, touching readers or retaining an extra package.
    internal static StoryPackage Rehearse(StudioDraft draft,ImportedBook source,IReadOnlyList<string> roles)
    {
        draft = Prepare(draft,source,out var conversations);
        var (book,guide,geography) = Build("rehearsal","1.0","Decision review","Studio","cover.png",draft,source,roles,conversations);
        return StoryPackage.Load(JsonSerializer.SerializeToUtf8Bytes(book,PackageJson),
            JsonSerializer.SerializeToUtf8Bytes(guide,PackageJson),
            geography == null ? [] : [("geography.json",JsonSerializer.SerializeToUtf8Bytes(
                new { entries=Array.Empty<WorldEntry>(),geography },PackageJson))]);
    }

    private static string ShortRole(CastProfile person)
    {
        var first = person.PublicDescription.Split(". ", 2)[0].TrimEnd('.');
        return first.Length is > 0 and <= 110 ? first : "Follow this character";
    }

    private static (BookEdition Book, WorldGuide Guide, StoryGeography? Geography) Build(string id, string edition, string title, string author,
        string cover, StudioDraft draft, ImportedBook source, IReadOnlyList<string> playableIds,
        IReadOnlyList<StoryEventRule> conversations)
    {
        draft = SituationPreparation.Compile(draft);
        var cast = draft.Cast.ToDictionary(c => c.Id, StringComparer.Ordinal);
        var communication = cast.Values.Any(c => c.Communication.Count > 0)
            ? new CommunicationTimeline(source, cast.Values) : null;
        var setting = draft.Setting;
        var opening = new Scene
        {
            Id = "choose-viewpoint", Chapter = 1, Title = "Choose a character", Location = setting.Place,
            Passage = $"Whose story will you follow in {title}?"
        };
        static bool NeedsOrigins(PlanForecast? forecast) =>
            forecast?.Outcomes.Any(o => o.Belief?.MinimumSources != null) == true;
        var requires25 = conversations.Count != 0 || draft.EventRules.Any(r => r.Exchange != null || r.Initiative?.Request != null ||
            r.Discoveries.Any(d => d.Interrupt || d.Sense != null));
        var requires23 = draft.EventRules.Any(r=>r.Forecast?.Schedule?.Execution?.Rework!=null) ||
            draft.Scenes.Any(s=>CharacterReality.Requires23(s.World?.Reality?.Rule) ||
                s.Choices.Any(c=>c.Method!=null || c.Inspection?.Search!=null || c.Discretion!=null ||
                    c.Message?.UsesFormat23==true || c.MessageRequires?.Confidence!=null || c.Team?.UsesFormat23==true) ||
                s.World?.Plans?.Any(p=>p.Rule.Options.Any(o=>o.Forecast?.Schedule?.Execution?.Rework!=null))==true);
        var requires22 = draft.EventRules.Any(r => r.Forecast?.Schedule?.Execution != null) ||
            draft.Scenes.Any(s => CharacterReality.Requires22(s.World?.Reality?.Rule) ||
                s.Choices.Any(c => c.Message?.UsesFormat22 == true || c.MessageRequires?.Acknowledgement != null) ||
                s.World?.Plans?.Any(p => p.Rule.Options.Any(o => o.Forecast?.Schedule?.Execution != null)) == true);
        var requires21 = draft.Observations != null || draft.EventRules.Any(r => r.Forecast?.Schedule != null) ||
            draft.Scenes.Any(s => CharacterReality.Requires21(s.World?.Reality?.Rule) ||
                s.Choices.Any(c => c.Forecast?.Schedule != null || c.Message?.Corrects != null || c.Message?.FindingKey != null) ||
                s.World?.Plans?.Any(p => p.Rule.Options.Any(o => o.Forecast?.Schedule != null)) == true);
        var requires20 = draft.EventRules.Any(rule => rule.RelationshipRequires?.Aspect == "resentment") ||
            draft.Scenes.Any(scene => CharacterReality.Requires20(scene.World?.Reality?.Rule) ||
            scene.World?.Social?.Requirements.Any(r => r.Rule.Requires.Aspect == "resentment") == true ||
            scene.World?.Social?.Conversations.Any(c => c.Rule.Requires?.Aspect == "resentment") == true ||
            scene.Choices.Any(c => c.Inspection != null || c.Timing?.Work != null ||
                c.Message?.UsesFormat20 == true || c.MessageRequires?.Intent != null || c.Team?.UsesFormat20 == true));
        var requires19 = draft.EventRules.Any(rule => rule.Initiative?.Inquiry?.Decision != null) ||
            draft.Scenes.Any(scene => scene.Choices.Any(c => c.Timing?.Activity != null) ||
                scene.World?.Plans?.Any(p => p.Rule.Options.Any(o => o.Initiative?.Inquiry?.Decision != null)) == true);
        var requires18 = draft.PhysicalItems.Any(item => item.Capacity != null) ||
            draft.EventRules.Any(rule => rule.Initiative != null || rule.ActorBelieves?.MinimumSources != null ||
                NeedsOrigins(rule.Forecast)) ||
            draft.Scenes.Any(scene => scene.World?.HasAnswerRules == true || scene.World?.HasInitiatives == true ||
                scene.World?.Plans?.Any(p => p.Rule.Options.Any(o => NeedsOrigins(o.Forecast))) == true ||
                scene.Choices.Any(choice => choice.Carrier != null || choice.Team != null || choice.TeamRequires != null ||
                    choice.KnowledgeRequires != null || NeedsOrigins(choice.Forecast) ||
                    choice.Motives?.Any(c => c.Source != null || c.ContextFact != null) == true ||
                    choice.Message?.CarrierId != null || choice.Message?.AttachmentId != null || choice.Message?.ValidForMinutes != null ||
                    choice.Document?.CarrierId != null || choice.Account?.ValidForMinutes != null ||
                    choice.Account?.Source != null || choice.BeliefRequires?.MinimumSources != null));
        var requires17 = draft.Calendar?.Schedules != null ||
            draft.EventRules.Any(rule => rule.Appointment != null || rule.Forecast?.Interprets == true) ||
            draft.Scenes.Any(scene => scene.World?.HasAttentionRules == true || scene.World?.HasMotiveRules == true ||
                scene.Choices.Any(choice => choice.Motives != null || choice.Forecast?.Interprets == true ||
                    choice.Message != null || choice.MessageRequires != null || choice.Episode?.Importance != null));
        var requires16 = draft.PhysicalItems.Any(item => item.Fragile) ||
            draft.EventRules.Any(rule => rule.Strategy != null || rule.Forecast?.Learns == true) ||
            draft.Scenes.Any(scene => scene.World?.HasContextRules == true ||
                scene.World?.Plans?.Any(plan => plan.Rule.Options.Any(option =>
                    option.Forecast?.Learns == true || option.Strategy != null)) == true ||
                scene.Choices.Any(choice => choice.Document != null || choice.DisclosureRequires != null ||
                    choice.Account?.Basis == "cover" || choice.Forecast?.Learns == true || choice.Episode != null));
        var memories = LiteraryBindings(draft, playableIds);
        var perspectives = PerspectiveBindings(draft,playableIds,cast,out var usesInfluence);
        var goals = InitiativeReview.Compile(draft,playableIds);
        var requiresThemes = draft.Scenes.Any(s=>s.ContentNotice?.RequiresThematicFormat==true || s.Direction!=null);
        var requiresPsychology = draft.Scenes.Any(s=>s.Direction?.Revisit!=null || s.Direction?.Style?.RequiresMotiveFormat==true);
        var requiresTreatments = draft.ApprovedTreatments is {Count:>0};
        requiresTreatments |= draft.PrivateDecisions is {Count:>0};
        var requiresExpectations = draft.PrivateDecisions?.Any(p=>p.Expectation!=null)==true ||
            draft.ApprovedResponses.Any(r=>r.DevelopmentPlan?.Plan.Expectations!=null);
        var requiresSubtext = draft.PrivateDecisions?.Any(p=>p.Purpose!=null || p.Suspicion!=null)==true ||
            draft.ApprovedResponses.Any(r=>r.DevelopmentPlan?.Plan.Concealment!=null) ||
            draft.Scenes.Any(s=>s.World?.Reality?.Rule.Subtext.Any(c=>c.Observation!=null)==true);
        var requiresPerception = draft.PrivateDecisions?.Any(p=>p.Moment?.Perception!=null)==true ||
            draft.ApprovedResponses.Any(r=>r.DevelopmentPlan?.Plan.Audience!=null) ||
            draft.Scenes.Any(s=>s.World?.Social?.Attention?.Any(a=>a.Rule.Focus!=null)==true ||
                s.Choices.Any(c=>c.Hearing!=null));
        var requiresAttention = draft.PrivateDecisions?.Any(p=>p.Attention!=null)==true ||
            draft.ApprovedResponses.Any(r=>r.DevelopmentPlan?.Plan.Attention!=null) ||
            draft.Scenes.Any(s=>Wardrobe.RequiresAttentionFormat(s.World?.Body?.Rule));
        var requiresAdaptation = draft.PrivateDecisions?.Any(p=>p.Adaptation!=null)==true ||
            draft.ApprovedResponses.Any(r=>r.DevelopmentPlan?.Plan.Adaptation!=null) ||
            draft.Scenes.Any(s=>s.World?.Development?.Any(t=>t.Rule.Adaptation?.Encounter!=null)==true);
        requiresTreatments |= draft.Scenes.Any(s=>Wardrobe.RequiresTreatmentFormat(s.World?.Body?.Rule));
        requiresPsychology |= draft.Scenes.Any(s=>Wardrobe.RequiresMotiveFormat(s.World?.Body?.Rule));
        requiresPsychology |= draft.Scenes.Any(s=>s.Choices.Any(c=>c.Participation?.UsesRoles==true));
        requiresPsychology |= draft.ApprovedResponses.Any(r=>r.DevelopmentPlan?.Plan.UsesContext==true);
        requiresThemes |= draft.Scenes.Any(s=>Wardrobe.RequiresMaterialFormat(s.World?.Body?.Rule));
        requiresThemes |= draft.ApprovedResponses.Any(r=>r.DevelopmentPlan!=null);
        var book = new BookEdition
        {
            Observations = draft.Observations,
            Volumes = draft.Volumes,
            Calendar = draft.Calendar,
            Responses = ResponseReview.Compile(draft),
            ConversationVoices=ReviewedVoice.Compile(draft),
            AuthorPolicy = draft.AuthorPolicy,
            FormatVersion = draft.Volumes?.Legacies!=null ? BookEdition.LegacyFormat :
                draft.AuthorPolicy!=null ? BookEdition.AuthorPolicyFormat :
                draft.Scenes.Any(s=>s.Media?.RequiresMediaState()==true) ? BookEdition.MediaStateFormat :
                draft.ConversationVoices is {Count:>0} || draft.Exchanges?.Any(x=>x.FollowThrough?.Steps!=null)==true ? BookEdition.DeliberationFormat :
                draft.Exchanges is {Count:>0} ? BookEdition.ExchangeFormat :
                requiresAdaptation ? BookEdition.AdaptationFormat :
                requiresAttention ? BookEdition.AttentionFormat :
                requiresPerception ? BookEdition.PerceptionFormat :
                requiresSubtext ? BookEdition.SubtextFormat :
                requiresExpectations ? BookEdition.ExpectationFormat :
                requiresTreatments ? BookEdition.TreatmentFormat :
                draft.ApprovedExpansions is { Count:>0 } ? BookEdition.ExpansionFormat :
                requiresPsychology ? BookEdition.MotiveFormat :
                requiresThemes ? BookEdition.ThematicDevelopmentFormat :
                draft.ApprovedResponses.Any(r=>r.Recall!=null) ||
                draft.Scenes.Any(s=>Wardrobe.RequiresThematicFormat(s.World?.Body?.Rule) ||
                s.Choices.Any(c=>c.Participation?.UsesSequence==true)) ? BookEdition.ThematicFormat :
                draft.ApprovedResponses.Any(r=>r.WitnessId!=null) ||
                draft.Scenes.Any(s => s.ContentNotice!=null || s.World?.Body?.Rule.Wardrobe is { Count: > 0 } ||
                s.Choices.Any(c => c.Participation != null || c.ParticipationRequires != null)) ||
                perspectives.Values.Any(rows => rows.Any(p => PerspectiveEvidence.Lane(p.Kind) == "desire")) ?
                BookEdition.EncounterFormat :
                perspectives.Values.Any(rows=>rows.Any(p=>PerspectiveEvidence.ExtendedOutlook(p.Kind))) ?
                BookEdition.RelationshipOutlookFormat :
                draft.Ambitions?.Segments!=null ? BookEdition.NetworkFormat :
                draft.Ambitions?.Circle!=null || draft.EventRules.Any(r=>r.Initiative?.Relay?.Circle!=null)
                ? BookEdition.CircleFormat :
                draft.Ambitions?.Development!=null || draft.EventRules.Any(r=>r.Initiative?.Ambition?.PreviousCompetition!=null)
                ? BookEdition.DevelopmentFormat :
                draft.Ambitions is { Plans.Count:>0 } || draft.EventRules.Any(r=>r.Initiative?.Ambition!=null)
                ? BookEdition.AmbitionFormat :
                goals.Concat(draft.EventRules).Any(r=>r.Initiative?.Resumption!=null) ? BookEdition.ResumptionFormat :
                draft.Histories?.Paths.Any(p => p.Future != null) == true ? BookEdition.FutureFormat :
                draft.IncludesCompleteSource && draft.Literary?.WholeBook is { Version:2 } ?
                BookEdition.PsychologyFormat :
                goals.Concat(draft.EventRules).Any(r => r.Initiative is { Relay:not null } or { Alignment:not null }) ?
                BookEdition.SocietyFormat :
                goals.Count > 0 || draft.EventRules.Any(r => r.Initiative?.AfterResult != null) ?
                BookEdition.AgencyFormat :
                perspectives.Values.Any(rows => rows.Any(p => PerspectiveEvidence.Outlook(p.Kind))) ?
                BookEdition.OutlookFormat : usesInfluence ? BookEdition.InfluenceFormat :
                perspectives.Count > 0 ? BookEdition.PerspectiveFormat :
                memories.Values.Any(m => m.Links.Any(l => l.Behavior != null)) ? BookEdition.BehaviorFormat :
                memories.Count > 0 ? BookEdition.LiteraryFormat :
                draft.Histories is { Paths.Count: >0 } ? BookEdition.HistoryFormat :
                draft.Literary != null || draft.EventRules.Any(e => e.Routine != null) ||
                draft.Scenes.Any(s => s.SituationEvidence?.Any(e => e.Routine != null) == true)
                ? BookEdition.SimulationFormat :
                draft.Scenes.Any(s => s.ItemUses?.Any(u => u.Use.InferenceEvidence != null) == true)
                ? SceneItemUse.InferenceFormat :
                draft.ApprovedReplies?.Any(r => r.Consequences != null) == true ? ReplyConsequences.Format :
                draft.ApprovedReplies is { Count: > 0 } ? DialogueReturn.Format : requires25 ? 25 :
                draft.ApprovedResponses.Count > 0 ? 24 : requires23 ? 23 : requires22 ? 22 : requires21 ? 21 : requires20 ? 20 : requires19 ? 19 : requires18 ? 18 : requires17 ? 17 : requires16 ? 16 : draft.PhysicalItems.Any(item => item.Functions != null) ||
                draft.EventRules.Any(rule => rule.Forecast != null || rule.Expectation != null ||
                    rule.Exchange?.Any(beat => beat.Inference != null) == true) ||
                draft.Scenes.Any(s => s.World?.HasDialoguePolicy == true || s.World?.HasForecast == true ||
                    s.World?.Laws?.Any(law => law.Rule.RequiresFunction != null) == true ||
                    s.Choices.Any(choice => choice.Timing != null || choice.Forecast != null)) ? 15 :
                draft.Scenes.Any(s=>s.PassageSounds?.Any(c=>c.Design is not null)==true) ? StorySound.DescribedFormat :
                draft.Volumes?.Extended==true || draft.Calendar != null || draft.EventRules.Any(r=>r.AfterEvent!=null || r.Hint!=null) ||
                draft.Scenes.Any(s=>s.Media?.Music != null || s.World?.Reality!=null || s.World?.Body!=null ||
                    s.World?.Development?.Any(t=>t.Rule.Adaptation!=null)==true) ? 12 :
                draft.EventRules.Any(r=>r.RelationshipRequires!=null) ||
                draft.Scenes.Any(s => s.Media != null || s.World?.HasSocial == true || s.World?.Laws is { Count: > 0 }) ? 11 :
                draft.Volumes != null || draft.EventRules.Any(r => r.PlanId != null) || draft.Scenes.Any(s => s.World?.HasDevelopment == true) ? 10 :
                draft.Scenes.Any(s => s.PassageSounds is { Count: > 0 }) ? 9 :
                draft.Scenes.Any(s => s.World != null) ? 8 :
                draft.Scenes.Any(s => s.Capabilities != null || s.ItemUses is { Count:>0 }) ? 7 :
                communication is not null || cast.Values.Any(c => c.CharacterDetails.Count > 0) ? 6 :
                cast.Values.Any(c => c.ReadingVoice is not null) ? 5 : 4,
            Id = id, Edition = edition, Title = title, Author = author, Cover = cover,
            Description = $"An interactive edition of {title}, set in {setting.Place}.", StartScene = opening.Id,
            NarrativeStyle = new NarrativeStyle
            {
                Voice = draft.Voice,
                PickupTemplate = draft.Voice?.PickupTemplate, StoreTemplate = draft.Voice?.StoreTemplate, GiveTemplate = draft.Voice?.GiveTemplate,
                PlaceInTemplate = draft.Voice?.PlaceInTemplate, PlaceOnTemplate = draft.Voice?.PlaceOnTemplate, RetrieveTemplate = draft.Voice?.RetrieveTemplate,
                Perspective = draft.Voice?.NarrativeStance ?? "Follow the current passage and viewpoint", Tense = "Follow the supplied passage",
                Tone = draft.Voice?.Diction ?? "Preserve the diction of the supplied passage.",
                Guidelines = setting.Constraints.Prepend($"Period: {setting.Period}.").ToList()
            },
            IncidentalPolicy = new IncidentalPolicy { ProtectedTerms = setting.ExcludedTerms.Distinct(StringComparer.OrdinalIgnoreCase).ToList() },
            Characters = cast.Values.Select(c => new StoryCharacter
            {
                Id = c.Id, Name = c.Name, Aliases = c.Aliases, PublicDescription = c.PublicDescription,
                ReadingVoice = c.ReadingVoice?.Profile
            }).ToList(),
            Scenes = [opening], EventRules = [.. draft.EventRules, .. conversations, .. goals], PhysicalItems = draft.PhysicalItems, Facts = [..draft.Facts],
            Situations = [..draft.Situations]
        };
        foreach (var response in book.Responses ?? [])
            if (response.DevelopmentPlan is { } development) book.EventRules.AddRange(development.Plans(response));
        var guide = new WorldGuide();
        var mapAnchors = new List<MapScene>();
        var mapEvidence = new Dictionary<string,string>(StringComparer.Ordinal);
        var mapPlaces = new Dictionary<string, MapPlace>(StringComparer.Ordinal);
        var possessions = PossessionAnalysis.Find(draft);
        var tendencies = SpecialistPlay.Index(draft,source);
        var places = draft.Scenes.Select(s => s.Location).Distinct().ToDictionary(s => s, s => SharedPlaceId(s, cast.Values));
        draft = PlacedItemIdentity.Resolve(draft, places);
        var expansions=(draft.ApprovedExpansions ?? []).ToDictionary(a=>(a.Viewpoint,a.Order,a.Choice),a=>a.Approval);
        var treatments=(draft.ApprovedTreatments ?? []).ToLookup(a=>(a.Viewpoint,a.Order));
        var routes = draft.IncludesCompleteSource ? playableIds.Prepend(FullBookCompiler.BaselineId).Concat(draft.Scenes.Select(s => s.Viewpoint)).Distinct(StringComparer.Ordinal) : playableIds;
        var decisions=new PrivateDecisions(draft,book,routes);
        var exchanges=new ExchangeBindings(draft,routes);
        foreach (var role in routes)
        {
            var person = cast[role];
            var route = draft.Scenes.Where(s => s.Viewpoint == role).OrderBy(s => s.Order)
                .Select(s=>FullCastProfiles.AtThisMoment(s,person)).ToArray();
            AddRoute(book, guide, person, route, cast, possessions, places, communication, tendencies, expansions,treatments,decisions,exchanges);
            for (var index = 0; index < route.Length; index++)
            {
                if (route[index].MapPlace is not { Place: { } place } mapped) continue;
                mapPlaces.TryAdd(place.Id, place);
                var sceneId = RouteSceneId(person.Id,index);
                mapAnchors.Add(new(sceneId, place.Id));
                mapEvidence.Add(sceneId,mapped.Evidence.Quote);
            }
        }
        if (draft.IncludesCompleteSource)
        {
            FullBookCompiler.ConnectViewpoints(book);
            SourceInterventions.BindPersonas(book,draft,source);
        }
        ConnectEncounters(book, draft);
        BindThreads(book, draft);
        TransferPreparation.SeedHandoffs(book, draft, source);
        EditionContinuity.Bind(book,draft);
        SourceLocationClaims.Bind(book,source,draft);
        SituationPreparation.BindClaims(book,draft,source);
        SourceSituationTimeline.Bind(book,draft,source);
        ReplyScenes.Bind(book, draft, source, communication);
        BindHistories(book, draft, mapAnchors);
        AmbitionReview.Compile(book,draft);
        foreach (var scene in book.Scenes)
        {
            if (perspectives.TryGetValue(scene.Id,out var observations))
                scene.Perspectives.AddRange(observations.Where(p => p.ExperienceKey == null || OutlookHistory.CanLink(scene,p)));
            if (memories.TryGetValue(scene.Id,out var memory))
            {
                scene.LiteraryCues.AddRange(memory.Cues);
                scene.LiteraryLinks.AddRange(memory.Links);
            }
            if (scene.SourceEntryOffset is not null || scene.Interventions.Count != 0)
                scene.CharacterDetails = null;
        }
        if (mapAnchors.Count>0)
        {
            var sites=book.Scenes.ToDictionary(s=>s.Id,StringComparer.Ordinal);
            mapAnchors.RemoveAll(a=>sites[a.SceneId].Ending);
            for (int i=0;i<mapAnchors.Count;i++)
            {
                var anchor=mapAnchors[i];
                var scene=sites[anchor.SceneId];
                // A reviewed alternate has its own wording. Delay its marker
                // until the alternate passage itself has been read.
                var quote=mapEvidence.GetValueOrDefault(anchor.SceneId);
                if (quote==null || !scene.Passage.Contains(quote,StringComparison.Ordinal))
                    quote=scene.Passage;
                mapAnchors[i]=MapScene.Cited(scene,anchor.PlaceId,quote);
            }
        }
        var geography = mapAnchors.Count == 0 ? null : new StoryGeography
        {
            Version = 3, Credit = ManuscriptGeography.Credit, Places = mapPlaces.Values.ToArray(), Scenes = mapAnchors
        };
        return (book, guide, geography);
    }

    internal static string RouteSceneId(string viewpoint, int index) => $"role.{viewpoint}.{index + 1}";
    internal static string RouteChoiceId(string sceneId, int number) => $"{sceneId}.choice.{number}";
    internal static string CallbackId(string choiceId) => choiceId + ".recall";

    private static void ConnectEncounters(BookEdition book, StudioDraft draft)
    {
        var playable = book.Scenes.ToDictionary(s => s.Id);
        var moments = draft.Scenes.GroupBy(s => s.Viewpoint).SelectMany(route => route.OrderBy(s => s.Order)
            .Select((s, i) => (Episode: s, Scene: playable.GetValueOrDefault(RouteSceneId(s.Viewpoint, i)))))
            .Where(item => item.Episode.EncounterId is not null && item.Scene is not null)
            .GroupBy(item => (item.Episode.Chapter, item.Episode.EncounterId));
        foreach (var moment in moments)
        foreach (var (episode, scene) in moment)
        foreach (var (other, target) in moment.Where(m => m.Episode.Viewpoint != episode.Viewpoint))
        {
            if (!episode.Present.Contains(other.Viewpoint) || !other.Present.Contains(episode.Viewpoint) ||
                scene!.PlaceId is null || target!.PlaceId != scene.PlaceId ||
                !episode.Evidence.Select(e => e.ParagraphId).Intersect(other.Evidence.Select(e => e.ParagraphId)).Any())
                throw new InvalidDataException($"Encounter '{episode.EncounterId}' needs a shared place, source passage and present participants.");
            scene.Actions.Add(new StoryAction { Id = $"switch-role-{target.Id}", To = target.Id,
                Add = book.Facts.Where(f => f.Id.StartsWith(target.Id + ".mind.",StringComparison.Ordinal)).Select(f => f.Id).ToList(),
                Remove = book.Facts.Where(f => f.Id.StartsWith(scene.Id + ".mind.",StringComparison.Ordinal)).Select(f => f.Id).ToList(),
                Label = $"Follow {target.ViewpointName} here", Passage = $"The viewpoint shifts to {target.ViewpointName}." });
        }
    }

    internal static StoryAction OpeningChoice(string role, string name, Scenario start, int minutes = 0) => new()
    {
        Id = "follow-" + role,
        Label = role == FullBookCompiler.BaselineId ? "Read the complete book" : $"Follow {name}",
        To = start.Scene,
        Add = [.. start.InitialFacts],
        Minutes = minutes,
        Passage = role == FullBookCompiler.BaselineId ? "The book opens." : name + "’s story begins."
    };

    private static void AddRoute(BookEdition book, WorldGuide guide, CastProfile person, AdaptedScene[] route, IReadOnlyDictionary<string, CastProfile> cast,
        IReadOnlyDictionary<(string Role, int Order), List<CitedPossession>> possessions, IReadOnlyDictionary<string,string?> places,
        CommunicationTimeline? communication, ILookup<(string Viewpoint,int Order),SpecialistFinding>? tendencies,
        IReadOnlyDictionary<(string,int,int?),ExplicitExpansion> expansions,ILookup<(string,int),ApprovedTreatment> treatments,
        PrivateDecisions decisions,ExchangeBindings exchanges)
    {
        var prefix = $"role.{person.Id}.";
        string SceneId(int index) => RouteSceneId(person.Id, index);
        string[] Mind(int index) => route[index].Traits.Select((_, i) => $"{SceneId(index)}.mind.{i + 1}").ToArray();
        var initial = Mind(0);
        var start = new Scenario { Id = "as-" + person.Id, Title = person.Id == FullBookCompiler.BaselineId ? "Read the complete book" : $"Play as {person.Name}", Scene = SceneId(0), InitialFacts = [.. initial] };
        book.Scenarios.Add(start);
        book.Scenes[0].Actions.Add(OpeningChoice(person.Id, person.Name, start));
        var callbacks = route.ToDictionary(episode => episode.Order,
            _ => new List<(string Key, StoryAction Response, CitedEnding? Ending)>());
        var alternateEndings = new List<Scene>();
        var ending = prefix + "ending";
        for (var index = 0; index < route.Length; index++)
        {
            var episode = route[index];
            var sceneId = SceneId(index);
            var currentMind = Mind(index);
            var final = index + 1 == route.Length;
            var localCommunication = communication?.At(episode);
            var scene = new Scene
            {
                Id = sceneId, Title = episode.Title, Location = episode.Location, Chapter = episode.Chapter,
                ContentNotice = episode.ContentNotice,
                Interior = decisions.At(sceneId),
                Exchanges = exchanges.In(sceneId),
                Expansion = expansions.GetValueOrDefault((person.Id,episode.Order,null)),
                Treatments = TreatmentReview.Publish(route,treatments[(person.Id,episode.Order)]),
                Direction = episode.Direction?.Publish(episode,route,index),
                PlaceId = episode.PlaceId ?? places[episode.Location],
                Surfaces = episode.Surfaces,
                Containers = episode.Containers,
                StorageLimits = episode.StorageLimits,
                SituationChanges = person.Id == FullBookCompiler.BaselineId && episode.SituationEvidence is { Count: > 0 } observed
                    ? episode.SituationChanges!.Where(change => !observed.Any(e =>
                        SituationPreparation.Id(person.Id,e.Key) == change.SituationId)).ToList()
                    : episode.SituationChanges ?? [],
                InitialPlacements = episode.Details.Where(d=>d.InitialSurface!=null).Select(d =>
                {
                    var site = episode.PlaceId ?? places[episode.Location] ?? sceneId;
                    var key = d.PlacedItemId ?? PlacedItemIdentity.FromName(site,d.Name);
                    return new InitialPlacement(key,d.Name,d.InitialSurface!);
                }).ToList(),
                Possessions = episode.Possessions.Concat(possessions.GetValueOrDefault((episode.Viewpoint,episode.Order)) ?? [])
                    .Take(32).Select(p => new ScenePossession(p.Id, p.Name, p.HolderId)).ToList(),
                Ambience = episode.Ambience ?? SoundDirector.SourceAmbience(episode.Passage, episode.Location),
                PassageSounds = episode.PassageSounds is { Count: > 0 } ? episode.PassageSounds : null,
                Media = episode.Media,
                ViewpointId = person.Id, ViewpointName = person.Name, ViewpointTraits = episode.Traits,
                Passage = episode.Passage, AllowIncidentalItems = person.Id != FullBookCompiler.BaselineId,
                AllowInferredPersonalStorage = episode.WorldPrepared && person.Id != FullBookCompiler.BaselineId &&
                    episode.Capabilities?.Profile.CanUseStorage != false,
                Capabilities = episode.Capabilities?.Profile,
                World = episode.World?.Publish(episode,sceneId),
                ItemUses = episode.ItemUses is { Count: > 0 } uses ? uses.Select(c => c.Use).ToArray() : null,
                Speech = StudioSpeech.Bind(episode, episode.Passage, cast),
                Communication = localCommunication,
                CharacterDetails = CastObservations.Disclosed(episode,cast),
                ResponsePolicies = SpecialistPlay.Policies(episode,cast,tendencies),
                People = episode.Present.Where(p => p != person.Id).Select(p =>
                    ParticipantAnalysis.Compile(episode, person, cast[p], localCommunication?.GetValueOrDefault(p))).ToList(),
                IncidentalItems = episode.Details.Where(d => d.Kind == "prop").Select(d => d.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToList()
            };
            if (episode.World != null) book.EventRules.AddRange(episode.World.Events(episode,sceneId));
            SituationPreparation.BindRoutines(book,episode,sceneId);
            foreach (var claim in episode.LocationClaims)
            {
                var span = scene.Passage.IndexOf(claim.Evidence.Quote,StringComparison.Ordinal);
                if (scene.PlaceId is null || span < 0 || span != scene.Passage.LastIndexOf(claim.Evidence.Quote,StringComparison.Ordinal))
                    throw new InvalidDataException($"'{scene.Id}' needs a unique cited location claim at a shared place.");
                scene.LocationClaims.Add(new(claim.ItemId,scene.PlaceId,claim.Surface,claim.Evidence.ParagraphId,span,
                    claim.Evidence.Quote,claim.Alternative));
            }
            for (var n = 0; n < currentMind.Length; n++)
                book.Facts.Add(PrivateFact(currentMind[n], "psychology", episode.Traits[n], person.Id));
            if (episode.Exploration is { } exploration) scene.Actions.AddRange(exploration.Bind(sceneId, person.Id, book.Facts));
            if (episode.AdditionalExploration is {} added)
                scene.Actions.AddRange(added.Bind(sceneId+".review",person.Id,book.Facts));
            for (var n = 0; n < episode.Choices.Count; n++)
            {
                var choice = episode.Choices[n];
                var targetIndex = choice.TargetOrder is int target ? Array.FindIndex(route,s => s.Order == target) : index + 1;
                var stays = choice.OptionalInteraction || choice.Local;
                if (choice.TargetOrder is not null && (stays || targetIndex <= index))
                    throw new InvalidDataException($"'{choice.Label}' needs a later destination on its route.");
                var key = RouteChoiceId(sceneId, n + 1);
                var add = stays ? new List<string>() :
                    targetIndex == route.Length ? [] : new List<string>(Mind(targetIndex));
                var forbids = new List<string>(choice.Forbids);
                if (choice.OptionalInteraction)
                {
                    var completed = key + ".completed";
                    book.Facts.Add(new FactDefinition { Id = completed, Kind = "event", Label = choice.Label, KnownTo = [person.Id] });
                    add.Add(completed);
                    forbids.Add(completed);
                }
                if (!string.IsNullOrWhiteSpace(choice.Knowledge))
                {
                    book.Facts.Add(PrivateFact(key + ".knowledge", "knowledge", choice.Knowledge, person.Id));
                    add.Add(key + ".knowledge");
                }
                if (!string.IsNullOrWhiteSpace(choice.RelationshipTo))
                {
                    book.Facts.Add(new FactDefinition { Id = key + ".relationship", Kind = "relationship", ReaderVisible = true,
                        Label = choice.RelationshipState!, Relationship = new(person.Id, choice.RelationshipTo, "stance") });
                    add.Add(key + ".relationship");
                }
                if (!string.IsNullOrWhiteSpace(choice.CallbackLabel))
                {
                    var owed = key + ".consequence";
                    book.Facts.Add(choice.ChoiceEvidence != null && !choice.Quiet
                        ? DecisionReceipt(owed,person.Id)
                        : new FactDefinition { Id = owed, Kind = "event", Label = "Earlier choice", ReaderVisible = false });
                    add.Add(owed);
                    var targetOrder = choice.CallbackTarget?.Order ?? route[index+1].Order;
                    var response = new StoryAction { Id = CallbackId(key), Label = choice.CallbackLabel, Passage = choice.CallbackOutcome,
                        Requires = [owed], Remove = [owed], Handoff = choice.CallbackHandoff?.ForAction() };
                    callbacks[targetOrder].Add((key, response, choice.AlternateEnding));
                }
                var phrases=ReaderPhrase.Bind(episode,choice);
                if (choice.Participation is {Kind:"withdrawn",ByPartner:false} stop &&
                    episode.Choices.FirstOrDefault(c=>c.Participation?.Scope==stop.Scope &&
                        c.Participation?.Roles!=null)?.Participation?.Roles is { } roles &&
                    !phrases.Prepend(choice.Label).Any(s=>StoryEngine.MatchText(s)==StoryEngine.MatchText(roles.StopSignal)))
                    phrases.Add(roles.StopSignal);
                scene.Actions.Add(new StoryAction
                {
                    Id = key, Label = choice.Label, Passage = choice.Outcome, Add = add, Forbids = forbids, Requires = [..choice.Requires],
                    Aliases = phrases,
                    Remove = final || stays ? [] : [.. currentMind],
                    Hearing = choice.Hearing,
                    Speech = choice.Hearing?.Bind(choice.Outcome) ?? StudioSpeech.Bind(episode, choice.Outcome, cast),
                    WitnessSummary = choice.Hearing!=null ? choice.Hearing.Sight : decisions.Signal(key) ?? (scene.People.Any(p => p.ObservesActions || p.HearsSpeech) ?
                        ParticipantAnalysis.PublicAction(choice.Label) : null),
                    Audible = choice.Hearing==null ? ParticipantAnalysis.IsAudible(choice.Label) : choice.Hearing.Lines.Count>0,
                    Exchange = choice.Exchange,
                    Held = choice.Held,
                    Object = choice.Object,
                    Minutes = choice.Minutes,
                    Timing = choice.Timing,
                    Forecast = choice.Forecast,
                    Episode = choice.Episode,
                    Motives = choice.Motives,
                    Message = choice.Message,
                    MessageRequires = choice.MessageRequires,
                    Carrier = choice.Carrier,
                    Team = choice.Team,
                    TeamRequires = choice.TeamRequires,
                    Participation = choice.Participation,
                    AfterInterior = decisions.Act(key),
                    AfterExpectation = decisions.Condition(key),
                    AfterAttention = decisions.Focus(key),
                    AfterAdaptation = decisions.Assessment(key),
                    ExchangeRequires = exchanges.For(key),
                    CapabilityRule = exchanges.Constraint(key),
                    AfterReaction = decisions.Observe(key),
                    Expansion = expansions.GetValueOrDefault((person.Id,episode.Order,n+1)),
                    ParticipationRequires = choice.ParticipationRequires,
                    KnowledgeRequires = choice.KnowledgeRequires,
                    Inspection = choice.Inspection,
                    Method = choice.Method,
                    Discretion = choice.Discretion,
                    Document = choice.Document,
                    DisclosureRequires = choice.DisclosureRequires,
                    Topic = choice.Topic,
                    Quiet = choice.Quiet,
                    ArcChanges = choice.ArcChanges,
                    ArcRequires = choice.ArcRequires,
                    SituationChanges = choice.SituationChanges ?? [],
                    SituationRequires = choice.SituationRequires ?? [],
                    Account = choice.Account,
                    BeliefRequires = choice.BeliefRequires,
                    Handoff = choice.Handoff?.ForAction(),
                    EmotionalEffect = choice.EmotionalReaction?.Effect,
                    To = stays ? null : targetIndex == route.Length ? ending : SceneId(targetIndex)
                });
            }
            var due = callbacks[episode.Order];
            scene.Actions.InsertRange(0, due.Select(c => c.Response));
            foreach (var (key, response, alternative) in due)
                if (alternative != null) alternateEndings.Add(BindEnding(book, scene, key, response, alternative));
            book.Scenes.Add(scene);
            for (var n = 0; n < episode.Details.Count; n++)
            {
                var detail = episode.Details[n];
                var origin = detail.Basis switch
                {
                    "inferred" => "Adaptation inference",
                    "invented" => "Invented enrichment",
                    _ => "Source"
                };
                var physicalId = scene.InitialPlacements.Find(p => p.Name.Equals(detail.Name,StringComparison.OrdinalIgnoreCase))?.Id;
                if (episode.WorldPrepared && physicalId is null)
                    physicalId = scene.Possessions.Find(p => p.Name.Equals(detail.Name,StringComparison.OrdinalIgnoreCase))?.Id;
                guide.Entries.Add(new WorldEntry
                {
                    Id = $"{sceneId}.detail.{n + 1}", Name = detail.Name, Kind = detail.Kind,
                    Status = "established", Chapters = [scene.Chapter], PublicFrom = scene.Chapter,
                    Tags = [$"scene:{scene.Id}"], Description = detail.Description, PhysicalItemId=physicalId,
                    InspectAs = physicalId is null ? detail.Name : null, Repeatable = true,
                    Source = $"{origin}, {string.Join(", ", detail.Evidence.Select(e => e.ParagraphId).Distinct())}."
                });
            }
        }
        book.Scenes.Add(new Scene { Id = ending, Title = "The end", Location = route[^1].Location, Chapter = route[^1].Chapter,
            ViewpointId = person.Id, ViewpointName = person.Name, Ending = true, Passage = "The end." });
        book.Scenes.AddRange(alternateEndings);
    }

    // Taking the callback unlocks a decision, leaving the ordinary way
    // forward intact until the reader explicitly chooses this outcome.
    private static Scene BindEnding(BookEdition book, Scene scene, string key, StoryAction response, CitedEnding ending)
    {
        var permission = key + ".permission";
        book.Facts.Add(DecisionReceipt(permission,scene.ViewpointId));
        response.Add.Add(permission);
        var destination = key + ".ending";
        scene.Actions.Add(new StoryAction
        {
            Id = key + ".finish", Label = ending.Label, Passage = ending.Outcome,
            Requires = [permission], Remove = [permission], To = destination
        });
        return new Scene
        {
            Id = destination, ViewpointId = scene.ViewpointId, ViewpointName = scene.ViewpointName, Ending = true,
            Location = scene.Location, Chapter = scene.Chapter, Title = ending.Title, Passage = ending.Passage
        };
    }

    // A cited callback consumes a single-use decision. Its two recorded
    // choices can be linked without turning the condition into story knowledge.
    private static FactDefinition DecisionReceipt(string id,string owner) =>
        new() { Id=id, Kind="decision", Label="Earlier decision", KnownTo=[owner], ReaderVisible=false };

    private static FactDefinition PrivateFact(string id, string kind, string label, string owner) =>
        new() { Id = id, Kind = kind, Label = label, ReaderVisible = true, KnownTo = [owner] };

    // The setting field already identifies a place. Its name alone cannot
    // link two scenes unless one unambiguous owner is named in the edition.
    private static string? SharedPlaceId(string location, IEnumerable<CastProfile> cast)
    {
        var specific = System.Text.RegularExpressions.Regex.Match(location,
            @"^(?<owner>[^\r\n]{1,80}?)[’']s +[\p{L}\p{N}][\p{L}\p{M}\p{N}’' -]{0,59}$");
        if (!specific.Success) return null;
        var owner = specific.Groups["owner"].Value;
        if (cast.Count(c => c.Name.Equals(owner, StringComparison.OrdinalIgnoreCase)) != 1) return null;
        var normalized = StudioSource.Key(location);
        var bytes = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(normalized));
        return "place-" + Convert.ToHexStringLower(bytes.AsSpan(0, 12));
    }

    private static string WriteCover(string assets, string? coverPath)
    {
        if (coverPath is null)
        {
            using var image = typeof(EditionCompiler).Assembly.GetManifestResourceStream("Numa.BookStudio.EditionCover")
                ?? throw new InvalidDataException("The default edition cover is missing.");
            using var output = File.Create(Path.Combine(assets, "cover.png"));
            image.CopyTo(output);
            return "cover.png";
        }
        var extension = Path.GetExtension(coverPath).ToLowerInvariant();
        if (extension is not (".png" or ".jpg" or ".jpeg" or ".webp")) throw new InvalidDataException("Choose a PNG, JPEG or WebP cover.");
        var name = "cover" + extension;
        File.Copy(coverPath, Path.Combine(assets, name));
        return name;
    }

    private static void WriteJson<T>(string directory, string name, T value) =>
        File.WriteAllText(Path.Combine(directory, name), JsonSerializer.Serialize(value, PackageJson));
}
