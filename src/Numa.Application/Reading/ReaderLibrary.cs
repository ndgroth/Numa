using System.Collections.Concurrent;
using System.Data.Common;
using System.Runtime.CompilerServices;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Components.Authorization;
using Numa.Core;

namespace Numa.Web.Services;

public sealed partial class ReaderLibrary(BookCatalog catalog, IReadingStore store, AuthenticationStateProvider identity, StoryWriter writer,
    MenuComposer menus, AiCreditAccess? creditAccess = null, ILocalActionInterpreter? localInterpreter = null,
    BookPromotions? promotions = null, IProfileEditionSource? profiles = null, IExchangeReader? exchangeReader = null,
    IConductReader? conductReader = null, ChapterPlanning? chapterPlanning = null, ArrivalCoordinator? arrivals = null,
    IWorkerHealthSource? workers=null)
{
    private sealed record PendingTurn(IReadingStore Store, string Owner, Guid ReadingId, TurnSubmission Submission, string? Request, bool PaidAi);
    private static readonly ConcurrentDictionary<PendingTurn, Lazy<Task<ReadingView>>> InFlight = new();
    private Action<ReadingStage>? Progress { get; init; }
    private StoredRun? KnownRun { get; init; }
    private ChoicePage? DisplayPage { get; init; }
    private bool SuppressExpansion { get; init; }
    // A view is an opaque server-issued capability. Two tabs, two revisions or
    // two accounts may share an edition and action IDs but never a queue.
    private ConditionalWeakTable<ReadingView,ReadingPreparation> Preparations { get; init; } = new();
    private ReadingPreparation? Preparation { get; init; }
    private string[]? DisplayedMenu { get; init; }

    // Load the same validated contacts for display and submission. A reload
    // retains the saved menu and never calls a model.
    private Task<PublishedBook> ForReadingAsync(PublishedBook book, CancellationToken token = default) =>
        profiles?.ForReadingAsync(book, token) ?? Task.FromResult(book);

    // Keep progress local to one operation. An older response can complete after
    // the reader has navigated to a different book in the same Blazor circuit.
    public ReaderLibrary WithProgress(Action<ReadingStage> report) =>
        new(catalog, store, identity, writer.WithProgress(report), menus, creditAccess, localInterpreter, promotions, profiles,
            exchangeReader, conductReader, chapterPlanning, arrivals,workers)
        { Progress = report, KnownRun = KnownRun, KnownArrival=KnownArrival, DisplayPage = DisplayPage, SuppressExpansion=SuppressExpansion,
            Preparations=Preparations, Preparation=Preparation, DisplayedMenu=DisplayedMenu };

    public ReaderLibrary WithSnapshot(ReadingView? view, ChoicePage? page = null,bool suppressExpansion=false,
        bool menuChoice=true) =>
        view?.Snapshot is not { } snapshot ? this :
        new(catalog, store, identity, writer, menus, creditAccess, localInterpreter, promotions, profiles,
            exchangeReader, conductReader, chapterPlanning, arrivals,workers)
        { Progress = Progress, KnownRun = snapshot, KnownArrival=view.Arrival, DisplayPage = page, SuppressExpansion=SuppressExpansion || suppressExpansion,
            Preparations=Preparations, Preparation=Preparations.GetOrCreateValue(view),
            DisplayedMenu=menuChoice && view.Personas.Count==0 && view.Choices.Count>=2 &&
                (view.ChoiceWindows==null || page!=null) && snapshot.Save.Moments[^1].Detour==null
                ? VisibleDecisions(view,page,page?.VisibleMask??15) : null };

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "BL0013", Justification = "Read the current principal at each operation boundary. No authentication state is cached by this service.")]
    public async Task<string> OwnerAsync()
    {
        var user = (await identity.GetAuthenticationStateAsync()).User;
        if (user.HasClaim("numa.account", "true"))
            return await ReaderSession.ActiveAccountIdAsync(user, store)
                ?? throw new InvalidOperationException("This session has expired. Sign in again.");
        return user.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? throw new InvalidOperationException("Open the shelf again to establish this browser’s reading profile.");
    }

    public IReadOnlyList<BookCard> Books() => Catalogue().Where(b => !b.CatalogueOnly).ToList();

    private async Task<HashSet<string>> RegisteredBooksAsync()
    {
        var included = catalog.Latest.Where(p => p.Metadata.IncludedWithAccount).Select(p => p.Book.Id).ToArray();
        return (await store.OwnedBookIdsAsync(await OwnerAsync(), included)).ToHashSet(StringComparer.Ordinal);
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "BL0013", Justification = "Read the current principal at the operation boundary; no authentication state is cached.")]
    public async Task<IReadOnlyList<BookCard>> BooksForReaderAsync()
    {
        var user = (await identity.GetAuthenticationStateAsync()).User;
        if (!user.HasClaim("numa.account", "true"))
        {
            var oldReadings = (await store.ListAsync(await OwnerAsync())).Select(run => run.BookId).ToHashSet(StringComparer.Ordinal);
            return Catalogue().Where(book => !book.CatalogueOnly || oldReadings.Contains(book.Id)).ToList();
        }
        var owned = await RegisteredBooksAsync();
        var cards = Catalogue().Where(book => owned.Contains(book.Id));
        if (store is not IUploadAccess access) return cards.ToList();
        var projects = await access.AuthorProjectsAsync(await OwnerAsync());
        return cards.Concat(catalog.PrivateBooks(projects.Uploads.Keys.ToHashSet(StringComparer.Ordinal)).Select(Card))
            .DistinctBy(b => b.Id).Select(book => WithStudio(book, projects)).OrderBy(b => b.Title).ToList();
    }

    private static BookCard WithStudio(BookCard book, AuthorProjects? projects)
    {
        if (projects is null) return book;
        if (book.Personal && projects.Uploads.TryGetValue(book.Id, out var id))
            return book with { StudioProjectId = id };
        return !book.Personal && projects.Catalogue.Contains(book.Id) ? book with { IsCatalogueAuthor = true } : book;
    }

    public IReadOnlyList<BookCard> Catalogue() => catalog.Latest.Select(Card).ToList();

    private static BookCard Card(PublishedBook p)
    {
        var picker = PovChoices.PickerScenario(p.Book);
        var hasPicker = picker != null || p.Book.StartScene == "choose-viewpoint";
        return new BookCard(p.Book.Id, p.Book.Title, p.Metadata.Author ?? p.Book.Author,
        p.Metadata.Description ?? p.Book.Description, p.AssetUrl(p.Book.Cover)!, p.Book.Edition,
        p.Book.Scenarios.Where(s => s.Scene != p.Book.StartScene && s.Id != picker &&
            (!hasPicker || !s.Id.StartsWith("as-", StringComparison.Ordinal))).Select(s => new ScenarioCard(s.Id, s.Title)).ToList(),
        p.AudienceAge, p.Metadata.Genres, p.Metadata.CountryRatings, p.Metadata.CatalogueOnly || p.Metadata.RequiresPurchase, p.Metadata.Sample,
        p.Metadata.PriceCents, p.Metadata.Currency, p.Metadata.Tagline)
        {
            Personal = p.UploadStatus is not null, Shareable = p.UploadStatus == "approved", PickerScenario = picker,
            BannerUrl = p.Metadata.Presentation?.Banner == true ? p.AssetUrl(p.Book.Cover) + "?preview=banner" : null,
            HasTrailer = p.Metadata.Presentation?.Trailer == true,
            HasAtmosphere = p.Metadata.Presentation?.Atmosphere == true,
            SampleText = p.Metadata.Presentation?.Sample,
            HasEditionTeaser = p.TeaserSlides.Count > 0,
            Teasers = p.PublicTeasers
        };
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "BL0013", Justification = "Read the current principal at the operation boundary; no authentication state is cached.")]
    public async Task<IReadOnlyList<BookCard>> CatalogueForReaderAsync()
    {
        var user = (await identity.GetAuthenticationStateAsync()).User;
        var owned = user.HasClaim("numa.account", "true")
            ? await RegisteredBooksAsync()
            : (await BooksForReaderAsync()).Select(book => book.Id).ToHashSet(StringComparer.Ordinal);
        var projects = user.HasClaim("numa.account", "true") && store is IUploadAccess access
            ? await access.AuthorProjectsAsync(await OwnerAsync()) : null;
        return Catalogue().Select(book => WithStudio(book with { CatalogueOnly = !owned.Contains(book.Id) }, projects)).ToList();
    }

    public bool AcceptsPromotion(string bookId) => promotions?.Available(catalog.Latest.FirstOrDefault(b => b.Book.Id == bookId)) == true;

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "BL0013", Justification = "Read the current principal at the operation boundary; no authentication state is cached.")]
    public async Task<PromotionRedemption> RedeemPromotionAsync(string bookId, string code, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var user = (await identity.GetAuthenticationStateAsync()).User;
        if (!user.HasClaim("numa.account", "true"))
            return PromotionRedemption.AccountRequired;
        var book = catalog.Latest.FirstOrDefault(book => book.Book.Id == bookId);
        if (book is null || promotions == null || !promotions.Available(book))
            return PromotionRedemption.BookUnavailable;
        if (!promotions.Matches(book, code)) return PromotionRedemption.InvalidCode;

        await store.GrantBookAsync(await OwnerAsync(), book.Book.Id, cancellationToken);
        return PromotionRedemption.Redeemed;
    }

    public Task<IReadOnlyDictionary<string, long>> BookOwnerCountsAsync() =>
        store.BookOwnerCountsAsync(catalog.Latest.Select(p => p.Book.Id).ToArray());
    public Task<IReadOnlyList<RatingDisplay>> RatingMatrixAsync() => store.RatingMatrixAsync();

    public async Task<IReadOnlyList<BookFeedback>> FeedbackAsync() =>
        await store.BookFeedbackAsync(await OwnerAsync(), catalog.Latest.Select(p => p.Book.Id).ToArray());

    public async Task SetFavoriteAsync(string bookId, bool favorite)
    {
        _ = catalog.Current(bookId);
        await store.SetBookFavoriteAsync(await OwnerAsync(), bookId, favorite);
    }

    public async Task SetRatingAsync(string bookId, int rating)
    {
        _ = catalog.Current(bookId);
        if (rating is < 1 or > 5) throw new ArgumentOutOfRangeException(nameof(rating));
        await store.SetBookRatingAsync(await OwnerAsync(), bookId, rating);
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "BL0013", Justification = "Read the current principal at the operation boundary; no authentication state is cached.")]
    public async Task ImportFavoritesAsync(IReadOnlyList<string> bookIds)
    {
        if ((await identity.GetAuthenticationStateAsync()).User.HasClaim("numa.account", "true")) return;
        var known = catalog.Latest.Select(p => p.Book.Id).ToHashSet(StringComparer.Ordinal);
        await store.ImportBookFavoritesAsync(await OwnerAsync(), bookIds.Where(known.Contains).Distinct(StringComparer.Ordinal).ToArray());
    }

    public Task<IReadOnlyDictionary<string, long>> ReviewCountsAsync() =>
        store.ReviewCountsAsync(catalog.Latest.Select(p => p.Book.Id).ToArray());

    public async Task<IReadOnlyList<BookReview>> ReviewsAsync(string bookId, int page)
    {
        _ = catalog.Current(bookId);
        if (page is < 0 or > 100000) throw new ArgumentOutOfRangeException(nameof(page));
        return await store.ReviewsAsync(await OwnerAsync(), bookId, page * 5, 5);
    }

    public async Task<BookReview?> OwnReviewAsync(string bookId)
    {
        _ = catalog.Current(bookId);
        return await store.OwnReviewAsync(await OwnerAsync(), bookId);
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "BL0013", Justification = "Read the current principal at the operation boundary; no authentication state is cached.")]
    public async Task SaveReviewAsync(string bookId, string text)
    {
        _ = catalog.Current(bookId);
        text = text.Trim();
        if (text.Length is < 1 or > 4000)
            throw new ArgumentException("Enter a review of up to 4,000 characters.");
        var principal = (await identity.GetAuthenticationStateAsync()).User;
        var owner = await OwnerAsync();
        var reviewer = principal.FindFirstValue(ClaimTypes.Name)?.Trim();
        if (string.IsNullOrEmpty(reviewer)) reviewer = "Reader";
        if (reviewer.Length > 80) reviewer = reviewer[..80];
        await store.SaveReviewAsync(owner, bookId, reviewer, text);
    }

    public async Task DeleteAsync(Guid id, CancellationToken token = default)
    {
        var owner = await OwnerAsync();
        if (arrivals != null) await arrivals.InterruptAsync(owner,id,int.MaxValue);
        await store.DeleteAsync(owner,id,token);
        chapterPlanning?.Forget(owner,id);
        if (creditAccess!=null)
        {
            await creditAccess.Executor.ForgetAsync(owner,id);
            creditAccess.ForgetReceipts(owner,id);
        }
    }

    public async Task<ReadingView> StartAsync(string bookId, string? scenario = null)
    {
        Progress?.Invoke(ReadingStage.Connecting);
        var owner = await OwnerAsync();
        var card = (await BooksForReaderAsync()).FirstOrDefault(book => book.Id == bookId)
            ?? throw new InvalidOperationException("This book is not in your bookshelf.");
        var book = catalog.Edition(card.Id, card.Edition);
        if (scenario is not null && book.Impact.ExcludesScenario(scenario))
            throw new InvalidOperationException("That character is unavailable here.");
        return await StartReadingAsync(owner, book, scenario);
    }

    private sealed record ContinueSeries : IAgentQuestion<Reading>;
    public async Task<ReadingView> ContinueVolumeAsync(Guid id, int revision)
    {
        Progress?.Invoke(ReadingStage.Loading);
        var owner = await OwnerAsync();
        revision=await BeforeMutationAsync(owner,id,revision);
        var row = await store.GetAsync(owner,id);
        CheckRevision(row,revision);
        var source = catalog.For(row.Save);
        if (row.Save.Moments[^1].Detour != null || source.Book.Volumes?.Next is not { } link ||
            !(await BooksForReaderAsync()).Any(card => card.Id == link.BookId))
            throw new InvalidOperationException("The next volume is unavailable on your bookshelf.");
        var next = catalog.Edition(link.BookId,link.Edition);
        if (!next.Public && (store is not IUploadAccess uploads || !await uploads.CanReadUploadAsync(owner,link.BookId)))
            throw new InvalidOperationException("The next volume is unavailable on your bookshelf.");
        var job=new ReadingJob(owner,id,row.Revision,source.Digest,Guid.NewGuid());
        using var bus=new AgentBus(job,creditAccess?.Executor.Activity,CancellationToken.None);
        bus.Handle<ContinueSeries,Reading>(AgentDirectory.ContinueSeries,
            (_,_,_)=>ValueTask.FromResult(VolumeContinuity.Continue(source.Book,row.Save.State,next.Book)));
        var state=await bus.AskAsync(AgentRole.Orchestrator,new ContinueSeries(),CancellationToken.None,row.Save.Moments[^1].Chapter);
        return await StartReadingAsync(owner, next, null, state, row.Save.DebugSourceId);
    }

    public async Task<ReadingView> PreviewUploadAsync(string bookId, string edition)
    {
        Progress?.Invoke(ReadingStage.Connecting);
        var owner = await OwnerAsync();
        var book = catalog.Edition(bookId,edition);
        if (book.UploadStatus != "pending" || store is not IUploadAccess access ||
            !await access.IsAdministratorAsync(owner) || !await access.CanReadUploadAsync(owner,bookId))
            throw new InvalidOperationException("This book is no longer available for review.");
        return await StartReadingAsync(owner,book,null);
    }

    private async Task<ReadingView> StartReadingAsync(string owner, PublishedBook published, string? scenario,
        Reading? continuation = null, Guid? debugSourceId = null)
    {
        using var activity = StoryMetrics.Start("reading-start");
        DescribeEdition(activity, published);
        Progress?.Invoke(ReadingStage.Opening);
        var state = continuation ?? published.StartReading(scenario);
        published = await ForReadingAsync(published);
        activity?.SetTag("reading", state.Id);
        var save = ReaderTurn.Open(published, state, await ChoicesAsync(published, state));
        return await SaveAsync(owner, published, save with { DebugSourceId = debugSourceId }, null);
    }

    private Task<List<ChoiceCard>> ChoicesAsync(PublishedBook book, Reading state) =>
        ChoicesAsync(book,state,null);

    private Task<List<ChoiceCard>> ChoicesAsync(PublishedBook book, Reading state, string? prompt)
    {
        Progress?.Invoke(ReadingStage.ChoosingActions);
        return menus.GenerateAsync(book,state,prompt);
    }

    private async Task<ReadingView> SaveAsync(string owner, PublishedBook book, SavedRun save, int? revision)
    {
        Progress?.Invoke(ReadingStage.Saving);
        var row = await store.WriteAsync(owner,book,save,revision);
        chapterPlanning?.Schedule(owner,book,row);
        return View(book,row);
    }

    public Task<ReadingView> GetAsync(Guid id) => LoadReadingAsync(id, opened: false);

    // Background reads, exports and prefetches must not reorder the shelf.
    public Task<ReadingView> OpenAsync(Guid id) => LoadReadingAsync(id, opened: true);

    private async Task<ReadingView> LoadReadingAsync(Guid id, bool opened)
    {
        using var activity = StoryMetrics.Start("reading-load")?.SetTag("reading", id).SetTag("opened", opened);
        Progress?.Invoke(ReadingStage.Loading);
        var owner = await OwnerAsync();
        var row = await store.GetAsync(owner, id, KnownRun);
        var book = await ForReadingAsync(catalog.For(row.Save));
        DescribeEdition(activity, book);
        activity?.SetTag("revision", row.Revision);
        var reading = await FollowArrivalAsync(owner,View(book,row));
        if (opened && store is IBookshelfStore shelf) await shelf.MarkOpenedAsync(owner, id);
        if (opened) chapterPlanning?.Schedule(owner,book,row);
        return reading;
    }

    public Task<ReadingView> ChooseAsync(Guid id, int revision, string actionId, Guid submissionId = default, int? sourcePart = null) =>
        AdvanceAsync(id, revision, actionId, null, submissionId,sourcePart:sourcePart);

    public Task<ReadingView> ChooseRelatedAsync(Guid id, int revision, ChoiceCard choice, Guid submissionId = default,
        int? sourcePart = null)
    {
        if (string.IsNullOrWhiteSpace(choice.Id) || string.IsNullOrWhiteSpace(choice.Label))
            throw new InvalidOperationException("Choose an available action.");
        return AdvanceAsync(id, revision, choice.Id, null, submissionId, sourcePart: sourcePart, relatedLabel: choice.Label);
    }

    public Task<ReadingView> ChoosePersonaAsync(Guid id, int revision, string actionId, Guid submissionId = default, int? sourcePart = null) =>
        AdvanceAsync(id, revision, actionId, null, submissionId, choosingPersona:true,sourcePart:sourcePart);

    public Task<ReadingView> InterveneAsync(Guid id,int revision,int afterParagraph,string actionId, Guid submissionId = default, int? sourcePart = null) =>
        AdvanceAsync(id,revision,actionId,null,submissionId,intervention:afterParagraph,sourcePart:sourcePart);

    public Task<ReadingView> CustomAsync(Guid id, int revision, string text, Guid submissionId = default, bool paidAi = false, int? sourcePart = null)
    {
        text = text.Trim();
        if (text.Length is 0 or > 600) throw new InvalidOperationException("Use 1–600 characters for your action.");
        return AdvanceAsync(id, revision, null, text, submissionId, paidAi: paidAi,sourcePart:sourcePart);
    }

    public Task<ReadingView> SpeakAsync(Guid id, int revision, string target, string words, Guid submissionId = default,
        string? mode = null, bool paidAi = false, int? sourcePart = null) =>
        AdvanceAsync(id,revision,null,words.Trim(),submissionId,dialogueTarget:target,dialogueMode:mode,paidAi:paidAi,sourcePart:sourcePart);

    public Task<ReadingView> ChangeEnvironmentAsync(Guid id, int revision, string request, Guid submissionId = default, bool paidAi = false, int? sourcePart = null) =>
        AdvanceAsync(id,revision,null,request.Trim(),submissionId,environment:true,paidAi:paidAi,sourcePart:sourcePart);

    private async Task<ReadingView> AdvanceAsync(Guid id, int revision, string? actionId, string? request, Guid submissionId, bool choosingPersona = false,
        string? dialogueTarget = null, int? intervention = null, string? dialogueMode = null, bool environment = false, bool paidAi = false,
        int? sourcePart = null, string? relatedLabel = null)
    {
        if (KnownRun?.Save.State.Id == id && KnownRun.Revision == revision)
            Preparation?.Select(id,revision,request == null && !choosingPersona && intervention == null && relatedLabel == null
                ? actionId : null);
        Progress?.Invoke(ReadingStage.Loading);
        var owner = await OwnerAsync();
        var submission = new TurnSubmission(submissionId, revision, actionId, choosingPersona, dialogueTarget, intervention)
            { DialogueMode = string.IsNullOrEmpty(dialogueMode) ? null : dialogueMode, ChangeEnvironment = environment,
                SourcePart=sourcePart, RelatedLabel = relatedLabel };
        if (paidAi && (creditAccess is null || request is null || submissionId == Guid.Empty))
            throw new AiCreditsException("Reload the reading to start a paid AI request.");
        if (submissionId == Guid.Empty) return await CommitAsync(owner,id,submission,request,paidAi);

        // Share only identical requests while the provider and store are working.
        // Once committed, the receipt in PostgreSQL handles retries across restarts.
        var key = new PendingTurn(store, owner, id, submission, request,paidAi);
        var pending = InFlight.GetOrAdd(key, _ => new(() => CommitAsync(owner,id,submission,request,paidAi)));
        try { return await pending.Value; }
        finally { InFlight.TryRemove(new KeyValuePair<PendingTurn, Lazy<Task<ReadingView>>>(key, pending)); }
    }

    private async Task<ReadingView> CommitAsync(string owner, Guid id, TurnSubmission submission, string? request, bool paidAi)
    {
        using var activity = StoryMetrics.Start("turn")?.SetTag("reading", id).SetTag("revision", submission.Revision)
            .SetTag("submission", submission.Id).SetTag("paidAi", paidAi)
            .SetTag("kind", submission.ChoosingPersona ? "viewpoint" : submission.ChangeEnvironment ? "environment" :
                submission.DialogueTarget is not null ? "dialogue" : request is null ? "prepared" : "custom");
        try
        {
            var result = await CommitTurnAsync(owner, id, submission, request, paidAi, activity);
            // CommitTurnAsync has released the foreground lease and credit scope.
            DispatchArrival(result);
            activity?.SetTag("resultRevision", result.Revision).SetTag("chapter", result.Chapter).SetTag("outcome",
                activity.GetTagItem("replayed") is true ? "replayed" : "committed");
            return result;
        }
        catch (Exception ex)
        {
            StoryMetrics.Fail(activity, ex);
            throw;
        }
    }

    private static void DescribeEdition(System.Diagnostics.Activity? activity, PublishedBook book)
    {
        if (book.Public) activity?.SetTag("book", book.Book.Id).SetTag("edition", book.Book.Edition);
    }

    private async Task<ReadingView> CommitTurnAsync(string owner, Guid id, TurnSubmission submission, string? request, bool paidAi,
        System.Diagnostics.Activity? activity)
    {
        var (token, revision, _, _, _, _) = submission;
        // Bookmarks and generation settings advance the storage revision but
        // preserve the last turn's receipt. Story turns replace or clear it.
        bool Committed(StoredRun run) => token != Guid.Empty && run.Revision > revision &&
            run.Save.LastSubmission == submission && run.Save.Moments[^1].Request == request;
        async Task<ReadingView> ReplayAsync(StoredRun run)
        {
            activity?.SetTag("replayed", true);
            var book = await ForReadingAsync(catalog.For(run.Save));
            chapterPlanning?.Schedule(owner,book,run);
            return await FollowArrivalAsync(owner,View(book,run));
        }

        revision=await BeforeMutationAsync(owner,id,revision);
        await using var turnLock = creditAccess is null ? null : await creditAccess.TryLockAsync(owner,id);
        if (creditAccess != null && turnLock == null)
        {
            // A retry can arrive while a confirmed review holds the lease.
            // It can read the original receipt, never issue a second turn.
            if (token != Guid.Empty && await store.GetAsync(owner,id) is { } saved && Committed(saved))
                return await ReplayAsync(saved);
            throw new InvalidOperationException("Another choice is being saved for this reading. Try again shortly.");
        }
        var row = await store.GetAsync(owner, id, KnownRun);
        if (Committed(row)) return await ReplayAsync(row);
        CheckRevision(row, revision);
        activity?.SetTag("generationMode", (row.Save.Generation ?? GenerationSettings.Authored).Mode.ToString());
        Progress?.Invoke(ReadingStage.CheckingKnowledge);
        var published = await ForReadingAsync(catalog.For(row.Save));
        DescribeEdition(activity, published);

        // The studio and saved histories retain every authored route. A fresh
        // reader choice, including an old menu button, must be on the current list.
        if (PovChoices.IsPicker(published.Book, published.Scene(row.Save.State.SceneId)) &&
            published.Impact.Openings is { Count: > 0 } openings &&
            !openings.Any(role => role.Action.Id == submission.ActionId))
            throw new InvalidOperationException("Choose an available viewpoint.");

        var kind = submission.ChangeEnvironment ? "environment" : request is null ? "prepared" : "custom";
        var stage = System.Diagnostics.Stopwatch.GetTimestamp();
        var decisionStarted=stage;
        void RecordStage(string name)
        {
            if (name != "start")
                StoryMetrics.TurnStages.Record(System.Diagnostics.Stopwatch.GetElapsedTime(stage).TotalMilliseconds,
                    new KeyValuePair<string,object?>("kind", kind), new("stage", name));
            stage = System.Diagnostics.Stopwatch.GetTimestamp();
        }

        var deferred = ArrivalWork.None;
        var accountVersion = -1;
        var job = new ReadingJob(owner,id,revision,published.Digest,
            submission.Id == Guid.Empty ? Guid.NewGuid() : submission.Id);
        var chapters=chapterPlanning==null ? null : await chapterPlanning.ForTurnAsync(job,published.Book,row.Save);
        var personal=creditAccess?.Learning is {} learning ? await learning.BeginTurnAsync(job,row.Save.State) : null;
        using var workScope = new ReadingWork(job,chapters,
            creditAccess?.Executor,row.Save.Generation?.Model,personal?.Engine);
        // A displayed menu can teach the general predictor even in authored
        // mode. Retain the pre-decision inputs without preparing any drafts.
        var voluntary=request==null && !submission.ChoosingPersona && submission.Intervention==null &&
            submission.RelatedLabel==null && submission.ActionId is {} choice && DisplayedMenu is {Length:>=2} shown &&
            KnownRun?.Revision==revision && KnownRun.Save.State.Id==id && KnownRun.Save.EditionDigest==published.Digest &&
            shown.Contains(choice) ? shown : null;
        var observed=voluntary!=null && row.Save.Generation?.PrepareChoices!=true && workScope.Predictions.Enabled(PredictionTask.Choice)
                ? PerformanceOptimizer.Prioritize(published.Book,row.Save.State,voluntary,workScope.Predictions,default,null,0,
                    context:PredictionDomain.For(published)).Candidates
                : null;
        var narrative=NarrativePredictions.BeforeTurn(published,row.Save,workScope.Predictions,voluntary);
        var (candidate, notice, reused) = await ResolveTurnAsync(owner, published, row.Save, submission, request, paidAi,
            RecordStage, (work,version) => { deferred |= work; accountVersion=version; });
        candidate=IntentionManager.Progress(published,candidate);
        if (candidate.Generation is {ReconcilePassages:true} && candidate.State.Revision==row.Save.State.Revision+1 &&
            candidate.State.Turns.LastOrDefault()?.Audit is {Changes.Count:>0} audit &&
            audit.Changes.Any(c=>c.Kind is "fact" or "item" or "situation" or "arc" or "event" or "branch") &&
            candidate.Moments[^1] is {Detour:null,ReadThrough:null})
        {
            using var bus=workScope.OpenAgents();
            bus.Handle<AssessTurn,ConsequenceAssessment>(AgentDirectory.AssessTurn, (_,_,ct)=>ValueTask.FromResult(
                    ConsequenceSimulator.Compare(published.Book,row.Save.State,candidate.State,ct)));
            var impact=await ReadingWork.OptionalAsync<ConsequenceAssessment?>("turn-impact",
                async ()=>await bus.AskAsync(AgentRole.Orchestrator,new AssessTurn()),null,default);
            if (impact!=null)
                candidate=candidate with {Moments=[..candidate.Moments.SkipLast(1),candidate.Moments[^1] with {Impact=impact}]};
        }
        if (published.Scene(candidate.State.SceneId).Ending)
            candidate=await ReadingWork.OptionalAsync("closing-review",
                ()=>EndingAgent.PrepareAsync(published,candidate),candidate,default);
        var snapshot = candidate with { LastSubmission = token == Guid.Empty ? null : submission,ReviewedOperation=null };
        deferred=ReadingOrchestrator.Plan(snapshot.Generation ?? GenerationSettings.Authored,deferred);
        var ticket=deferred!=ArrivalWork.None && notice==null
            ? new ArrivalReview(owner,submission,deferred,row.Save.State,accountVersion) : null;
        try
        {
            var result = await SaveArrivalAsync(owner,published,snapshot,revision,ticket);
            RecordStage("save");
            narrative?.AfterCommit(snapshot);
            if (request==null) ConfirmChoice(owner,published,snapshot,submission,reused,observed,
                (long)System.Diagnostics.Stopwatch.GetElapsedTime(decisionStarted).TotalMilliseconds,personal);
            personal?.Committed();
            return result with
            {
                GenerationNotice = notice ?? result.GenerationNotice,
                LongRequest=request is {Length:>160},
                Delivery = request != null ? TurnDelivery.Custom : !reused ? TurnDelivery.Choice :
                    workScope.WaitedForDraft ? TurnDelivery.Partial : TurnDelivery.Prepared
            };
        }
        catch (Exception ex) when (token != Guid.Empty && MayHaveCommitted(ex))
        {
            // The write may have succeeded before a timeout or been completed by another server.
            var stored = await store.GetAsync(owner, id);
            if (!Committed(stored)) throw;
            return await ReplayAsync(stored);
        }
    }

    private sealed record AssessTurn : IAgentQuestion<ConsequenceAssessment>;

    private static bool MayHaveCommitted(Exception error) =>
        error is InvalidOperationException or DbException or TimeoutException or IOException;

    public Task<ReadingView> BookmarkAsync(Guid id, int revision, int? expectedTurn = null) =>
        ChangeBookmarkAsync(id, revision, expectedTurn, target: null, saved: true);

    public Task<ReadingView> SetBookmarkAsync(Guid id, int revision, int expectedTurn, int target, bool saved) =>
        ChangeBookmarkAsync(id, revision, expectedTurn, target, saved);

    private async Task<ReadingView> ChangeBookmarkAsync(Guid id, int revision, int? expectedTurn, int? target, bool saved)
    {
        Progress?.Invoke(ReadingStage.Bookmarking);
        var owner = await OwnerAsync();
        revision=await BeforeMutationAsync(owner,id,revision);
        var row = await store.GetAsync(owner, id, KnownRun);
        var latest = row.Save.Moments.Count - 1;
        var index = target ?? latest;
        if (index < 0 || index > latest)
            throw new InvalidOperationException("That point is outside this reading.");

        // A retry can confirm the requested state only on the same displayed
        // turn, even when the bookmark belongs to a much earlier passage.
        bool Confirmed(StoredRun run) => expectedTurn is int head && revision >= 0 &&
            run.Revision - 1 == revision && run.Save.Moments.Count - 1 == head &&
            (run.Save.Bookmarks.BinarySearch(index) >= 0) == saved;

        if (Confirmed(row)) return View(await ForReadingAsync(catalog.For(row.Save)), row);
        CheckRevision(row, revision);
        if (expectedTurn is int turn && turn != latest)
            throw new InvalidOperationException("That passage is no longer current.");
        var book = await ForReadingAsync(catalog.For(row.Save));
        var position = row.Save.Bookmarks.BinarySearch(index);
        if ((position >= 0) == saved) return View(book, row);
        var marks = new List<int>(row.Save.Bookmarks);
        if (saved) marks.Insert(~position, index);
        else marks.RemoveAt(position);
        StoredRun result;
        try
        {
            result = await store.WriteAsync(owner, book, row.Save with { Bookmarks = marks }, revision);
        }
        catch (Exception ex) when (expectedTurn.HasValue && MayHaveCommitted(ex))
        {
            result = await store.GetAsync(owner, id);
            if (!Confirmed(result)) throw;
        }
        chapterPlanning?.Schedule(owner,book,result);
        return View(book, result);
    }

    public async Task<ReadingView> ForkAsync(Guid id, int turnIndex)
    {
        Progress?.Invoke(ReadingStage.Forking);
        var owner = await OwnerAsync();
        var original = (await store.GetAsync(owner, id)).Save;
        var book = await ForReadingAsync(catalog.For(original));
        var fork = ForkSnapshot(original, turnIndex);
        return await SaveAsync(owner,book,fork,null);
    }

    // Only ForkAsync persists this snapshot. Journal comparisons use the same
    // historical facts, pending events and viewpoint without creating a path.
    internal static SavedRun ForkSnapshot(SavedRun original, int turnIndex)
    {
        if (turnIndex < 0 || turnIndex >= original.Moments.Count)
            throw new InvalidOperationException("That point is outside this reading.");
        var moment = original.Moments[turnIndex];
        var profileEdits = original.State.ProfileEdits?.Where(p => p.EditRevision == null || p.EditRevision <= turnIndex).ToArray();
        var state = original.State with
        {
            Id = Guid.NewGuid(), Revision = turnIndex, SceneId = moment.SceneId, Minute = moment.Minute,
            ProfileEdits = profileEdits is { Length: > 0 } ? profileEdits : null,
            Facts = [.. moment.Facts], PersonalItems = [.. (moment.PersonalItems ?? [])],
            CharacterMemories = [.. (moment.CharacterMemories ?? [])], CharacterBeliefs = [.. (moment.CharacterBeliefs ?? [])],
            CharacterTraits = [.. (moment.CharacterTraits ?? [])],
            Events = StoryEvents.AtRevision(original.State,turnIndex),
            DevelopmentHistory = original.State.DevelopmentHistory.Where(d => d.Revision <= turnIndex).ToList(),
            SocialHistory = original.State.SocialHistory.Where(d => d.Revision <= turnIndex).ToList(),
            ExperienceHistory = original.State.ExperienceHistory.Where(d => d.Revision <= turnIndex).ToList(),
            Directives = original.State.Directives.Where(d => d.Revision <= turnIndex).ToList(),
            ClockHistory = original.State.ClockHistory.Where(d => d.Revision <= turnIndex).ToList(),
            Concepts = original.State.Concepts.Where(d => d.Revision <= turnIndex).ToList(),
            BodyHistory = original.State.BodyHistory.Where(d => d.Revision <= turnIndex).ToList(),
            Corrections = original.State.Corrections.Where(d => d.Revision <= turnIndex).ToList(),
            Additions = original.State.Additions.Where(a => a.Revision <= turnIndex).ToList(),
            Studies = original.State.Studies.Where(a => a.Revision <= turnIndex).ToList(),
            WorldHistory = original.State.WorldHistory.Where(e => e.Revision <= turnIndex).ToList(),
            Branch = ReadingWorld.BranchAt(original.State,turnIndex),
            Progress = original.State.Progress.Where(p => p.Revision <= turnIndex).ToList(),
            SituationHistory = original.State.SituationHistory.Where(entry => entry.Revision <= turnIndex).ToList(),
            Environment = StoryEnvironment.At(original.State,turnIndex),
            ItemConditions = WorldRules.ConditionsAt(original.State,turnIndex),
            Turns = original.State.Turns.Take(turnIndex).ToList()
        };
        state = ProfileTimeline.ForkObservations(original.State,state);
        var moments=original.Moments.Take(turnIndex+1).Select(m=>m.Expansion==null && m.Wording==null ? m :
            m with {Expansion=null,Wording=null}).ToList();
        moments[^1]=moments[^1] with {ReadThrough=null};
        return new SavedRun(state, original.EditionDigest, moments,
            original.Bookmarks.Where(i => i <= turnIndex).ToList(), original.State.Id, turnIndex)
            { DebugSourceId = original.DebugSourceId, Objectives=IntentionManager.Fork(original,turnIndex,state.Id) };
    }

    public static string Export(SavedRun save)
    {
        var draft = new StringBuilder();
        draft.AppendLine($"# Reading of {save.State.BookId}").AppendLine();
        draft.AppendLine($"Edition {save.State.Edition} · Reading {save.State.Id}").AppendLine();
        if (save.ParentId is Guid parent) draft.AppendLine($"Branched from {parent} at turn {save.ParentTurn}.").AppendLine();
        for (int i = 0; i < save.Moments.Count; i++)
        {
            var m = save.Moments[i];
            var turn = save.State.Turns.ElementAtOrDefault(i - 1);
            draft.AppendLine($"## {m.Title}").AppendLine();
            draft.AppendLine($"Chapter {m.Chapter} · {m.Location} · story minute {m.Minute} · {ExportSource(m, turn)} · turn {i}").AppendLine();
            draft.AppendLine(m.JournalText).AppendLine();
        }
        return draft.ToString();
    }

    private static string ExportSource(Moment moment, Turn? turn)
    {
        // Earlier saves tagged generated side scenes as "reader". Their saved detour
        // distinguishes them from a reader's own dialogue without rewriting the save.
        if (moment.Detour is not null) return "AI side scene";
        if (turn?.ActionId=="correct-reading") return "reader correction";
        if (turn?.ActionId == StoryEnvironment.ActionId) return "environment change";
        if (turn?.ActionId == "speak-to-character")
            return moment.Source == "ai" ? "reader dialogue + AI reply" : "reader dialogue";
        return moment.Source switch
        {
            "authored" => "edition",
            "ai" when turn is not null && turn.FromSceneId != turn.SceneId => "live AI prose + edition scene",
            "ai" => "live AI prose",
            _ => moment.Source
        };
    }

    private static void CheckRevision(StoredRun row, int expected)
    {
        if (row.Revision != expected) throw new InvalidOperationException("This reading changed in another tab. Refresh it before choosing again.");
    }

    private ReadingView View(PublishedBook published, StoredRun row)
    {
        var save = row.Save;
        var state = save.State;
        var scene = published.Scene(state.SceneId).At(state);
        var last = save.Moments[^1];
        var visible = ReadingContext.VisibleFacts(published.Book, scene, state);
        var history = new JournalProjection<HistoryCard>(save.Moments.Count, index =>
            HistoryCardFor(published.Book, save, index, state.Revision));
        IReadOnlyList<PersonaCard> roles = [];
        if (last.Detour is null && PovChoices.IsPicker(published.Book, scene))
        {
            var openings = published.Impact.Openings;
            var cards = openings
                .Select((role, index) => CardFor(role.Person, role.Action,
                    PovChoices.OpeningPortrait(published.Book, role.Person, role.Action)) with { BookOrder = index }).ToArray();
            // Distinguish routes before filtering or paging. Only use public cast
            // information here, since the destination has not been read yet.
            LabelRoutes(cards, i => published.Metadata.BaselineCastChapters?.GetValueOrDefault(openings[i].Person.Id)
                is { Length: > 0 } ? "Chapter route" : cards[i].Introduction.Role);
            roles = cards.OrderByDescending(card => published.ViewpointScore(openings[card.BookOrder].Person.Id)).ToArray();
        }
        static void LabelRoutes(PersonaCard[] cards, Func<int,string> label)
        {
            foreach (var group in Enumerable.Range(0,cards.Length).GroupBy(i => cards[i].Name,StringComparer.OrdinalIgnoreCase))
            {
                if (group.Count() < 2) continue;
                var labels = group.Select(label).ToArray();
                var distinct = labels.Distinct(StringComparer.OrdinalIgnoreCase).Count() == labels.Length;
                foreach (var (position, index) in group.Index())
                    cards[index] = cards[index] with { RouteLabel = distinct ? labels[position] : $"Route {position + 1}" };
            }
        }
        PersonaCard CardFor(StoryCharacter person, StoryAction action, string? portrait)
        {
            var coverage = published.Coverage(person.Id);
            return new(action.Id, person.Name, person.Aliases, published.AssetUrl(portrait, state.Id), coverage.Scenes)
            {
                Coverage = coverage, Introduction = published.Introduction(person),
                Depth=person.Id=="source-narrator" ? null : ViewpointDepth.For(published.Book,person.Id).Category,
                IsManuscript = person.Id == "source-narrator",
                StartingChapter = action.To is { } target ? published.Book.FindScene(target)?.Chapter ?? 0 : 0
            };
        }
        var passages = new JournalProjection<Lazy<IReadOnlyList<PassageBlock>>>(history.Count,
            index => new(() => PassageLayout.At(published.Book, save, index)));
        var contacts = ReaderDetours.Contacts(scene,state,last,published.Book);
        var contactModes = contacts.SelectMany(c => c.Modes).ToLookup(m => m.Id, StringComparer.Ordinal);
        var choices = last.Menu ?? MenuComposer.Local(published,state);
        if (published.Book.AuthorPolicy!=null && last.Detour==null &&
            (last.OfferedDetour is not {} offer || !ReaderDetours.Authorized(published.Book,scene,state,offer)))
            choices=choices.Where(c=>c.Id!=ReaderDetours.FollowDetour).ToList();
        if (roles.Count > 0)
            choices = choices.Where(choice => roles.Any(role => role.ActionId == choice.Id)).ToList();
        IReadOnlyList<StoryAction> liveChoices = [];
        ChoiceCard? continuation = null, rejoin = null;
        IReadOnlyList<PersonaCard> perspectives = [];
        if (last.Detour is null && roles.Count == 0 && !scene.Ending)
        {
            liveChoices = StoryEngine.Available(published.Book, state);
            var available = ReadingControls.AfterInterventions(scene, liveChoices);
            var ids = available.Select(a => a.Id).ToHashSet(StringComparer.Ordinal);
            // A character can have more than one encounter in the same chapter.
            // Merge duplicate links to the same destination only.
            var entries = SourceReading.SectionViewpoints(published.Book, scene)
                .Where(role => ids.Contains(role.Action.Id) && role.Person.Id != scene.ViewpointId)
                .DistinctBy(role => (role.Person.Id, role.Action.To))
                .OrderByDescending(role => published.ViewpointScore(role.Person.Id)).ToArray();
            var cards = entries.Select(role => CardFor(role.Person, role.Action,
                DialogueCast.Portrait(scene, state, role.Person.Id,
                    PovChoices.OpeningPortrait(published.Book, role.Person, role.Action)))).ToArray();
            LabelRoutes(cards, i => entries[i].Action.To is { } target && published.Scene(target).Insets is { Count: > 0 }
                ? "Illustrated visit" : "Chapter route");
            perspectives = cards;
            if (available.FirstOrDefault(ReadingControls.Continue) is { } move)
            {
                var targetScene = published.Scene(move.To!);
                var label = targetScene.Ending ? "Finish reading" :
                    $"Read chapter {published.Metadata.ChapterLabel(targetScene.Chapter)}";
                var caption = ReadingControls.ContinueLabel(move, available, label);
                continuation = new(move.Id, caption)
                {
                    Destination = new(targetScene.Chapter, targetScene.Ending, SkipsMemory: caption != label)
                };
            }
            if (available.FirstOrDefault(ReadingControls.Rejoin) is { } back)
            {
                var targetScene = published.Scene(back.To!);
                rejoin = new(back.Id, "Rejoin the complete book in the next section")
                {
                    Destination = new(targetScene.Chapter, targetScene.Ending)
                };
            }
            choices = MenuComposer.Decisions(published.Book, state, choices, available);
        }
        bool chapterPrompt = creditAccess != null && choices.Any(c => c.Id == ReaderDetours.ContinueChapter);
        if (chapterPrompt) choices = choices.Where(c => c.Id != ReaderDetours.ContinueChapter).ToList();
        if (last.Detour==null) LiteraryReview.Prepare(published,scene,choices);
        var surroundings = last.Detour is null
            ? WorldRules.Observations(scene, state).Concat(WorldRules.RouteDescriptions(published.Book, scene, state)).ToArray()
            : [];
        // A retracted or undisclosed report must not return as an ordinary
        // observation on the profile or Explore panel. Reuse the same review
        // on notebook open and leave it deferred when no recent report exists.
        var accounts = new Lazy<AccountReview.Entry[]>(() => last.Detour == null && roles.Count == 0
            ? AccountReview.Entries(published.Book, scene, state) : []);
        var recent = IncidentalActions.RecentMemories(scene, state).ToArray();
        var observations = published.Experiences(scene, state).Concat(surroundings)
            .Concat(recent.Where(m => !AccountReview.Covers(m)).Select(m => KnowledgeHistory.Describe(state, m)))
            .Concat(IncidentalActions.BeliefsFor(scene, state)).Concat(IncidentalActions.TraitsFor(scene, state)).ToArray();
        var reports = recent.Where(AccountReview.Covers)
            .Select(m => accounts.Value.FirstOrDefault(e => ReferenceEquals(e.Memory, m))?.Row.Text).OfType<string>();
        var portraits = PassageLayout.Portraits(published.Book, scene, save)
            .Select(p => new PortraitCard(p.Name, published.AssetUrl(p.File, state.Id)!)).ToArray();
        ActiveViewpoint? viewpoint = null;
        if (!PovChoices.IsPicker(published.Book, scene) && DialogueCast.Viewpoint(published.Book, scene) is { } actor)
        {
            // Match the exact scene appearance, even if a different member
            // of the cast shares a name. Keep the existing art access checks.
            var file = DialogueCast.Portrait(scene, state, actor.Id, actor.Portrait);
            var url = published.AssetUrl(file, state.Id);
            viewpoint = new(actor.Name, portraits.Any(p => p.Name == actor.Name && p.Url == url) ? url : null);
        }
        // A decision and the following opening can share one passage. Fetch
        // the prior scene title because the journal records the action label.
        var prior = save.Moments.Count > 1 ? save.Moments[^2] : null;
        var origin = prior is null ? null : published.Book.FindScene(prior.SceneId);
        var fromPicker = origin is not null && PovChoices.IsPicker(published.Book, origin);
        var opensChapter = roles.Count == 0 && last.Chapter > 0 && (prior?.Chapter != last.Chapter || fromPicker);
        var expansion=ExpansionPresentation.Present(published,save);
        var pattern=ReaderPattern.Learn(published.Book,state);
        return new(state.Id, row.Revision, state.BookId, published.Book.Title, last.Detour?.Title ?? scene.Title, last.Location, last.Chapter,
            state.Minute, published.AssetUrl(PassageLayout.CurrentIllustration(published,save),state.Id), scene.Ending || last.Detour?.Ending == true,
            last.Text.Split("\n\n", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            choices,
            visible.Where(f => f.Kind != "item").Select(f => f.Label)
                .Concat(observations).Concat(reports).ToList(),
            history,
            save.Bookmarks.Select(i => new BookmarkCard(i, save.Moments[i].Title)).ToList(),
            visible.Where(f => f.Kind == "item").Select(f => f.Label)
                .Concat(SceneObservation.AccessibleInventory(scene, state).Select(item =>
                    InventoryLabel(published.Book,scene,state,item))).ToList(), scene.ViewpointName)
        {
            Snapshot = row, ReadingEdition = published, Generation = save.Generation ?? GenerationSettings.Authored,
            Inherited=state.PreviousVolume?.Inherited is { } legacy ?
                visible.Where(f=>legacy.Contains(f.Id)).Select(f=>f.Label).ToArray() : [],
            Personas = roles, ChapterLabels = published.Metadata.ChapterLabels,
            AudienceAge=published.AudienceAge,
            ExpansionAvailable=ExpansionPresentation.Available(published),
            CanExpand=expansion.CanRequest, ExplicitPassage=expansion.Text,
            Interior=InteriorNote.For(published,save,state.Revision),
            PrivateAim=PrivateAimPreview.For(scene,liveChoices),
            Routine=AdaptationNote.Before(published,scene,state,liveChoices,last.Text),
            FirstImpression=scene.Interior is {Attention:{} focus} attention &&
                liveChoices.Any(a=>a.IsInterior && a.AttentionPath!=null) &&
                last.Text.Contains(attention.Cue,StringComparison.Ordinal)
                ? focus.Current(published.Book,scene,state,attention) : null,
            Treatments=ReadingTreatments.For(published,save),
            BriefPassage=scene.ContentNotice?.Summary is {} summary && last.Detour==null && last.Narration==null &&
                last.SourceOffset==null && last.ReadThrough==null && last.ChangedClaims is not {Count:>0} &&
                scene.ReplyReturn==null && published.Metadata.ChoiceWindows?.ContainsKey(scene.Id)!=true &&
                roles.Count==0 && state.Branch==null && ReadingWorld.Position(state)<0 &&
                scene.Interventions.Count==0 && last.Text==scene.Passage && last.ArrivalIndex==null &&
                (fromPicker || origin?.ContentNotice==null) && PassageSafety.AllowsBrief(published.Book,scene,state,summary)
                    ? summary : null,
            Participation = last.Detour == null && roles.Count == 0 ? ParticipationRules.Visible(scene, state) : null,
            Notices = new[] { fromPicker ? null : origin?.ContentNotice, scene.ContentNotice,
                expansion.Text==null ? null : ExpansionPresentation.Notice }
                .OfType<ContentNotice>().Select(note=>note with { Summary=null }).Distinct().ToArray(),
            TotalChapters = published.TotalChapters,
            Afterword=scene.Ending ? EndingAgent.Project(published,save) : null,
            Intentions=IntentionManager.Visible(published,save),
            CanManageIntentions=IntentionManager.CanManage(published.Book,scene,save),
            OpensChapter = opensChapter,
            // A navigation link already asked for the next chapter. Only an
            // actual choice needs a separate page for its consequence.
            Departure = opensChapter && !fromPicker && prior is { Chapter: > 0 } &&
                origin is not null && origin.ViewpointId == scene.ViewpointId &&
                !origin.Actions.Any(a => a.Id == state.Turns.LastOrDefault()?.ActionId && ReadingControls.PassageLink(a))
                ? new(prior.Chapter, prior.Detour?.Title ?? origin.Title, prior.Location) : null,
            Artwork = new ReadingArtwork(published, save, passages),
            Notes = new(() => ViewpointNotes.For(published, save, scene, visible, contacts, observations, accounts.Value)),
            Geography = published.Geography is not { Scenes.Count: > 0 } ? null :
                new(() => ReadingGeography.For(published, save, scene, viewpoint?.Name, contacts)),
            Context = ReadingContext.For(published, row, scene, visible),
            Relationships = visible.Where(f => f.Kind != "item" && f.Relationship is not null).Select(f => f.Label).ToArray(),
            Surroundings = surroundings,
            ViewpointId = scene.ViewpointId,
            Viewpoint = viewpoint,
            CanShowGeneratedImage = ReaderImagePlan.CanSee(published,save),
            UsesChapterNarration = last.Narration != null,
            Guidance=pattern.Guidance,Preference=state.Preference,Pattern=pattern,
            CorrectionTargets = last.Detour==null ? ReadingCorrections.Targets(published.Book,state).Take(32).ToArray() : [],
            Concepts = last.Detour==null ? ReadingConcepts.Visible(scene,state) : [],
            CanRequestChapter = chapterPrompt && AuthorialIntegrity.CanInventSequence(published.Book,scene),
            DecisionHints = DecisionHint.For(published, scene, state, choices, liveChoices, last.Detour),
            Connections = last.Connections ?? [],
            ChoiceWindows = ChoicePage.Project(published, save, liveChoices),
            Plans = ReaderPlans.For(published, save, liveChoices, choices),
            NextVolumeTitle = scene.Ending && last.Detour == null && published.Book.Volumes?.Next is { } next &&
                catalog.Latest.Any(p => p.Book.Id == next.BookId) &&
                catalog.Find(next) is { Public: true } target && VolumeContinuity.Connects(published.Book,state,target.Book)
                    ? target.Book.Title : null,
            Sequence = last.Sequence,
            Situations = Situations.Visible(published.Book,scene,state),
            // Only lay out journal entries when their page is opened.
            Passages = passages,
            Insets = PassageLayout.Insets(published, save),
            SourceSegments = last.Detour is null && scene.Interventions.Count>0 ? SourceReading.Segments(published,save,passages[^1].Value) : [],
            Contacts = contacts,
            Environment = state.Environment,
            CanChangeEnvironment = last.Detour is null && StoryEnvironment.Available(scene) &&
                (published.Book.AuthorPolicy==null || published.Book.AuthorPolicy.HistoricalChanges &&
                    !AuthorialIntegrity.Protected(published.Book,scene)) &&
                (state.Environment != null || ReaderIntentions.Freedom(state) != NarrativeFreedom.Faithful),
            CanPlan = last.Detour is null && !scene.Ending && scene.Id != "choose-viewpoint",
            SignalHelp = DialogueOption.SignalHelp(scene),
            AudibleSignalHelp = DialogueOption.SignalHelp(scene, audibleOnly: true),
            DialoguePartners = contacts.Where(p => p.CanSpeak).ToArray(),
            DialogueModes = CharacterDialogue.Modes(scene).Select(mode => contactModes[mode.Id])
                .Select(group => group.FirstOrDefault(m => m.SpokenReply) ??
                    group.FirstOrDefault(m => !m.AudibleOnly) ?? group.FirstOrDefault()).OfType<DialogueOption>().ToArray(),
            SectionPersonas = perspectives,
            ContinueReading = continuation,
            RejoinBook = rejoin,
            Portraits = portraits
        };
    }

    private static string InventoryLabel(BookEdition book,Scene scene,Reading state,PersonalItem item)
    {
        var conditions = new List<string>();
        if (PhysicalItems.Condition(book,state,item) == "stale") conditions.Add("stale");
        if (item.SourceId is { } id && WorldRules.CanSense(scene,scene.ViewpointId,"sight") &&
            WorldRules.ItemCondition(state,id) is { } condition && PassageSafety.Allows(book,scene,state,condition))
            conditions.Add(condition);
        return conditions.Count == 0 ? item.Name : $"{item.Name} ({string.Join(", ",conditions)})";
    }
}
