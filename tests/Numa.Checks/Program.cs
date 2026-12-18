using Microsoft.Extensions.Configuration;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class Program
{
    internal const string GoldRushEdition = "2.5.9";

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
        await DecisionJournalChecks.RunAsync();
        await PathComparisonChecks.RunAsync();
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
        await MatchedHistoryChecks.RunAsync();
    }

    private static async Task Format22Async()
    {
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
            if (args is ["--current-edition"])
            {
                var current = new BookCatalog(LatestBookPath("gold-rush"));
                await Reasoning20Checks.RunAsync();
                await Claim21Checks.RunAsync();
                await Cross22Checks.RunAsync();
                await ReadingContextChecks.RunAsync();
                await JournalPathChecks.RunAsync();
                await GoldRushReaderChecks.RunAsync(current);
                await EditionWalkthroughChecks.GoldRushAsync(current);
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
            if (args is ["--studio-conversations"])
            {
                await StudioConversationChecks.RunAsync();
                return 0;
            }
            if (args is ["--independent-conversations"])
            {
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
            if (args is ["--reader-decisions"])
            {
                await ReaderDecisionsAsync();
                await SourceInterventionChecks.RunAsync();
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
                await OpportunityChecks.DecisionAwarenessAsync();
                await SocialDynamicsChecks.RunAsync();
                await MatchedHistoryChecks.RunAsync();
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
            if (args is ["--release-gate", var releaseBooks])
            {
                await ReleaseCompatibilityChecks.RunAsync(releaseBooks);
                return 0;
            }
            if (args is ["--provider-accounting"])
            {
                await ProviderAccountingChecks.RunAsync();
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
                    await AiCreditChecks.RunAsync(database,connection,new BookCatalog(FindBooks()));
                    await BookDatabaseChecks.CheckManuscriptRecoveryAsync(database);
                    await BookDatabaseChecks.CheckPublishedPackageAsync(database,connection);
                }
                return 0;
            }
            if (args is ["--character-responses", .. var responsePaths] && responsePaths.Length <= 1)
            {
                EmotionalContinuityChecks.Run();
                await CharacterResponsesAsync();
                if (responsePaths is [string responsePath]) await GoldRushHistoryChecks.RunAsync(new BookCatalog(Path.GetFullPath(responsePath)));
                return 0;
            }
            if (args is ["--project-import"])
            {
                await BookProjectImportChecks.RunAsync();
                return 0;
            }
            if (args is ["--project-import", var projectFolder, .. var publishedPaths] && publishedPaths.Length <= 1)
            {
                var testEdition = publishedPaths is [var goldRushEdition] ? new BookCatalog(Path.GetFullPath(goldRushEdition)) : null;
                await BookProjectImportChecks.RunAsync(Path.GetFullPath(projectFolder), testEdition, publishedPaths.FirstOrDefault());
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
                await LearnedScoringChecks.RunAsync(new BookCatalog(books));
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
                await PersonalNotesChecks.RunAsync(new BookCatalog(Path.Combine(FindBooks(), "gold-rush", GoldRushEdition)));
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
                await DialogueChecks.RunAsync(new BookCatalog(FindBooks()));
                Console.WriteLine("Dialogue checks passed.");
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
                await SceneAudioChecks.RunAsync(library);
                await ReaderSoundChecks.RunAsync(library);
                return 0;
            }
            if (args is ["--scene-audio",var soundEdition])
            {
                await SceneAudioChecks.RunAsync(new BookCatalog(Path.GetFullPath(soundEdition)));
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
                await StoryMemoryExperienceChecks.RunAsync(new BookCatalog(FindBooks()), args.Length == 2);
                return 0;
            }
            if (args is ["--memory-experience", "--postgres"])
            {
                var connection = NumaLocalConnection.Resolve(new ConfigurationBuilder().AddEnvironmentVariables().Build(),
                    Environment.CurrentDirectory);
                await StoryMemoryVectorChecks.RunAsync(connection);
                await StoryMemoryExperienceChecks.RunAsync(new BookCatalog(Path.Combine(FindBooks(), "gold-rush")),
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
            await CheckIntelligenceAsync();
            await CastRevisionChecks.RunAsync(catalog);
            await EnsembleChecks.RunAsync(catalog);
            SharedReadingChecks.Run(catalog);
            SituationChecks.Run();
            await SituationTimelineChecks.RunAsync();
            await SituationViewChecks.RunAsync();
            await SituationImportChecks.RunAsync();
            await ConditionLanguageChecks.RunAsync();
            await GenericDisclosureChecks.RunAsync();
            await MarkerInputChecks.RunAsync();
            await CustodyContinuityChecks.RunAsync();
            await ReaderStartupChecks.RunAsync();
            await PassageMediaChecks.CheckDisconnectAsync();
            PassageMediaChecks.Run();
            await ObservationQualityChecks.RunAsync();
            await IntentMatchChecks.RunAsync();
            await NaturalDialogueChecks.RunAsync();
            await ResolutionChecks.RunAsync();
            await LearnedScoringChecks.RunAsync(catalog);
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
                await PersonalNotesChecks.RunAsync(catalog);
                await StoryMemoryExperienceChecks.RunAsync(catalog);
                await DialogueChecks.RunAsync(catalog);
                await TurnReplayChecks.RunAsync(catalog);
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
            await StudioConversationChecks.RunAsync();
            await IndependentConversationChecks.RunAsync();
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
            await NarrativeRecoveryChecks.RunAsync();
            await TransitionVoiceChecks.RunAsync();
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
            var published = catalog.Current("gold-rush");
            StoryChecks.Run(published);
            var enrichedPath = Path.Combine(booksPath, "gold-rush", published.Book.Edition);
            StoryChecks.RunEnriched(published, enrichedPath);
            await DirectorChecks.RunAsync(catalog, published);
            if (catalog.Latest.Any(b => b.Book.Id == "gold-rush" && b.Book.AllowIncidentalItems)) await PersonalItemChecks.RunAsync(catalog);
            if (catalog.Latest.Any(book => book.Book.Id == "gold-rush"))
            {
                WorldDetourChecks.Run(published);
                RelationshipChecks.RunGoldRush(published);
                await EditionWalkthroughChecks.GoldRushAsync(catalog);
            }
            if (Directory.Exists(Path.Combine(booksPath, "the-last-beacon", "1.1.0")))
                EditionWalkthroughChecks.LastBeacon(catalog.Edition("the-last-beacon", "1.1.0"));
            await DynamicDetourChecks.RunAsync();
            await SceneContinuityChecks.RunAsync();
            await VoiceReadingChecks.RunAsync();
            await DetourContinuityChecks.RunAsync();
            await FullBookAmbienceChecks.RunAsync();
            await SceneAudioChecks.RunAsync(catalog);
            await ReaderSoundChecks.RunAsync(catalog);
            await ReaderImageChecks.RunAsync(catalog);
            await ImageAlternateChecks.RunAsync();
            await EnvironmentRequestChecks.RunAsync();
            await EnvironmentContinuityChecks.RunAsync();
            await ReaderIconChecks.RunAsync();
            await BookRatingChecks.RunAsync();
            ExperienceFeedbackChecks.Run();
            await StoryFormatChecks.RunAsync();
            await RelationshipChecks.RunAsync();
            await ModelSettingsChecks.RunAsync();
            await ProviderChecks.RunAsync(published);
            await PersistenceChecks.RunAsync(catalog, published);
            Console.WriteLine("All Numa checks passed.");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
    }

    internal static string FindBooks() => TestDataPath("NUMA_TEST_BOOKS", "books");

    internal static string LatestBookPath(string id) =>
        Directory.EnumerateDirectories(Path.Combine(FindBooks(), id))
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

