using Microsoft.Extensions.Configuration;
using Numa.Web.Services;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace Numa.Checks;

internal static class Program
{
    internal const string GoldRushEdition = "2.5.9";
    private const string GateSetting = "NUMA_TEST_GOLD_RUSH_2_5_9";
    private static readonly SortedSet<string> SkippedGateCases = new(StringComparer.Ordinal);

    // The historic gate route is optional. A supplied package must really be
    // that edition. Never substitute a current book with different action IDs.
    private static readonly Lazy<string?> GateFolder = new(() =>
    {
        if (Environment.GetEnvironmentVariable(GateSetting) is not { Length: > 0 } path) return null;
        var folder = Path.GetFullPath(path);
        using var source = File.OpenRead(Path.Combine(folder, "book.json"));
        using var document = JsonDocument.Parse(source);
        if (document.RootElement.GetProperty("id").GetString() != "gold-rush" ||
            document.RootElement.GetProperty("edition").GetString() != GoldRushEdition)
            throw new InvalidDataException($"{GateSetting} must point to a Nika {GoldRushEdition} package.");
        return folder;
    });

    internal static bool IncludeGateChecks(string? cases = null, [CallerFilePath] string file = "")
    {
        if (GateFolder.Value != null) return true;
        SkippedGateCases.Add(cases ?? Path.GetFileNameWithoutExtension(file));
        return false;
    }

    private static async Task ReaderPlanningAsync()
    {
        await BelongingsQuestionChecks.RunAsync();
        await PossessionBrowserChecks.RunAsync();
        await WaitPreviewChecks.RunAsync();
        await JourneyOptionsChecks.RunAsync();
    }

    private static async Task ReaderContinuityAsync()
    {
        EncounterMemoryChecks.Run();
        await ConversationRecallChecks.RunAsync();
        await CommitmentQuestionChecks.RunAsync();
        await CommitmentBrowserChecks.RunAsync();
        await PeopleBrowserChecks.RunAsync();
        await RelationshipHistoryChecks.RunAsync();
        await RelationshipReviewChecks.RunAsync();
        await SharedDialogueChecks.RunAsync();
        await RecapFollowUpChecks.RunAsync();
    }

    private static async Task ReaderInteractionsAsync()
    {
        await SpokenClockChecks.RunAsync();
        await RelativeChoiceChecks.RunAsync();
        await ContactBrowserChecks.RunAsync();
        await MailBrowserChecks.RunAsync();
    }

    private static async Task ReaderDiscoveryAsync()
    {
        await ShelfFindingChecks.RunAsync();
        await OpeningDiscoveryChecks.RunAsync();
        await SharedSetupChecks.RunAsync();
        await SharedHistoryChecks.RunAsync();
        await CatalogueDiscoveryChecks.RunAsync();
        await JourneyDiscoveryChecks.RunAsync();
        await DiscoveryFilterChecks.RunAsync();
        await SharedMessageChecks.RunAsync();
    }

    private static async Task StudioRoutesAsync()
    {
        await StudioPickerChecks.RunAsync();
        await StudioRouteChecks.RunAsync();
        await StudioComparisonChecks.RunAsync();
        await StudioPlaytestChecks.RunAsync();
    }

    private static async Task StudioReviewAsync()
    {
        await WholeBookDisplayChecks.RunAsync();
        await StudioSourceChecks.RunAsync();
        await StudioCastFilterChecks.RunAsync();
        await StudioParticipationChecks.RunAsync();
        await StudioRecordingChecks.RunAsync();
        await StudioVirtualReaderChecks.RunAsync();
        await StudioRoutesAsync();
    }

    private static async Task CheckIntelligenceAsync()
    {
        await ExperienceChecks.RunAsync();
        await MeaningAttentionChecks.RunAsync();
        await ScheduleChecks.RunAsync();
        await InitiativeChecks.RunAsync();
        await BehaviourMotiveChecks.RunAsync();
        await AnswerEvidenceChecks.RunAsync();
        await Dialogue19Checks.RunAsync();
        await Belief19Checks.RunAsync();
        await Planning19Checks.RunAsync();
        await WatchChecks.RunAsync();
        await Reasoning20Checks.RunAsync();
        await Activity20Checks.RunAsync();
        await Mail20Checks.RunAsync();
        await Inspection20Checks.RunAsync();
        await Claim21Checks.RunAsync();
        await Planning21Checks.RunAsync();
        await Dialogue21Checks.RunAsync();
        Connected21Checks.Run();
        await Format22Async();
        await Format23Async();
        await CharacterResponsesAsync();
        await AutonomousWorldAsync();
        await EpisodeChecks.RunAsync();
        await LearningStrategyChecks.RunAsync();
        await EvidenceChecks.RunAsync();
        await CarrierTeamChecks.RunAsync();
        await HistoryDiscoveryChecks.RunAsync();
        await OpportunityChecks.RunAsync();
        await FunctionRecallChecks.RunAsync();
        await MindDialogueChecks.RunAsync();
        StrategyChecks.Run();
        await InterruptibleChecks.Run();
    }

    private static async Task RequestClarityAsync()
    {
        await FrenchReferenceChecks.RunAsync();
        await InventoryClarificationChecks.RunAsync();
        await RequestPrecisionChecks.RunAsync();
        await MenuReferenceChecks.RunAsync();
    }

    private static async Task ReaderDecisionsAsync()
    {
        await ActionBrowserChecks.RunAsync();
        await DeliberationChecks.RunAsync();
        await ConsequenceChainsAsync();
        await PathComparisonChecks.RunAsync();
    }

    private static async Task ConsequenceChainsAsync()
    {
        await DecisionJournalChecks.RunAsync();
        await DecisionTraceChecks.RunAsync();
        await DecisionComparisonChecks.RunAsync();
        await ConsequencePanelChecks.RunAsync();
        await DecisionGateChecks.RunAsync();
        await DecisionEventChecks.RunAsync();
    }

    private static async Task ReaderRecallAsync()
    {
        await AccountRecallChecks.RunAsync();
        await MailFollowUpChecks.RunAsync();
        await ReadingSearchChecks.RunAsync();
        await DiscoveryHistoryChecks.RunAsync();
    }

    private static async Task AutonomousWorldAsync()
    {
        AccountabilityChecks.Run();
        AutonomousHandoffChecks.Run();
        EventAdvanceChecks.Run();
        await SharedAutonomyChecks.RunAsync();
        await RequestCaptureChecks.RunAsync();
    }

    private static async Task CharacterResponsesAsync()
    {
        await CastIdentityChecks.RunAsync();
        await CharacterResponseChecks.RunAsync();
        await ResponseApprovalChecks.RunAsync();
        await RelationshipDevelopmentChecks.RunAsync();
        await RelationshipDevelopmentChecks.MotiveDevelopmentAsync();
        await ParticipationChecks.RolesAsync();
        await MatchedHistoryChecks.RunAsync();
    }

    private static async Task Format22Async()
    {
        PassageReasoningChecks.Run();
        await Cross22Checks.RunAsync();
        await Dialogue22Checks.RunAsync();
        await Planning22Checks.RunAsync();
        await Reasoning22Checks.RunAsync();
    }

    private static async Task Format23Async()
    {
        Alternatives23Checks.Run();
        await Planning23Checks.RunAsync();
        await Dialogue23Checks.RunAsync();
        await Reasoning23Checks.RunAsync();
    }

    private static async Task<int> Main(string[] args)
    {
        try
        {
            if (args is ["--review-additive", var priorFolder, var sourcePath, var revisionFolder, var baselineAudio, var receipt])
            {
                await AdditiveEdition.RunAsync(priorFolder, sourcePath, revisionFolder, true, baselineAudio, receipt);
                return 0;
            }
            if (args is ["--prepare-additive" or "--verify-additive", var priorRevision, var sourceFile, var nextRevision])
            {
                await AdditiveEdition.RunAsync(priorRevision, sourceFile, nextRevision, args[0] == "--verify-additive");
                return 0;
            }
            if (args is ["--choice-forks", ..])
                return await ChoiceForkChecks.RunAsync(args);
            if (args is ["--gold-rush-reader-media", var mediaBookFolder, var mediaGuidePath])
            {
                await ReaderMediaGuideChecks.RunAsync(mediaBookFolder,mediaGuidePath);
                return 0;
            }
            if (args is ["--profile-journeys" or "--profile-encounters", var journeyTitle, var journeyPath])
            {
                await ProfileRuntimeChecks.RunAsync(journeyTitle, journeyPath, args[0] == "--profile-journeys");
                return 0;
            }
            if (args is ["--profile-prose-trial", var profileModel])
            {
                await ProfileProseTrial.RunAsync(profileModel);
                return 0;
            }
            if (args is ["--profile-conduct", var conductTitle])
            {
                var published = new BookCatalog(LatestBookPath(conductTitle)).Current(conductTitle);
                var settings = new ConfigurationBuilder().AddEnvironmentVariables().Build();
                using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(3));
                await ProfileConductTrials.RunAsync(published, settings, deadline.Token);
                return 0;
            }
            if (args is ["--profile-blind-voices", var blindPath])
            {
                await ProfileCalibration.BlindVoicesAsync(blindPath);
                return 0;
            }
            if (args is ["--profile-influence", var influencePath])
            {
                await ProfileInfluenceAudit.RunAsync(influencePath);
                return 0;
            }
            if (args is ["--psychology"])
            {
                ProfileDominationChecks.Run();
                await ArrivalDialogueChecks.RunAsync();
                ProfileKnowledgeChecks.Run();
                ProfilePersistenceChecks.Run();
                ProfileCoherenceChecks.Run();
                ProfileStrategyChecks.Run();
                ProfileInnerLifeChecks.Run();
                ProfileSocialContextChecks.Run();
                ProfileResilienceChecks.Run();
                ProfileCalibration.SelfTest();
                ProfileRelationshipChecks.Run();
                ProfileInitiativeChecks.Run();
                await ProfileVoiceChecks.RunAsync();
                ProfileDictionChecks.Run();
                ProfileAdaptationChecks.Run();
                await BehaviorBaselineChecks.RunAsync();
                TurningPointChecks.Run();
                await ProfilePsychologyChecks.RunAsync();
                return 0;
            }
            if (args is ["--local-model-routing"] or ["--local-model-routing", "--live"])
            {
                await WriterContextChecks.RunAsync();
                await LocalModelRoutingChecks.RunAsync(args.Length == 2);
                Console.WriteLine("Local task routing and viewpoint checks passed.");
                return 0;
            }
            if (args is ["--character-profiles"])
            {
                ProfileTimelineChecks.Run();
                ProfileEvolutionChecks.Run();
                await ProfileMemoryChecks.RunAsync();
                ProfileKnowledgeChecks.Run();
                ProfileDominationChecks.Run();
                await ProfileReviewChecks.RunAsync();
                await ArrivalDialogueChecks.RunAsync();
                ProfilePersistenceChecks.Run();
                ProfileCoherenceChecks.Run();
                ProfileStrategyChecks.Run();
                ProfileInnerLifeChecks.Run();
                ProfileSocialContextChecks.Run();
                ProfileResilienceChecks.Run();
                ProfileCalibration.SelfTest();
                ProfileRelationshipChecks.Run();
                ProfileInitiativeChecks.Run();
                await ProfileVoiceChecks.RunAsync();
                ProfileDictionChecks.Run();
                ProfileAdaptationChecks.Run();
                await BehaviorBaselineChecks.RunAsync();
                TurningPointChecks.Run();
                await ProfilePsychologyChecks.RunAsync();
                await ExchangeReaderChecks.RunAsync();
                await ConductReaderChecks.RunAsync();
                ConductEvidenceChecks.Run();
                await ConductDecisionChecks.RunAsync();
                await EncounterCoverageChecks.RunAsync();
                await ContinuationChecks.RegisteredAsync();
                ProfileChoiceChecks.Run();
                await ProfileExpressionChecks.RunAsync();
                await DialogueWritingChecks.RunAsync();
                await ProfileAnalysisChecks.RunAsync();
                InstallationProfileChecks.Run();
                ProfileConductChecks.Run();
                await LinkedProfileAuthorChecks.RunAsync();
                await ProfileEstimateChecks.RunAsync();
                foreach (var id in new[] { "gold-rush", "war-and-peace" })
                {
                    var profileDirectory = LatestBookPath(id);
                    var profileCatalog = new BookCatalog(profileDirectory);
                    await ProfileAnalysisChecks.PublishedAsync(profileCatalog.Current(id).Book, profileDirectory,
                        profileCatalog.Current(id).Metadata.CharacterProfiles);
                    if (id == "gold-rush") await CharacterProfileChecks.RunAsync(profileCatalog, profileDirectory);
                }
                return 0;
            }
            if (args is ["--chapter-jump"] or ["--chapter-jump", "--all"])
            {
                ChapterReplayChecks.Run();
                await ChapterJumpChecks.RunAsync();
                foreach (var id in new[] { "gold-rush", "war-and-peace" })
                    await ChapterJumpChecks.EditionAsync(new BookCatalog(LatestBookPath(id)), id, args.Length == 2);
                return 0;
            }
            if (args is ["--lighting"])
            {
                await ManuscriptLightingChecks.RunAsync();
                await ReadingLightingChecks.RunAsync();
                await WeatherOutlookChecks.RunAsync();
                return 0;
            }
            if (args is ["--generation"] or ["--generation", "--postgres"])
            {
                await DynamicProseChecks.Run();
                await ReadingGenerationChecks.RunAsync();
                if (args.Length == 2)
                {
                    var connection = NumaLocalConnection.Resolve(new ConfigurationBuilder().AddEnvironmentVariables().Build(),
                        Environment.CurrentDirectory);
                    await using var database = new PostgresReadingStore(connection);
                    if (!database.SupportsTestPayments)
                        throw new InvalidOperationException("Run the credit rehearsal on a Numa test database.");
                    await AiCreditChecks.RunAsync(database, connection);
                }
                return 0;
            }
            if (args is ["--reader-intentions"] or ["--transition-writing"] or ["--language-and-writing"])
            {
                var failures = 0;
                async Task CheckGroup(Func<Task> run)
                {
                    try { await run(); }
                    catch (Exception ex) { Console.Error.WriteLine(ex); failures++; }
                }
                if (args[0] != "--transition-writing")
                {
                    if (args[0] == "--language-and-writing") await CheckGroup(CharacterConsistencyChecks.RunAsync);
                    await CheckGroup(ActionGuidanceChecks.RunAsync);
                    await CheckGroup(InputModeChecks.RunAsync);
                    await CheckGroup(MarkerInputChecks.RunAsync);
                    await CheckGroup(RequestCaptureChecks.RunAsync);
                    await CheckGroup(StepRevalidationChecks.RunAsync);
                    await CheckGroup(ExtendedIntentChecks.RunAsync);
                    await CheckGroup(ReaderIntentionChecks.RunAsync);
                    await CheckGroup(IntentMatchChecks.RunAsync);
                    await CheckGroup(BroaderIntentChecks.RunAsync);
                    await CheckGroup(() => SequenceAndVolumeChecks.RunAsync());
                    await CheckGroup(() => UnseenIntentChecks.RunAsync());
                }
                if (args[0] != "--reader-intentions")
                {
                    await CheckGroup(TransitionVoiceChecks.RunAsync);
                    await CheckGroup(NarrativeRecoveryChecks.RunAsync);
                    await CheckGroup(WritingQualityChecks.RunAsync);
                    await CheckGroup(SideSceneSafetyChecks.RunAsync);
                    await CheckGroup(VoiceAnalysisChecks.RunAsync);
                }
                return failures == 0 ? 0 : 1;
            }
            if (args is ["--unseen-intents"] or ["--unseen-intents", "--details"])
            {
                await UnseenIntentChecks.RunAsync(details: args.Length == 2);
                return 0;
            }
            if (args is ["--autonomous-world"])
            {
                await AutonomousWorldAsync();
                await GoldRushHandoffChecks.RunAsync();
                await GeographyChecks.RunAsync();
                return 0;
            }
            if (args is ["--editorial-review"])
            {
                await ImportQualityChecks.RunAsync();
                await BookChoiceChecks.RunAsync();
                ShelfComparisonChecks.Run();
                await PublicationReadinessChecks.RunAsync();
                return 0;
            }
            if (args is ["--import-rehearsal"])
            {
                await BookChoiceChecks.RunAsync();
                await ImportRehearsalChecks.RunAsync();
                return 0;
            }
            if (args is ["--journal-browser"])
            {
                await JournalBrowserChecks.RunAsync();
                return 0;
            }
            if (args is ["--saved-passages"])
            {
                var editions = new BookCatalog(FindBooks());
                JournalNavigationChecks.Run();
                await BookmarkChecks.RunAsync(editions);
                await PassageResultsChecks.RunAsync(editions);
                await ReadingSearchChecks.RunAsync();
                await ReadingSearchChecks.LongReading(new BookCatalog(LatestBookPath("war-and-peace")));
                await SharedHistoryChecks.RunAsync();
                SharedReadingChecks.Run(editions);
                await TurnReplayChecks.RecoveryAsync(editions);
                await ReadingContextChecks.RunAsync();
                return 0;
            }
            if (args is ["--reading-recovery"])
            {
                var editions = new BookCatalog(FindBooks());
                await SharedReadingChecks.CheckPickerAsync(editions);
                SharedReadingChecks.Run(editions);
                await ReadingRecoveryChecks.RunAsync();
                await TurnReplayChecks.RecoveryAsync(editions);
                if (IncludeGateChecks(nameof(TurnReplayChecks)))
                    await TurnReplayChecks.RunAsync(HistoricalGoldRush(FindBooks()));
                return 0;
            }
            if (args is ["--treatment-trial",var literaryWriter,var literaryReviewer])
            {
                await EditorialTrial.TreatmentsAsync(literaryWriter,literaryReviewer);
                return 0;
            }
            if (args is ["--literary-treatments"])
            {
                await ParticipationChecks.TreatmentsAsync();
                return 0;
            }
            if (args is ["--expansion-display"])
            {
                await ExpansionDisplayChecks.RunAsync();
                return 0;
            }
            if (args is ["--expansion-reader"])
            {
                await ExpansionReaderChecks.RunAsync();
                return 0;
            }
            if (args is ["--literary-map"])
            {
                await LiteraryMapChecks.RunAsync();
                return 0;
            }
            if (args is ["--expansion-review"])
            {
                ExpansionReviewChecks.Run();
                return 0;
            }
            if (args is ["--expansion-find",var expansionBook,var expansionExampleFile,..var expansionOptions] &&
                expansionOptions is [] or ["--wide"])
            {
                await ExpansionReviewChecks.FindAsync(expansionBook,expansionExampleFile,expansionOptions.Length==1);
                return 0;
            }
            if (args is ["--expansion-audit",var expansionPath])
            {
                ExpansionReviewChecks.Audit(expansionPath);
                return 0;
            }
            if (args is ["--scene-direction"])
            {
                await ParticipationChecks.SceneDirectionAsync();
                await ParticipationChecks.NarrativeReturnAsync();
                return 0;
            }
            if (args is ["--chapter-themes",var chapterEdition,var chapterDirectory,var chapterFile])
            {
                await ThematicWalkChecks.ChaptersAsync(chapterEdition,chapterDirectory,chapterFile);
                return 0;
            }
            if (args is ["--theme-depth",var deepPath])
            {
                ThematicWalkChecks.Run(deepPath,true);
                return 0;
            }
            if (args is ["--theme-coverage",var coveragePath])
            {
                ThematicWalkChecks.Run(coveragePath);
                return 0;
            }
            if (args is ["--theme-rehearsal",var projectForTrial,var editionForTrial,var planForTrial])
            {
                await RelationshipAudit.RunAsync(projectForTrial,editionForTrial,planForTrial);
                return 0;
            }
            if (args is ["--speech-exchanges"])
            {
                await ParticipationChecks.ExchangeEditorAsync();
                ExchangeBehaviourChecks.Run();
                await ParticipationChecks.VoicesAsync();
                return 0;
            }
            if (args is ["--personal-adaptation"])
            {
                await ParticipationChecks.PersonalAdaptationAsync();
                return 0;
            }
            if (args is ["--selective-attention"])
            {
                await ParticipationChecks.SelectiveAttentionAsync();
                return 0;
            }
            if (args is ["--social-perception"])
            {
                await ParticipationChecks.SocialPerceptionAsync();
                return 0;
            }
            if (args is ["--private-purpose"])
            {
                await ParticipationChecks.PrivatePurposeAsync();
                return 0;
            }
            if (args is ["--personal-expectations"])
            {
                await ParticipationChecks.PersonalExpectationsAsync();
                return 0;
            }
            if (args is ["--private-outcomes"])
            {
                await ParticipationChecks.PrivateOutcomesAsync();
                return 0;
            }
            if (args is ["--motive-development"])
            {
                await RelationshipDevelopmentChecks.MotiveDevelopmentAsync();
                await ParticipationChecks.RolesAsync();
                return 0;
            }
            if (args is ["--relationship-development"])
            {
                await RelationshipDevelopmentChecks.RunAsync();
                return 0;
            }
            if (args is ["--relationship-audit",var projectFolderForAudit,var editionForAudit])
            {
                await RelationshipAudit.RunAsync(projectFolderForAudit,editionForAudit);
                return 0;
            }
            if (args is ["--material-continuity"])
            {
                await MaterialRegisterChecks.RunAsync();
                return 0;
            }
            if (args is ["--material-continuity",var materialProject,var materialEdition])
            {
                await MaterialRegisterChecks.RunAsync(materialProject,materialEdition);
                return 0;
            }
            if (args is ["--wearables"])
            {
                await WearableChecks.RunAsync();
                return 0;
            }
            if (args is ["--participation-rules"])
            {
                await ParticipationChecks.RunAsync();
                return 0;
            }
            if (args is ["--current-edition"])
            {
                var current = new BookCatalog(LatestBookPath("gold-rush"));
                await NoticeEditionChecks.RunAsync(current.Current("gold-rush"), "Karla", "she wrote to Max");
                await NoticeEditionChecks.RunAsync(current.Current("gold-rush"), "Karla", "Karla wrote", linked: true);
                var tolstoy = new BookCatalog(LatestBookPath("war-and-peace"));
                await NoticeEditionChecks.RunAsync(tolstoy.Current("war-and-peace"), "Pierre Bezukhov", "the drawing room");
                await Reasoning20Checks.RunAsync();
                await Claim21Checks.RunAsync();
                await Cross22Checks.RunAsync();
                await ReadingContextChecks.RunAsync();
                await JournalPathChecks.RunAsync();
                await OpeningDiscoveryChecks.GoldRushAsync(current);
                await RelativeChoiceChecks.GoldRushAsync(current);
                await PeopleBrowserChecks.GoldRushAsync(current);
                await ConversationHistoryChecks.GoldRushAsync(current);
                StudioPickerChecks.GoldRush(current);
                await EncounterMemoryChecks.GoldRushAsync(current);
                EditionEncounterChecks.QuietRoutes(current.Current("gold-rush"));
                await ActionDiscoveryChecks.GoldRushAsync(current.Current("gold-rush"));
                StudioRouteChecks.Coverage(current.Current("gold-rush"));
                await StudioComparisonChecks.GoldRushAsync(current);
                await SharedSetupChecks.GoldRushAsync(current);
                await GoldRushReaderChecks.RunAsync(current);
                await EditionWalkthroughChecks.GoldRushAsync(current);
                return 0;
            }
            if (args is ["--linked-travel", var linkedEdition])
            {
                await GeographyChecks.LinkedTravelAsync(Path.GetFullPath(linkedEdition));
                return 0;
            }
            if (args is ["--geography", var mappedEdition])
            {
                await GeographyChecks.RunAsync(Path.GetFullPath(mappedEdition));
                return 0;
            }
            if (args is ["--geography"])
            {
                await GeographyChecks.RunAsync();
                await ManuscriptGeographyChecks.RunAsync();
                return 0;
            }
            if (args is ["--reading-context"])
            {
                await ReadingContextChecks.RunAsync();
                await DivergenceChecks.RunAsync();
                return 0;
            }
            if (args is ["--journal-paths"])
            {
                await JournalPathChecks.RunAsync();
                return 0;
            }
            if (args is ["--reply-scenes"])
            {
                await ReplySceneChecks.RunAsync();
                await ConversationRecallChecks.RunAsync();
                return 0;
            }
            if (args is ["--participation-import"])
            {
                SourceDialogueChecks.Run();
                await ReplySceneChecks.RunAsync();
                ParticipationImportChecks.Run();
                ParticipantAnalysisChecks.Run();
                await StudioConversationChecks.RunAsync();
                await BookStudioAnalysisChecks.RunAsync();
                await SocialPreparationChecks.RunAsync();
                return 0;
            }
            if (args is ["--participation-audit", var auditRoot])
            {
                await StudioConversationChecks.InventoryAsync(auditRoot, showChanges: true);
                return 0;
            }
            if (args is ["--conversation-inventory", var studioRoot])
            {
                await StudioConversationChecks.InventoryAsync(studioRoot);
                return 0;
            }
            if (args is ["--reader-planning"])
            {
                await ReaderPlanningAsync();
                return 0;
            }
            if (args is ["--reader-continuity"])
            {
                await ReaderContinuityAsync();
                return 0;
            }
            if (args is ["--reader-interactions"])
            {
                await ReaderInteractionsAsync();
                await MailFollowUpChecks.RunAsync();
                return 0;
            }
            if (args is ["--teaser-videos"])
            {
                await TeaserVideoChecks.RunAsync();
                return 0;
            }
            if (args is ["--reader-discovery"])
            {
                await ReaderDiscoveryAsync();
                return 0;
            }
            if (args is ["--studio-routes"])
            {
                await StudioRoutesAsync();
                return 0;
            }
            if (args is ["--virtual-readers"])
            {
                await SeededVirtualReaderChecks.RunAsync();
                await StudioVirtualReaderChecks.RunAsync();
                return 0;
            }
            if (args is ["--custody-continuity"])
            {
                await CustodyContinuityChecks.RunAsync();
                return 0;
            }
            if (args is ["--cast-evidence"])
            {
                ParticipantAnalysisChecks.Run();
                ParticipationImportChecks.Run();
                await CastEvidenceChecks.RunAsync();
                return 0;
            }
            if (args is ["--communication"])
            {
                await CommunicationChecks.RunAsync();
                await DialogueInputChecks.RunAsync();
                await ContactBrowserChecks.RunAsync();
                return 0;
            }
            if (args is ["--studio-review"])
            {
                await StudioReviewAsync();
                return 0;
            }
            if (args is ["--studio-conversations"])
            {
                await StudioConversationChecks.RunAsync();
                return 0;
            }
            if (args is ["--character-continuity"])
            {
                EmotionalContinuityChecks.Run();
                CharacterAgencyChecks.Run();
                await CharacterRealityChecks.RunAsync();
                await RelationshipReviewChecks.RunAsync();
                return 0;
            }
            if (args is ["--character-alliances"])
            {
                await LearningStrategyChecks.RunAsync();
                await StagedMailChecks.RunAsync();
                await Dialogue23Checks.RunAsync();
                AutonomousHandoffChecks.Run();
                await InitiativeChecks.RunAsync();
                await SharedDialogueChecks.RunAsync();
                return 0;
            }
            if (args is ["--character-strategy"])
            {
                await Mail20Checks.RunAsync();
                await SocialDynamicsChecks.RunAsync();
                await BehaviourMotiveChecks.RunAsync();
                await LearningStrategyChecks.RunAsync();
                await RelationshipHistoryChecks.RunAsync();
                return 0;
            }
            if (args is ["--character-follow-up"])
            {
                await StagedMailChecks.RunAsync();
                await OpenQuestionChecks.RunAsync();
                AccountabilityChecks.Run();
                await ReplySceneChecks.RunAsync();
                return 0;
            }
            if (args is ["--passage-reasoning"])
            {
                PassageReasoningChecks.Run();
                return 0;
            }
            if (args is ["--item-consequences"])
            {
                await CapabilityImportChecks.RunAsync();
                await InferredItemChecks.RunAsync();
                await MissingRuleChecks.RunAsync();
                await EvolvingWorldChecks.RunAsync();
                return 0;
            }
            if (args is ["--action-discovery"])
            {
                ActionDiscoveryChecks.Run();
                HandledObjectImportChecks.Run();
                await AutomaticDiscoveryChecks.RunAsync();
                await ActionDiscoveryChecks.GoldRushAsync(new BookCatalog(LatestBookPath("gold-rush")).Current("gold-rush"));
                return 0;
            }
            if (args is ["--social-encounters"])
            {
                SocialHabitImportChecks.Run();
                await SocialInteractionChecks.RunAsync();
                await SocialDiscoveryChecks.RunAsync();
                SocialEncounterGoldChecks.Run(new BookCatalog(LatestBookPath("gold-rush")).Current("gold-rush"));
                Console.WriteLine("Passed social encounters and current edition relationship playtest.");
                return 0;
            }
            if (args is ["--book-context"])
            {
                await ParticipationChecks.RunAsync();
                await WearableChecks.RunAsync();
                SocialHabitImportChecks.Run();
                await SocialInteractionChecks.RunAsync();
                await SocialDiscoveryChecks.RunAsync();
                ActionDiscoveryChecks.Run();
                HandledObjectImportChecks.Run();
                await AutomaticDiscoveryChecks.RunAsync();
                PassageReasoningChecks.Run();
                AnswerMeaningChecks.Run();
                EditionEncounterChecks.Run();
                await DecisionEvidenceChecks.RunAsync();
                EncounterMemoryChecks.Run();
                await BookChoiceChecks.RunAsync();
                await OpportunityChecks.RunAsync();
                await OpportunityChecks.DecisionAwarenessAsync();
                PossessionChecks.Run();
                SceneItemUseChecks.Run();
                await CapabilityImportChecks.RunAsync();
                await InferredItemChecks.RunAsync();
                await WorldImportChecks.RunAsync();
                await FullBookChecks.RunAsync();
                return 0;
            }
            if (args is ["--agency-goals-local",var goalModel,..var goalOptions] && goalOptions is [] or ["--discover"])
            {
                await InitiativeImportChecks.LocalAsync(goalModel,goalOptions.Length != 0);
                return 0;
            }
            if (args is ["--social-world-local",var socialWorldModel,..var socialWorldOptions] &&
                socialWorldOptions is [] or ["--discover"])
            {
                await InitiativeImportChecks.SocietyLocalAsync(socialWorldModel,socialWorldOptions.Length != 0);
                return 0;
            }
            if (args is ["--social-world"])
            {
                await RelayChecks.RunAsync();
                await AllianceChecks.RunAsync();
                await InitiativeImportChecks.SharingAsync();
                await InitiativeDisplayChecks.RunAsync();
                await InitiativeImportChecks.RunAsync();
                return 0;
            }
            if (args is ["--literature-survey",var manuscriptFilePath,var resultsDirectory,..var models] &&
                models is [] or ["--local",_,_])
            {
                await LiteratureSurvey.GenerateAsync(manuscriptFilePath,resultsDirectory,models);
                return 0;
            }
            if (args is ["--literature-score",var textPath,var surveyPath,var keyPath])
            {
                await LiteratureSurvey.ScoreAsync(textPath,surveyPath,keyPath);
                return 0;
            }
            if (args is ["--verify-reference",var deployment,var referenceMaster])
            {
                await BenchmarkTrial.VerifyReferenceAsync(deployment,referenceMaster);
                return 0;
            }
            if (args is ["--benchmark-trial",var referencePath,var targetPath,var resultsPath])
            {
                await BenchmarkTrial.RunAsync(referencePath,targetPath,resultsPath);
                return 0;
            }
            if (args is ["--theme-ranked-trial",var novelPath,var examplesPath,var proposer,var judge,..var topics] && topics.Length>0)
            {
                await EditorialTrial.ThemesAsync(novelPath,proposer,judge,topics,examplesPath);
                return 0;
            }
            if (args is ["--theme-trial",var themeFile,var themeWriter,var themeCritic,..var areas] && areas.Length>0)
            {
                await EditorialTrial.ThemesAsync(themeFile,themeWriter,themeCritic,areas);
                return 0;
            }
            if (args is ["--theme-positions",var firstReader,var secondReader])
            {
                await EditorialTrial.PositionsAsync(firstReader,secondReader);
                return 0;
            }
            if (args is ["--theme-ranking"])
            {
                await EditorialTrial.CheckThemeRankingAsync();
                return 0;
            }
            if (args is ["--theme-ranking",var rankModel,..var wideOption] && wideOption is [] or ["--wide"])
            {
                await EditorialTrial.ThemeRankingAsync(rankModel,wideOption.Length==1);
                return 0;
            }
            if (args is ["--theme-blind"])
            {
                await EditorialTrial.BlindThemesAsync();
                return 0;
            }
            if (args is ["--theme-blind",var blindWriter,var blindReviewer])
            {
                await EditorialTrial.BlindThemesAsync(blindWriter,blindReviewer);
                return 0;
            }
            if (args is ["--theme-blind",var pairWriter,var pairReviewer,var pairIndex,..var blindTopics] && int.TryParse(pairIndex,out var sampleIndex))
            {
                await EditorialTrial.BlindThemesAsync(pairWriter,pairReviewer,sampleIndex,blindTopics);
                return 0;
            }
            if (args is ["--theme-evidence",var evidenceWriter,var evidenceReviewer,..var evidenceAreas])
            {
                await EditorialTrial.ThemeEvidenceAsync(evidenceWriter,evidenceReviewer,evidenceAreas);
                return 0;
            }
            if (args is ["--theme-study"])
            {
                await ThemeStudyChecks.RunAsync();
                return 0;
            }
            if (args is ["--theme-study",var themeManuscript])
            {
                await ThemeStudyChecks.InspectAsync(themeManuscript);
                return 0;
            }
            if (args is ["--literary-specialists"])
            {
                await IndexedEvidenceChecks.RunAsync();
                await SpecialistPlayChecks.RunAsync();
                await SpecialistImportChecks.RunAsync();
                await SpecialistDisplayChecks.RunAsync();
                return 0;
            }
            if (args is ["--edition-benchmark"])
            {
                await BenchmarkChecks.RunAsync();
                await BenchmarkWorldChecks.RunAsync();
                await BenchmarkImportChecks.RunAsync();
                await BenchmarkDisplayChecks.RunAsync();
                return 0;
            }
            if (args is ["--editorial-direction"])
            {
                DirectionScanChecks.Run();
                await DirectionImportChecks.RunAsync();
                await DirectionChoiceChecks.RunAsync();
                await DirectionDisplayChecks.RunAsync();
                return 0;
            }
            if (args is ["--specialist-novel",var textSource,var reviewDir,"--local",var writerName,var criticName,var refereeName])
            {
                await EditorialTrial.NovelAsync(textSource,reviewDir,writerName,criticName,refereeName);
                return 0;
            }
            if (args is ["--novel-review",var novelFile,var novelFolder,"--local",var authorModel,var reviewModel])
            {
                await EditorialTrial.NovelAsync(novelFile,novelFolder,authorModel,reviewModel);
                return 0;
            }
            if (args is ["--reader-specialists",var readerStory,var readerOutput])
            {
                await EditorialTrial.GoalTrialAsync(readerStory,readerOutput,specialists:true);
                return 0;
            }
            if (args is ["--direction-trial",var directionFile,var directionFolder])
            {
                await EditorialTrial.GoalTrialAsync(directionFile,directionFolder,direction:true);
                return 0;
            }
            if (args is ["--group-trial",var groupFile,var groupFolder])
            {
                await EditorialTrial.GoalTrialAsync(groupFile,groupFolder,groups:true);
                return 0;
            }
            if (args is ["--ambition-trial",var ambitionFile,var ambitionFolder])
            {
                await EditorialTrial.GoalTrialAsync(ambitionFile,ambitionFolder,ambitions:true);
                return 0;
            }
            if (args is ["--living-goal-trial",var goalFile,var goalFolder])
            {
                await EditorialTrial.GoalTrialAsync(goalFile,goalFolder);
                return 0;
            }
            if (args is ["--whole-book-social"])
            {
                CastNetworkChecks.Run();
                await FocusedStudyChecks.RunAsync();
                await GroupReviewChecks.RunAsync();
                await NetworkImportChecks.RunAsync();
                await NetworkRuntimeChecks.RunAsync();
                await NetworkDisplayChecks.RunAsync();
                return 0;
            }
            if (args is ["--social-circle"])
            {
                await CircleImportChecks.RunAsync();
                await CircleRuntimeChecks.RunAsync();
                await CircleDisplayChecks.RunAsync();
                return 0;
            }
            if (args is ["--character-development"])
            {
                await DevelopmentChecks.RunAsync();
                await DevelopmentImportChecks.RunAsync();
                await DevelopmentRuntimeChecks.RunAsync();
                await DevelopmentDisplayChecks.RunAsync();
                return 0;
            }
            if (args is ["--character-ambitions"])
            {
                await AmbitionChecksAsync();
                return 0;
            }
            if (args is ["--living-goals"])
            {
                await LivingGoalChecksAsync();
                return 0;
            }
            if (args is ["--agency-goals"])
            {
                await LivingGoalChecksAsync();
                await IndependentInitiativeChecks.RunAsync();
                await InitiativeDisplayChecks.RunAsync();
                await InitiativeImportChecks.RunAsync();
                return 0;
            }
            if (args is ["--character-agency"])
            {
                await IndependentInitiativeChecks.RunAsync();
                await InitiativeChecks.RunAsync();
                await SocialDynamicsChecks.RunAsync();
                EncounterMemoryChecks.Run();
                await ConversationRecallChecks.RunAsync();
                return 0;
            }
            if (args is ["--independent-conversations"])
            {
                await StagedMailChecks.RunAsync();
                await IndependentConversationChecks.RunAsync();
                await SocietyChecks.RunAsync();
                await InitiativeChecks.RunAsync();
                AutonomousHandoffChecks.Run();
                return 0;
            }
            if (args is ["--choice-timing"])
            {
                await OpportunityChecks.ChoiceTimingAsync();
                return 0;
            }
            if (args is ["--request-clarity"])
            {
                await RequestClarityAsync();
                await ActionBrowserChecks.RunAsync();
                await SourceInterventionChecks.RunAsync();
                return 0;
            }
            if (args is ["--consequence-chains"])
            {
                await ConsequenceChainsAsync();
                return 0;
            }
            if (args is ["--reader-decisions"])
            {
                await ReaderDecisionsAsync();
                await SourceInterventionChecks.RunAsync();
                return 0;
            }
            if (args is ["--reader-history"])
            {
                await ReadingSearchChecks.RunAsync();
                var longReading = new BookCatalog(LatestBookPath("war-and-peace"));
                await ReadingSearchChecks.LongReading(longReading);
                StudioRouteChecks.Coverage(longReading.Current("war-and-peace"));
                await ConversationHistoryChecks.RunAsync();
                await GeographyChecks.RunAsync();
                var historyCatalog = new BookCatalog(LatestBookPath("gold-rush"));
                await ReaderProjectionChecks.RunAsync(historyCatalog, historyCatalog.Current("gold-rush"));
                return 0;
            }
            if (args is ["--reader-recall", .. var recallPaths] && recallPaths.Length <= 1)
            {
                await ReaderRecallAsync();
                if (recallPaths is [var pathToSearch])
                    await ReadingSearchChecks.LongReading(new BookCatalog(Path.GetFullPath(pathToSearch)));
                return 0;
            }
            if (args is ["--reading-review"])
            {
                await ReadingReviewChecks.RunAsync();
                return 0;
            }
            if (args is ["--decision-awareness"])
            {
                await OpenQuestionChecks.RunAsync();
                await OpportunityChecks.DecisionAwarenessAsync();
                await SocialDynamicsChecks.RunAsync();
                await MatchedHistoryChecks.RunAsync();
                return 0;
            }
            if (args is ["--decision-exercise",var exerciseFile,var exerciseFolder,var exerciseModel])
            {
                await EditorialTrial.ExerciseAsync(exerciseFile,exerciseFolder,exerciseModel);
                return 0;
            }
            if (args is ["--decision-rehearsal",var storyFile,var importFolder,var decisionOutput,var decisionModel])
            {
                await EditorialTrial.DecisionsAsync(storyFile,importFolder,decisionOutput,decisionModel);
                return 0;
            }
            if (args is ["--plan-trial",var planFile,var planFolder,var planModel])
            {
                await EditorialTrial.PlansAsync(planFile,planFolder,planModel);
                return 0;
            }
            if (args is ["--discovery-assisted",var assistedText,var earlyCache,var assistedCache,var assistedOutput])
            {
                await EditorialTrial.DiscoverAsync(assistedText,earlyCache,assistedOutput,true,assistedCache);
                return 0;
            }
            if (args is ["--discovery-trial" or "--discovery-play",var discoveryFile,var discoveryBaseline,var discoveryOutput])
            {
                await EditorialTrial.DiscoverAsync(discoveryFile,discoveryBaseline,discoveryOutput,args[0]=="--discovery-play");
                return 0;
            }
            if (args is ["--specialist-trial",var specialistText,var baselineFolder,var testFolder,
                var initialReader,var initialReviewer])
            {
                await EditorialTrial.CausalAsync(specialistText,testFolder,initialReader,initialReviewer,baseline:baselineFolder);
                return 0;
            }
            if (args is ["--causal-play",var playText,var playOutput])
            {
                await EditorialTrial.CausalAsync(playText,playOutput,"--exchange",play:true);
                return 0;
            }
            if (args is ["--causal-trial",var causalFile,var causalFolder,var causalModel,..var restCausal] &&
                restCausal is [] or ["--critic",_])
            {
                await EditorialTrial.CausalAsync(causalFile,causalFolder,causalModel,restCausal.LastOrDefault());
                return 0;
            }
            if (args is ["--causal-score",var causalText,var causalReport,var causalKey])
            {
                await EditorialTrial.ScoreCausalAsync(causalText,causalReport,causalKey);
                return 0;
            }
            if (args is ["--specialist-future",var revisionOutput,var revisionModel])
            {
                await EditorialTrial.FutureAsync(revisionOutput,revisionModel,specialist:true);
                return 0;
            }
            if (args is ["--future-trial",var futureFolder,var futureModel])
            {
                await EditorialTrial.FutureAsync(futureFolder,futureModel);
                return 0;
            }
            if (args is ["--causal-discovery"])
            {
                await DiscoveryChecksAsync();
                return 0;
            }
            if (args is ["--adaptive-editorial"])
            {
                await EditorialAllowanceChecks.RunAsync();
                await EditorialSpecialistChecks.RunAsync();
                await EditorialOrchestrationChecks.RunAsync();
                await EditorialRoutingDisplayChecks.RunAsync();
                return 0;
            }
            if (args is ["--alternative-futures"])
            {
                await FutureChecksAsync();
                return 0;
            }
            if (args is ["--consequence-first"])
            {
                await ConsequenceFirstAsync();
                return 0;
            }
            if (args is ["--character-decisions"])
            {
                await CharacterDecisionsAsync();
                return 0;
            }
            if (args is ["--whole-book"])
            {
                await EditorialTransportChecks.RunAsync();
                await EditorialAccuracyChecks.RunAsync();
                await EvidenceGapChecks.RunAsync();
                await ChoiceRecoveryChecks.RunAsync();
                await WholeBookChecks.RunAsync();
                await IndexedReadingChecks.RunAsync();
                await EditorialQualityChecks.RunAsync();
                await WholeBookDisplayChecks.RunAsync();
                return 0;
            }
            if (args is ["--editorial-compare",var trialSource,var trialFolder,"--local",var trialModel])
            {
                await EditorialTrial.LocalAsync(trialSource,trialFolder,trialModel);
                return 0;
            }
            if (args is [var command,var hostedSource,var hostedFolder,"--openrouter-usd",var budget] &&
                command is "--editorial-compare" or "--editorial-trial" &&
                decimal.TryParse(budget,System.Globalization.NumberStyles.AllowDecimalPoint,
                    System.Globalization.CultureInfo.InvariantCulture,out var usdLimit))
            {
                await EditorialTrial.HostedAsync(hostedSource,hostedFolder,usdLimit,command=="--editorial-trial");
                return 0;
            }
            if (args is ["--editorial-score",var textFile,var trialFile,var expectationFile])
            {
                await WholeBookBenchmark.ReportAsync(textFile,trialFile,expectationFile);
                return 0;
            }
            if (args is ["--editorial-adaptation",var localManuscript,var localWriter,var localReviewer,var adaptationFolder])
            {
                await EditorialTrial.ScanAsync(localManuscript,localWriter,adaptationFolder,criticModel:localReviewer,review:true);
                return 0;
            }
            if (args is ["--editorial-trial",var scanFile,var scanModel,var scanCache,..var trialArgs] &&
                trialArgs is [] or ["--scan"] or ["--critic",_])
            {
                await EditorialTrial.ScanAsync(scanFile,scanModel,scanCache,trialArgs is ["--scan"],
                    trialArgs.Length == 2 ? trialArgs[1] : null);
                return 0;
            }
            if (args is ["--literary-coverage", var manuscriptPath, ..var scope] && scope.Length <= 1)
            {
                await LiteraryAudit.RunAsync(manuscriptPath,scope.FirstOrDefault());
                return 0;
            }
            if (args is ["--literary-local", var manuscriptFile, var selection, var localModel, ..var extra] &&
                extra is [] or ["--comparisons-only"] or ["--answer-key",_] or ["--comparisons-only","--answer-key",_])
            {
                await LiteraryAudit.RunAsync(manuscriptFile,selection,localModel,extra.FirstOrDefault()=="--comparisons-only",
                    extra.Length >= 2 ? extra[^1] : null);
                return 0;
            }
            if (args is ["--simulation-benchmark",var benchmarkEdition])
            {
                await SimulationReviewChecks.BenchmarkAsync(Path.GetFullPath(benchmarkEdition));
                return 0;
            }
            if (args is ["--import-feedback-postgres"])
            {
                await ExperienceFeedbackChecks.PostgresAsync();
                return 0;
            }
            if (args is ["--reconstruction-local",var reconstructionModel])
            {
                await ContinuationChecks.LongAsync(reconstructionModel);
                return 0;
            }
            if (args is ["--behavior-nika-local",var behaviorSourceModel,var behaviorSource])
            {
                await BehaviorTrial.ImportAsync(behaviorSourceModel,behaviorSource);
                return 0;
            }
            if (args is ["--behavior-local",var behaviorModel])
            {
                await BehaviorTrial.LocalAsync(behaviorModel);
                return 0;
            }
            if (args is ["--automatic-memory"])
            {
                await ConnectionEditionChecks.LocalAsync(null,automatic:true);
                return 0;
            }
            if (args is ["--automatic-memory-local",var memoryModel])
            {
                await ConnectionEditionChecks.LocalAsync(memoryModel,automatic:true);
                return 0;
            }
            if (args is ["--connection-editions-local",var editionsModel])
            {
                await ConnectionEditionChecks.LocalAsync(editionsModel);
                return 0;
            }
            if (args is ["--connection-local",var connectionModel])
            {
                await MemoryConnectionChecks.LocalAsync(connectionModel);
                return 0;
            }
            if (args is ["--intention-local",var intentionModel])
            {
                await PersonalIntentionChecks.RunAsync(intentionModel);
                return 0;
            }
            if (args is ["--perspective-review",var reviewFile,var adaptationFile,var keyFile])
            {
                await PerspectiveEvaluation.ReportAsync(reviewFile,adaptationFile,keyFile);
                return 0;
            }
            if (args is ["--perspective-review-local",var studyFile,var sectionsForStudy,var studyModel,var studyKey])
            {
                await PerspectiveEvaluation.LocalAsync(studyFile,sectionsForStudy,studyModel,studyKey);
                return 0;
            }
            if (args is ["--character-challenge-local",var challengeModel,..var challengeOptions] &&
                challengeOptions is [] or ["--holdout"] or ["--causal"])
            {
                await CharacterChallengeAudit.RunAsync(challengeModel,challengeOptions.FirstOrDefault());
                return 0;
            }
            if (args is ["--outlook-local",var outlookModel,..var outlookOptions] && outlookOptions is [] or ["--discover"])
            {
                await OutlookStudyChecks.LocalAsync(outlookModel,outlookOptions.Length != 0);
                return 0;
            }
            if (args is ["--outlook"])
            {
                await OutlookStudyChecks.RunAsync();
                await OutlookDisplayChecks.RunAsync();
                await CharacterOutlookChecks.RunAsync();
                await OutlookNotebookChecks.RunAsync();
                return 0;
            }
            if (args is ["--influence-local",var delayedModel,"--delayed"])
            {
                await InfluenceStudyChecks.DelayedAsync(delayedModel);
                return 0;
            }
            if (args is ["--influence-local",var socialModel,..var socialOptions] &&
                socialOptions is [] or ["--holdout"] or ["--discover"] or ["--discover","--holdout"] or
                ["--attributed"] or ["--attributed","--holdout"])
            {
                await InfluenceStudyChecks.LocalAsync(socialModel,socialOptions.Contains("--holdout"),
                    socialOptions.Contains("--discover"),socialOptions.Contains("--attributed"));
                return 0;
            }
            if (args is ["--perspective-local",var perspectiveModel])
            {
                await PerspectiveChecks.LocalAsync(perspectiveModel);
                return 0;
            }
            if (args is ["--simulation"])
            {
                await SimulationChecksAsync();
                return 0;
            }
            if (args is ["--literary-import"])
            {
                await LiteraryImportAsync();
                return 0;
            }
            if (args is ["--story-threads"])
            {
                await StudioStoryThreadChecks.RunAsync();
                Console.WriteLine("Passed story thread analysis, source evidence, compilation and replay.");
                return 0;
            }
            if (args is ["--gold-intelligence", var candidateFolder])
            {
                var intelligencePath = Path.GetFullPath(candidateFolder);
                var edition = BookCatalog.LoadEditionFolder(intelligencePath).Edition;
                await GoldRushIntelligenceChecks.RunAsync(edition, intelligencePath);
                GoldRushRoleChecks.VerifyEdition(edition, intelligencePath);
                GoldRushViewpointChecks.VerifyEdition(edition, intelligencePath);
                GoldRushResponseChecks.VerifyEdition(edition, intelligencePath);
                GoldRushHandoffChecks.VerifyEdition(edition);
                return 0;
            }
            if (args is ["--story-baseline", var cataloguePath])
            {
                StoryBaseline.Report(new BookCatalog(Path.GetFullPath(cataloguePath)));
                return 0;
            }
            if (args is ["--route-review", var routeEdition])
            {
                await BookReviewChecks.RoutesAsync(Path.GetFullPath(routeEdition));
                return 0;
            }
            if (args is ["--reading-architecture", var editionPath])
            {
                await ReaderStartupChecks.RunAsync();
                await PassageMediaChecks.CheckDisconnectAsync();
                PassageMediaChecks.Run();
                await MarkerInputChecks.RunAsync();
                await DialogueInputChecks.RunAsync();
                await DynamicDetourChecks.RunAsync();
                await EditionWalkthroughChecks.GoldRushAsync(new BookCatalog(Path.GetFullPath(editionPath)));
                if (Environment.GetEnvironmentVariable("NUMA_CHECK_LOCAL_POSTGRES") == "1")
                    await ReadingWindowChecks.RunAsync();
                return 0;
            }
            if (args is ["--profile-reading-window"])
            {
                await ReadingWindowChecks.RunAsync();
                return 0;
            }
            if (args is ["--profile-readers", ..])
            {
                if (args.Length != 3 || !int.TryParse(args[1], out var readers) || readers is < 1 or > 64 ||
                    !int.TryParse(args[2], out var turns) || turns is < 1 or > 50)
                {
                    Console.Error.WriteLine("Usage: --profile-readers <readers 1-64> <turns each 1-50>");
                    return 2;
                }
                await ReaderLoadChecks.RunAsync(readers, turns);
                return 0;
            }
            if (args is ["--release-gate", var releaseBooks])
            {
                await ReleaseCompatibilityChecks.RunAsync(releaseBooks);
                return 0;
            }
            if (args is ["--smoke-published"])
            {
                await PublishedReaderChecks.RunAsync();
                return 0;
            }
            if (args is ["--launch-checks"] or ["--launch-checks", "--postgres"])
            {
                await LaunchChecksAsync();
                if (args.Length == 2) await ReleaseCompatibilityChecks.SalesAsync();
                return 0;
            }
            if (args is ["--expansion-routing"])
            {
                await ExpansionRoutingChecks.RunAsync();
                return 0;
            }
            if (args is ["--provider-accounting"])
            {
                await ProviderAccountingChecks.RunAsync();
                await EditorialSpecialistChecks.RunAsync();
                return 0;
            }
            if (args is ["--import-media"])
            {
                PdfImportChecks.Run();
                await BookProjectImportChecks.RunAsync();
                await ApprovedArtworkChecks.RunAsync();
                await FullBookChecks.RunAsync();
                await FullBookAmbienceChecks.RunAsync();
                await WorldImportChecks.RunAsync();
                await SituationImportChecks.RunAsync();
                await SourceReviewParallelChecks.RunAsync();
                CharacterObservationChecks.Run();
                await StudioArtChecks.RunAsync();
                await StudioRecoveryChecks.RunAsync();
                if (Environment.GetEnvironmentVariable("NUMA_CHECK_LOCAL_POSTGRES") == "1")
                {
                    var connection = NumaLocalConnection.Resolve(new ConfigurationBuilder().Build(),Environment.CurrentDirectory);
                    await using var database = new PostgresReadingStore(connection);
                    await AiCreditChecks.RunAsync(database,connection);
                    await BookDatabaseChecks.CheckManuscriptRecoveryAsync(database);
                    await BookDatabaseChecks.CheckPublishedPackageAsync(database,connection);
                }
                return 0;
            }
            if (args is ["--character-responses", .. var responsePaths] && responsePaths.Length <= 1)
            {
                await ThematicRecallChecks.RunAsync();
                EmotionalContinuityChecks.Run();
                await CharacterResponsesAsync();
                if (responsePaths is [string responsePath]) await GoldRushHistoryChecks.RunAsync(new BookCatalog(Path.GetFullPath(responsePath)));
                return 0;
            }
            if (args is ["--project-import", .. var projectPaths] && projectPaths.Length <= 2)
            {
                var testEdition = projectPaths is [_, var goldRushEdition] ? new BookCatalog(Path.GetFullPath(goldRushEdition)) : null;
                await BookProjectImportChecks.RunAsync(projectPaths.Length > 0 ? Path.GetFullPath(projectPaths[0]) : null,
                    testEdition, projectPaths.ElementAtOrDefault(1));
                if (testEdition != null)
                    await EditionWalkthroughChecks.GoldRushAsync(testEdition);
                if (Environment.GetEnvironmentVariable("NUMA_CHECK_LOCAL_POSTGRES") == "1")
                {
                    var connection = NumaLocalConnection.Resolve(new ConfigurationBuilder().Build(), Environment.CurrentDirectory);
                    await using var database = new PostgresReadingStore(connection);
                    await BookDatabaseChecks.CheckPublishedPackageAsync(database, connection);
                }
                return 0;
            }
            if (args is ["--local-scoring", .. var paths] && paths.Length <= 1)
            {
                var books = paths.Length == 0 ? FindBooks() : Path.GetFullPath(paths[0]);
                await LearnedScoringChecks.RunAsync(IncludeGateChecks(nameof(LearnedScoringChecks)) ? HistoricalGoldRush(books) : null);
                await BookReviewChecks.RunAsync(books);
                return 0;
            }
            if(args is ["--voyage",var output,"--openrouter-usd",var price])
                return await VoyageTrial.RunAsync(output,decimal.Parse(price,System.Globalization.CultureInfo.InvariantCulture));
            if(args is ["--voyage",var trial,"--offline"])return await VoyageTrial.RunAsync(trial,0);
            if(args is ["--voyage",var prior,"--replay"])return await VoyageTrial.RunAsync(prior,0,replay:true);
            if(args is ["--compare-snapshots",var snapshots,var destinationFile])
            {
                await MatchedReplay.RunAsync(snapshots,destinationFile);
                return 0;
            }
            if(args is ["--follow-ups"])
            {
                await BroaderIntentChecks.RunAsync();
                await GroundedObservationChecks.RunAsync();
                await ConsequenceActionChecks.RunAsync();
                return 0;
            }
            if (args is ["--check-histories",string stage])
            {
                var gold=new BookCatalog(Path.Combine(Path.GetFullPath(stage),"gold-rush","2.9.0")).Current("gold-rush");
                var beacon=new BookCatalog(Path.Combine(Path.GetFullPath(stage),"the-last-beacon","2.9.0")).Current("the-last-beacon");
                await Planning23Checks.CandidateAsync(gold);
                await Dialogue23Checks.CandidateAsync(beacon);
                await Reasoning23Checks.CandidateAsync(gold,beacon);
                await Alternatives23Checks.CandidatesAsync(gold,beacon);
                await Reasoning22Checks.ReplaySuggestions(Path.Combine(stage,"gold-rush","2.9.0"),gold);
                await Reasoning22Checks.ReplaySuggestions(Path.Combine(stage,"the-last-beacon","2.9.0"),beacon);
                var categories=await Alternatives23Checks.ReplayAsync(Path.Combine(stage,"gold-rush","2.9.0"),gold);
                categories.UnionWith(await Alternatives23Checks.ReplayAsync(Path.Combine(stage,"the-last-beacon","2.9.0"),beacon));
                Check.That(categories.SetEquals(["evidence","reaction","discovery","delay","resolution","opportunity"]),
                    "The two books exercise all six history proposal types.");
                Console.WriteLine("Passed offline choices in both 2.9.0 candidates.");
                return 0;
            }
            if (args is ["--format23"])
            {
                await Format23Async();
                return 0;
            }
            if (args is ["--check-extended", string editionRoot])
            {
                await Reasoning22Checks.CandidatesAsync(Path.GetFullPath(editionRoot));
                return 0;
            }
            if (args is ["--format22"])
            {
                await Format22Async();
                return 0;
            }
            if (args is ["--check-connected", string root])
            {
                Connected21Checks.Run();
                await Connected21Checks.CandidateAsync(Path.GetFullPath(root));
                return 0;
            }
            if (args is ["--check-candidate", string candidate])
            {
                var staged = new BookCatalog(Path.GetFullPath(candidate));
                await EpisodeChecks.CandidateAsync(staged);
                var restored = new BookCatalog();
                restored.Replace(CatalogStorageChecks.ReadPackages(Path.GetFullPath(candidate), staged));
                await EditionWalkthroughChecks.GoldRushAsync(restored);
                return 0;
            }
            if (args is ["--intelligence"])
            {
                await CheckIntelligenceAsync();
                var editions = new BookCatalog(Path.Combine(FindBooks(), "gold-rush"));
                await GoldRushReaderChecks.RunAsync(editions);
                return 0;
            }
            if(args is ["--horizons"])
            {
                await SemanticGraphChecks.RunAsync();
                await SocietyChecks.RunAsync();
                await NarrativeDepthChecks.RunAsync();
                await HorizonChecks.RunAsync();
                return 0;
            }
            if (args is ["--replay-goals",var goalReport])
            {
                await AutonomousTrial.ReplayAsync(goalReport);
                return 0;
            }
            if (args is ["--autonomous",var goalDirectory,"--openrouter-usd",var goalBudget])
                return await AutonomousTrial.RunAsync(goalDirectory,decimal.Parse(goalBudget,System.Globalization.CultureInfo.InvariantCulture));
            if (args is ["--check-agency"])
            {
                await AutonomousTrial.CheckAsync();
                await AgencyChecks.RunAsync();
                return 0;
            }
            if (args is ["--personal-notes"])
            {
                // These probes exercise the original gate route and its source cuts.
                await PersonalNotesChecks.RunAsync(HistoricalGoldRush(FindBooks()));
                Console.WriteLine("Personal note anchors, search disclosure and named paths passed.");
                return 0;
            }
            if (args is ["--shelf-presentation"])
            {
                await ShelfPresentationChecks.RunAsync(new BookCatalog(Path.Combine(FindBooks(), "gold-rush")));
                Console.WriteLine("Bookshelf and opening checks passed.");
                return 0;
            }
            if (args is ["--dialogue"])
            {
                await DialogueChecks.RunAsync(HistoricalGoldRush(FindBooks()));
                Console.WriteLine("Dialogue checks passed.");
                return 0;
            }
            if (args is ["--check-sound-sheet", var packagePath, var sheetPath])
            {
                await SoundSheetPlaybackChecks.RunAsync(packagePath,sheetPath);
                return 0;
            }
            if (args is ["--foley-matching", var soundBook, var soundSheet, var earlierBook])
            {
                await FoleyMatchingChecks.RunAsync(soundBook,soundSheet,earlierBook);
                return 0;
            }
            if (args is ["--foley-publication", var foleyDb, var foleyBook, var foleySheet] &&
                int.TryParse(foleyDb,out var foleyPort) && foleyPort is >= 1024 and <= 65535)
            {
                await FoleyPublicationChecks.RunAsync(foleyPort,foleyBook,foleySheet);
                return 0;
            }
            if (args is ["--edition-replacement", var testPort, var previousFolder, var currentFolder, var description]
                && int.TryParse(testPort,out var soundPort) && soundPort is >= 1024 and <= 65535)
            {
                await EditionReplacementChecks.RunAsync(soundPort,previousFolder,currentFolder,description);
                return 0;
            }
            if (args is ["--sound-continuity"])
            {
                await StudioRecordingChecks.RunAsync();
                await ExtendedMediaChecks.RunAsync();
                await EnvironmentContinuityChecks.RunAsync();
                await ReaderSoundChecks.RunAsync(new BookCatalog(LatestBookPath("gold-rush")));
                return 0;
            }
            if (args is ["--audio"])
            {
                var library = new BookCatalog(FindBooks());
                await PassageMediaChecks.CheckDisconnectAsync();
                PassageMediaChecks.Run();
                await PassageVoiceChecks.RunAsync(library);
                await ReadingSpeechChecks.RunAsync();
                await PreparedSpeechChecks.RunAsync();
                await OpenRouterSpeechChecks.RunAsync();
                await CinematicReadingChecks.RunAsync();
                await AdaptiveMediaChecks.RunAsync();
                await SceneAudioChecks.RunAsync(library.Current("gold-rush"));
                if (IncludeGateChecks(nameof(SceneAudioChecks)))
                    await SceneAudioChecks.RunAsync(HistoricalGoldRush(FindBooks()).Current("gold-rush"));
                await ReaderSoundChecks.RunAsync(library);
                return 0;
            }
            if (args is ["--sound-sources"] or ["--sound-sources","--commons"])
                return await SoundSourceProbe.RunAsync(commonsOnly:args.Length==2);
            if (args is ["--sound-data"] or ["--sound-data",_,_])
            {
                await SoundVocabularyChecks.RunAsync();
                FoleyMetadataMatchingChecks.Run();
                AcousticIntentChecks.Run();
                await SemanticFoleyChecks.RunAsync();
                ManuscriptSoundRuleChecks.Run();
                await SoundDiscoveryDataChecks.RunAsync();
                Console.WriteLine("Passed vocabulary, tag matching, manuscript detection and discovery.");
                if (args.Length == 3)
                {
                    await LocalFoleyChecks.RunAsync(args[1]);
                    await StudioRecordingChecks.RunAsync();
                    await ExtendedMediaChecks.RunAsync();
                    await EnvironmentContinuityChecks.RunAsync();
                    await ReaderSoundChecks.RunAsync(new BookCatalog(args[2]));
                    Console.WriteLine("Passed local recordings, Studio import, media limits and reader continuity.");
                }
                return 0;
            }
            if (args is ["--local-foley",var packFolder])
            {
                await LocalFoleyChecks.RunAsync(packFolder);
                await StudioRecordingChecks.RunAsync();
                return 0;
            }
            if (args is ["--sound-ranking"])
            {
                await RecordingSelectionChecks.CheckLocalRankingAsync();
                return 0;
            }
            if (args is ["--scene-audio",var soundEdition])
            {
                await SceneAudioChecks.RunAsync(new BookCatalog(Path.GetFullPath(soundEdition)).Current("gold-rush"));
                return 0;
            }
            if (args is ["--recurring-sound",var soundDirectory])
            {
                await RecurringSoundChecks.RunAsync(BookCatalog.LoadEditionFolder(soundDirectory).Edition);
                return 0;
            }
            if (args is ["--reader-sound",var readerSoundEdition])
            {
                await ReaderSoundChecks.RunAsync(new BookCatalog(Path.GetFullPath(readerSoundEdition)));
                return 0;
            }
            if (args is ["--pilot-budget",var session])
            {
                PilotBudget.Report(session);
                return 0;
            }
            if (args is ["--rating-pack",var pilot,var destination])
            {
                IndependentRatings.Prepare(pilot,destination);
                return 0;
            }
            if (args is ["--score-ratings",var pack,..var ratings])
            {
                IndependentRatings.ScoreFiles(pack,ratings);
                return 0;
            }
            if (args is ["--storage-benchmark",var storageFile])
            {
                await StorageBenchmark.RunAsync(storageFile);
                return 0;
            }
            if (args is ["--memory-benchmark", var model])
            {
                await MemoryRetrievalBenchmark.RunAsync(new BookCatalog(FindBooks()), model);
                return 0;
            }
            if (args is ["--memory-experience"] or ["--memory-experience", "--local-model"])
            {
                await StoryMemoryExperienceChecks.RunAsync(HistoricalGoldRush(FindBooks()), args.Length == 2);
                return 0;
            }
            if (args is ["--memory-experience", "--postgres"])
            {
                var connection = NumaLocalConnection.Resolve(new ConfigurationBuilder().AddEnvironmentVariables().Build(),
                    Environment.CurrentDirectory);
                await StoryMemoryVectorChecks.RunAsync(connection);
                await StoryMemoryExperienceChecks.RunAsync(HistoricalGoldRush(FindBooks()),
                    localEmbeddings: true, connection: connection);
                return 0;
            }
            if (args is ["--finish-pilot-voices",var report,"--openrouter-usd",var original])
                return await StoryPilot.RunAsync(report,decimal.Parse(original,System.Globalization.CultureInfo.InvariantCulture),true);
            if (args is ["--story-pilot",var folder,"--openrouter-usd",var usd])
                return await StoryPilot.RunAsync(folder,decimal.Parse(usd,System.Globalization.CultureInfo.InvariantCulture));
            if (args is ["--story-pilot",var local,"--offline"])
                return await StoryPilot.RunAsync(local,0);
            if (args is ["--benchmark",var path])
            {
                await TurnBudgetChecks.RunAsync(new BookCatalog(Path.GetFullPath(path)),32);
                await ProviderAccountingChecks.RunAsync();
                return 0;
            }
            if (args is ["--reading-diagnostics"])
            {
                await AdaptiveRoutingChecks.RunAsync();
                await AdaptiveRoutingChecks.CheckJournalAsync();
                return 0;
            }
            if (args is ["--cast-revision"])
            {
                var editions = new BookCatalog(FindBooks());
                await CastRevisionChecks.RunAsync(editions);
                await StoryDevelopmentChecks.RunAsync(editions);
                await CastEvidenceChecks.RunAsync();
                await StudioCastingChecks.RunAsync();
                await FullBookChecks.RunAsync();
                await EnsembleChecks.RunAsync(editions);
                await EditionWalkthroughChecks.GoldRushAsync(editions);
                SharedReadingChecks.Run(editions);
                return 0;
            }
            if (args is ["--wednesdays"])
            {
                var location = FindBooks();
                var latest = new BookCatalog(location);
                await EnsembleChecks.RunAsync(latest);
                await GoldRushReaderChecks.RunAsync(latest);
                await EditionWalkthroughChecks.GoldRushAsync(latest);
                await BookReviewChecks.RunAsync(location);
                await CastRevisionChecks.RunAsync(latest);
                SharedReadingChecks.Run(latest);
                return 0;
            }
            if (args is ["--gold-rush-walkthrough", var goldRushPath])
            {
                await EditionWalkthroughChecks.GoldRushAsync(new BookCatalog(Path.GetFullPath(goldRushPath)));
                return 0;
            }
            if (args is ["--ensemble"])
            {
                var editions = new BookCatalog(FindBooks());
                await EnsembleChecks.RunAsync(editions);
                await GoldRushReaderChecks.RunAsync(editions);
                await EditionWalkthroughChecks.GoldRushAsync(editions);
                SharedReadingChecks.Run(editions);
                return 0;
            }
            if (args is ["--together", .. var sharedPaths] && sharedPaths.Length <= 1)
            {
                var editions = new BookCatalog(sharedPaths.Length == 0 ? FindBooks() : Path.GetFullPath(sharedPaths[0]));
                await SharedReadingChecks.CheckPickerAsync(editions);
                SharedReadingChecks.Run(editions);
                return 0;
            }
            if (args is ["--shared-storage", var sharedPath, var sharedPort] && int.TryParse(sharedPort, out var port))
            {
                await SharedReadingChecks.CheckStorageAsync(new BookCatalog(Path.GetFullPath(sharedPath)), port);
                return 0;
            }
            var booksPath = args.Length switch
            {
                0 => FindBooks(),
                1 => Path.GetFullPath(args[0]),
                _ => throw new ArgumentException("Expected zero arguments or the path to the books directory.")
            };
            var catalog = new BookCatalog(booksPath);
            var historical = IncludeGateChecks("LearnedScoringChecks, PersonalNotesChecks, StoryMemoryExperienceChecks, " +
                "DialogueChecks, TurnReplayChecks, StoryChecks, DirectorChecks, PersonalItemChecks, WorldDetourChecks, " +
                "RelationshipChecks, SceneAudioChecks, ReaderImageChecks, ProviderChecks, PersistenceChecks")
                ? HistoricalGoldRush(booksPath) : null;
            ChapterReplayChecks.Run();
            await ChapterJumpChecks.RunAsync();
            await CheckIntelligenceAsync();
            await CastRevisionChecks.RunAsync(catalog);
            await EnsembleChecks.RunAsync(catalog);
            SharedReadingChecks.Run(catalog);
            JournalNavigationChecks.Run();
            await ReadingRecoveryChecks.RunAsync();
            SituationChecks.Run();
            await SituationTimelineChecks.RunAsync();
            await SituationViewChecks.RunAsync();
            await SituationImportChecks.RunAsync();
            await ConditionLanguageChecks.RunAsync();
            await GenericDisclosureChecks.RunAsync();
            await MarkerInputChecks.RunAsync();
            await CustodyContinuityChecks.RunAsync();
            await LaunchChecksAsync();
            await PassageMediaChecks.CheckDisconnectAsync();
            PassageMediaChecks.Run();
            await ObservationQualityChecks.RunAsync();
            await IntentMatchChecks.RunAsync();
            await NaturalDialogueChecks.RunAsync();
            await ResolutionChecks.RunAsync();
            await LearnedScoringChecks.RunAsync(historical);
            await BroaderIntentChecks.RunAsync();
            await GroundedObservationChecks.RunAsync();
            await ConsequenceActionChecks.RunAsync();
            await HorizonChecks.RunAsync();
            await SemanticGraphChecks.RunAsync();
            await SocietyChecks.RunAsync();
            await NarrativeDepthChecks.RunAsync();
            await AgencyChecks.RunAsync();
            await AutonomousTrial.CheckAsync();
            await EvolvingWorldChecks.RunAsync();
            await ReanalysisChecks.RunAsync();
            await IncrementalSaveChecks.RunAsync(catalog);
            await MissingRuleChecks.RunAsync();
            await ActionGuidanceChecks.RunAsync();
            await InputModeChecks.RunAsync();
            await StepRevalidationChecks.RunAsync();
            await UnseenIntentChecks.RunAsync();
            await ExtendedIntentChecks.RunAsync();
            await UpgradeChecks.RunAsync();
            await LawChecks.RunAsync();
            await EmergentChecks.RunAsync();
            await SideSceneSafetyChecks.RunAsync();
            if (catalog.Latest.Any(book => book.Book.Id == "gold-rush"))
            {
                await GoldRushReaderChecks.RunAsync(catalog);
                await ShelfPresentationChecks.RunAsync(catalog);
                if (historical != null)
                {
                    await PersonalNotesChecks.RunAsync(historical);
                    await StoryMemoryExperienceChecks.RunAsync(historical);
                    await DialogueChecks.RunAsync(historical);
                    await TurnReplayChecks.RunAsync(historical);
                }
                await TurnReplayChecks.RecoveryAsync(catalog);
                await BookmarkChecks.RunAsync(catalog);
                await PassageResultsChecks.RunAsync(catalog);
                await TurnBudgetChecks.RunAsync(catalog);
            }
            await CompositionChecks.RunAsync();
            await BookStudioAnalysisChecks.RunAsync();
            await VoiceAnalysisChecks.RunAsync();
            await StudioCastingChecks.RunAsync();
            await CastEvidenceChecks.RunAsync();
            CharacterObservationChecks.Run();
            SceneItemUseChecks.Run();
            await ActionFeasibilityChecks.RunAsync();
            await CapabilityImportChecks.RunAsync();
            await WorldImportChecks.RunAsync();
            await WorldRuleChecks.RunAsync();
            await DevelopmentChecks.RunAsync();
            await DivergenceChecks.RunAsync();
            await SequenceAndVolumeChecks.RunAsync();
            ParticipationImportChecks.Run();
            await ReaderPlanningAsync();
            await ReaderContinuityAsync();
            await ReaderInteractionsAsync();
            await ReaderDiscoveryAsync();
            await StudioReviewAsync();
            await StudioConversationChecks.RunAsync();
            await StagedMailChecks.RunAsync();
            await IndependentConversationChecks.RunAsync();
            await OpenQuestionChecks.RunAsync();
            await OpportunityChecks.ChoiceTimingAsync();
            await ReadingReviewChecks.RunAsync();
            await ReaderRecallAsync();
            await ReaderDecisionsAsync();
            await RequestClarityAsync();
            await OpportunityChecks.DecisionAwarenessAsync();
            await SocialDynamicsChecks.RunAsync();
            await LivingWorldChecks.RunAsync();
            await AdaptiveMediaChecks.RunAsync();
            await ReaderIntentionChecks.RunAsync();
            await CinematicReadingChecks.RunAsync();
            await PreparedSpeechChecks.RunAsync();
            await CharacterRealityChecks.RunAsync();
            await AdaptiveRoutingChecks.RunAsync();
            await WritingQualityChecks.RunAsync();
            await WriterContextChecks.RunAsync();
            await LocalModelRoutingChecks.RunAsync();
            await NarrativeRecoveryChecks.RunAsync();
            await TransitionVoiceChecks.RunAsync();
            await DynamicProseChecks.Run();
            await ReadingGenerationChecks.RunAsync();
            await ManuscriptLightingChecks.RunAsync();
            await ReadingLightingChecks.RunAsync();
            await ImportQualityChecks.RunAsync();
            await BookChoiceChecks.RunAsync();
            ShelfComparisonChecks.Run();
            await PublicationReadinessChecks.RunAsync();
            await ProgressiveStudyChecks.RunAsync();
            await SeededVirtualReaderChecks.RunAsync();
            await ExtendedContinuityChecks.RunAsync();
            await VirtualReaderChecks.RunAsync(booksPath, catalog);
            await CommunicationChecks.RunAsync();
            await DialogueInputChecks.RunAsync();
            await PassageVoiceChecks.RunAsync(catalog);
            await ReadingSpeechChecks.RunAsync();
            await OpenRouterSpeechChecks.RunAsync();
            await LiteraryImportAsync();
            await StudioRecoveryChecks.RunAsync();
            PdfImportChecks.Run();
            await ApprovedArtworkChecks.RunAsync();
            await StudioCompilerChecks.RunAsync();
            if (catalog.Latest.Any(book => book.Book.Id == "gold-rush"))
                await BookReviewChecks.RunAsync(booksPath);
            CharacterAgencyChecks.Run();
            ParticipantAnalysisChecks.Run();
            await FullBookChecks.RunAsync();
            await PassageClaimChecks.RunAsync();
            await StoryDevelopmentChecks.RunAsync(catalog);
            await MaterialContinuityChecks.RunAsync();
            await WorldPreparationChecks.RunAsync();
            await SocialPreparationChecks.RunAsync();
            await HandoffPreparationChecks.RunAsync();
            await StudioArtChecks.RunAsync();
            await CatalogStorageChecks.RunAsync(booksPath, catalog);
            if (historical != null)
            {
                var published = historical.Current("gold-rush");
                StoryChecks.Run(published);
                StoryChecks.RunEnriched(published, HistoricalGoldRushPath(booksPath));
                await DirectorChecks.RunAsync(historical, published);
                if (published.Book.AllowIncidentalItems) await PersonalItemChecks.RunAsync(historical);
                WorldDetourChecks.Run(published);
                RelationshipChecks.RunGoldRush(published);
                await SceneAudioChecks.RunAsync(published);
                await ReaderImageChecks.RunAsync(historical);
                await ProviderChecks.RunAsync(published);
                await PersistenceChecks.RunAsync(historical, published);
            }
            if (catalog.Latest.Any(book => book.Book.Id == "gold-rush"))
            {
                await EditionWalkthroughChecks.GoldRushAsync(catalog);
                await SceneAudioChecks.RunAsync(catalog.Current("gold-rush"));
            }
            if (Directory.Exists(Path.Combine(booksPath, "the-last-beacon", "1.1.0")))
                EditionWalkthroughChecks.LastBeacon(catalog.Edition("the-last-beacon", "1.1.0"));
            await DynamicDetourChecks.RunAsync();
            await SceneContinuityChecks.RunAsync();
            await VoiceReadingChecks.RunAsync();
            await DetourContinuityChecks.RunAsync();
            await FullBookAmbienceChecks.RunAsync();
            await ReaderSoundChecks.RunAsync(catalog);
            await ImageAlternateChecks.RunAsync();
            await EnvironmentRequestChecks.RunAsync();
            await EnvironmentContinuityChecks.RunAsync();
            await ReaderIconChecks.RunAsync();
            await BookRatingChecks.RunAsync();
            ExperienceFeedbackChecks.Run();
            await StoryFormatChecks.RunAsync();
            await RelationshipChecks.RunAsync();
            await ModelSettingsChecks.RunAsync();
            Console.WriteLine(SkippedGateCases.Count == 0 ? "All Numa checks passed." : "All selected Numa checks passed.");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
        finally
        {
            if (SkippedGateCases.Count > 0)
                Console.WriteLine($"SKIPPED Nika {GoldRushEdition} snapshot cases ({GateSetting} unset): " +
                    string.Join(", ", SkippedGateCases));
        }
    }

    private static async Task AmbitionChecksAsync()
    {
        await AmbitionImportChecks.RunAsync();
        await AmbitionRuntimeChecks.RunAsync();
        await AmbitionDisplayChecks.RunAsync();
    }

    private static async Task LivingGoalChecksAsync()
    {
        await GoalRevisitChecks.RunAsync();
        await LivingGoalChecks.RunAsync();
        await GoalRevisitPlaytestChecks.RunAsync();
        await GoalRevisitDisplayChecks.RunAsync();
    }

    private static async Task DiscoveryChecksAsync()
    {
        await CausalDiscoveryChecks.RunAsync();
        await CausalSceneRecoveryChecks.RunAsync();
        await SplitEventChecks.RunAsync();
    }

    private static async Task FutureChecksAsync()
    {
        await DiscoveryChecksAsync();
        await EditorialAllowanceChecks.RunAsync();
        await EditorialOrchestrationChecks.RunAsync();
        await EditorialRoutingDisplayChecks.RunAsync();
        await CausalReadingChecks.RunAsync();
        await CausalDisplayChecks.RunAsync();
        await FutureGenerationChecks.RunAsync();
        await HistoryReactionChecks.RunAsync();
        await HistoryFuturePlaytestChecks.RunAsync();
        await FutureDisplayChecks.RunAsync();
        await HistoryReturnChecks.RunAsync();
    }

    private static async Task ConsequenceFirstAsync()
    {
        await PlannedDecisionChecks.RunAsync();
        await ConsequencePlanningChecks.RunAsync();
        await ConsequencePlanDisplayChecks.RunAsync();
    }

    private static async Task CharacterDecisionsAsync()
    {
        await ConsequenceFirstAsync();
        await PsychologyChecks.RunAsync();
        await InitiativePsychologyChecks.RunAsync();
        await AgencyPlaytestChecks.RunAsync();
        await ConsequenceEditingChecks.RunAsync();
    }

    private static async Task LiteraryImportAsync()
    {
        await FutureChecksAsync();
        await CharacterDecisionsAsync();
        await EditorialAccuracyChecks.RunAsync();
        await EvidenceGapChecks.RunAsync();
        await ChoiceRecoveryChecks.RunAsync();
        await WholeBookChecks.RunAsync();
        await IndexedReadingChecks.RunAsync();
        await EditorialQualityChecks.RunAsync();
        await SimulationChecksAsync();
        await LiteraryImportChecks.RunAsync();
        await SourceObserverChecks.RunAsync();
        await CharacterStudyChecks.RunAsync();
        await LiteraryWorldChecks.RunAsync();
        await ThreadPlaytestChecks.RunAsync();
        Console.WriteLine("Passed literary import and playtest checks.");
    }

    private static async Task SimulationChecksAsync()
    {
        ExperienceFeedbackChecks.Run();
        await SimulationReviewChecks.RunAsync();
        await AlternativeHistoryChecks.RunAsync();
        await CausalEventChecks.RunAsync();
        await ChapterPlanChecks.RunAsync();
        await HistoryScopeChecks.RunAsync();
        await ContinuationChecks.RunAsync();
        await ContinuationChecks.LongAsync();
        await PersonalIntentionChecks.RunAsync();
        OfflineConnectionChecks.Run();
        await MemoryReviewChecks.RunAsync();
        await MemoryConnectionChecks.RunAsync();
        await AutomaticLiteraryChecks.RunAsync();
        await BehaviorReadingChecks.RunAsync();
        await UnmarkedMemoryChecks.RunAsync();
        await PerspectiveChecks.RunAsync();
        await FocusedStudyChecks.RunAsync();
        await CharacterChallengeChecks.RunAsync();
        await CausalAssessmentChecks.RunAsync();
        await InfluenceStudyChecks.RunAsync();
        await InfluenceStudyChecks.DistanceAsync();
        await InfluenceDisplayChecks.RunAsync();
        await InitiativeDisplayChecks.RunAsync();
        await AllianceChecks.RunAsync();
        await RelayChecks.RunAsync();
        await InitiativeImportChecks.SharingAsync();
        await InitiativeImportChecks.RunAsync();
        await IndependentInitiativeChecks.RunAsync();
        await OutlookStudyChecks.RunAsync();
        await OutlookDisplayChecks.RunAsync();
        await CharacterOutlookChecks.RunAsync();
        await OutlookNotebookChecks.RunAsync();
        await SocialAwarenessChecks.RunAsync();
        await CharacterDebateDisplayChecks.RunAsync();
        await PerspectiveEvaluation.RunAsync();
        await PerspectiveRewriteChecks.RunAsync();
        await PerspectiveDisplayChecks.RunAsync();
        await PassageConnectionDisplayChecks.RunAsync();
        await LiteraryRecoveryChecks.RunAsync();
        await WorldRoutineChecks.RunAsync();
        await CharacterIntelligenceChecks.RunAsync();
    }

    internal static string FindBooks() => TestDataPath("NUMA_TEST_BOOKS", "books");

    internal static async Task LaunchChecksAsync()
    {
        ArchitectureChecks.Run();
        await UploadListChecks.RunAsync();
        await PublicTextChecks.RunAsync();
        await InternetArchiveChecks.RunAsync();
        await FreeBookChecks.RunAsync();
        CatalogStorageChecks.Cancellation();
        await CatalogRefreshChecks.RunAsync();
        await ReaderStartupChecks.RunAsync();
        await ReaderAccessChecks.RunAsync();
        MarketplaceChecks.Run();
    }

    internal static string TestEditionPath(string books, params string[] parts)
    {
        var relative = Path.Combine(parts);
        if (relative == Path.Combine("gold-rush", GoldRushEdition))
            return GateFolder.Value ?? throw new InvalidOperationException(
                $"This check requires the historical Nika {GoldRushEdition} route. Set {GateSetting} to its package folder.");
        var active = Path.Combine(books, relative);
        return File.Exists(Path.Combine(active, "book.json")) ? active : Fixture("editions", relative);
    }

    internal static string HistoricalGoldRushPath(string books) => TestEditionPath(books, "gold-rush", GoldRushEdition);
    private static BookCatalog HistoricalGoldRush(string booksPath) => new(HistoricalGoldRushPath(booksPath));

    internal static string LatestBookPath(string id, string? books = null) =>
        Environment.GetEnvironmentVariable("NUMA_TEST_EDITION") is { Length: > 0 } candidate &&
        new DirectoryInfo(candidate).Parent?.Name == id ? Path.GetFullPath(candidate) :
        Directory.EnumerateDirectories(Path.Combine(books ?? FindBooks(), id))
            .Where(d => Version.TryParse(Path.GetFileName(d), out _) && File.Exists(Path.Combine(d, "book.json")))
            .MaxBy(d => Version.Parse(Path.GetFileName(d))) ??
            throw new InvalidOperationException($"No numbered edition was found for '{id}'.");

    internal static string Fixture(params string[] parts) => Path.Combine([
        TestDataPath("NUMA_TEST_FIXTURES", "tests", "Numa.Checks", "Fixtures"), .. parts]);

    internal static string TestDataPath(string? variable, params string[] parts) =>
        variable is not null && Environment.GetEnvironmentVariable(variable) is { Length: > 0 } configured
            ? Path.GetFullPath(configured) : Path.Combine([NumaDataPaths.Root(AppContext.BaseDirectory), .. parts]);
}

internal static class Check
{
    internal static void That(bool value, string reason)
    {
        if (!value) throw new InvalidOperationException($"Check failed: {reason}");
    }

    internal static void Throws<T>(Action action, string reason) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new InvalidOperationException($"Expected {typeof(T).Name}: {reason}");
    }

    internal static async Task ThrowsAsync<T>(Func<Task> action, string reason) where T : Exception
    {
        try { await action(); }
        catch (T) { return; }
        throw new InvalidOperationException($"Expected {typeof(T).Name}: {reason}");
    }
}

