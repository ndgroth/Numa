using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.BookStudio;

// The authoring model describes the visible world. The compiler decides which
// details become portable objects, shared places, surfaces and personal storage.
public static partial class WorldPreparation
{
    internal const string SourceFallback = "World review retained the existing scene: ";
    private sealed record Element(string Kind, string Name, string Description, string Basis, string Paragraph, string Quote,
        string? Identity = null, string? Holder = null, string? Surface = null,
        [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] string? WhenAbsent = null);
    private sealed record Plan(int Scene, List<Element> Elements, string? Reason = null,
        [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] List<CitedSituation>? Situations = null,
        [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] CitedCapabilities? Capabilities = null,
        [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] List<CitedItemUse>? ItemUses = null,
        [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] List<ProposedMethod>? Methods = null,
        [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] CitedSceneWorld? World = null,
        [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] List<ReaderPhrase>? Phrasings = null);
    private sealed record Report(List<Plan> Scenes);
    private sealed record Review(bool Accepted, string Reason,decimal[]? Readings = null,
        [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] bool[]? PhraseVerdicts = null,
        [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] bool[]? MethodVerdicts = null,
        [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] List<ProblemPart>? Issues = null);
    private sealed record Identity(string Id, string Kind, string Name, string? Holder, string Evidence)
    {
        [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
        public string? Place { get; init; }
        [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
        public string? Surface { get; init; }
    }
    private sealed record Work(int Index, AdaptedScene Scene, StudioCitations Source);

    internal static StudioDraft RestoreFallbackNotes(StudioDraft draft) => draft with
    {
        Scenes = draft.Scenes.Select(scene =>
        {
            if (scene?.ReviewFindings is not { Count: > 0 }) return scene!;
            var notes = scene.ReviewFindings.Where(finding => finding?.StartsWith(SourceFallback, StringComparison.Ordinal) == true).ToArray();
            return notes.Length == 0 ? scene : scene with
            {
                WorldPreparationNote = string.Join(" ", notes.Append(scene.WorldPreparationNote).Where(note => !string.IsNullOrWhiteSpace(note))),
                ReviewFindings = scene.ReviewFindings.Where(finding => !notes.Contains(finding,StringComparer.Ordinal)).ToList()
            };
        }).ToList()
    };

    public static async Task<StudioDraft> EnrichAsync(StudioDraft draft, ImportedBook source, IStoryProvider provider,
        string cache, IProgress<StudioProgress>? progress = null, CancellationToken token = default, bool refreshPrepared = false,
        bool deferStudyDetails = false, bool fallbackToSource = false)
    {
        var prepared = draft.Scenes.All(s => s.WorldPrepared) ? draft :
            await PrepareAsync(draft,source,provider,cache,progress,token,situationsOnly:false,deferStudyDetails,fallbackToSource);
        // A pre-upgrade checkpoint contains approved places and objects. Keep
        // those exact results and examine only the still-unreviewed dimensions.
        return (refreshPrepared || draft.Scenes.All(s => s.WorldPrepared)) && prepared.Scenes.Any(s => s.SituationEvidence is null)
            ? await PrepareAsync(prepared,source,provider,cache,progress,token,situationsOnly:true,deferStudyDetails,fallbackToSource)
            : prepared;
    }

    private static async Task<StudioDraft> PrepareAsync(StudioDraft draft, ImportedBook source, IStoryProvider provider,
        string cache, IProgress<StudioProgress>? progress, CancellationToken token, bool situationsOnly,
        bool deferStudyDetails, bool fallbackToSource)
    {
        var checkpoints = new StudioModelCalls(provider, Directory.CreateDirectory(cache).FullName);
        var inferred = situationsOnly ? null : PossessionAnalysis.Find(draft);
        var scenes = draft.Scenes.Select(s => inferred != null && inferred.TryGetValue((s.Viewpoint,s.Order),out var found)
            ? s with { Possessions = [..s.Possessions, ..found.Take(Math.Max(0,32-s.Possessions.Count))] }
            : s).ToArray();
        var names = draft.Cast.ToDictionary(c => c.Id, c => c.Name);
        var chapters = source.Chapters.ToDictionary(c => c.Number);
        var excerpts = new LiteraryExcerpts(source, draft.Literary);
        var previous = new Dictionary<string, Identity>(StringComparer.Ordinal);
        CapabilityPreparation.Context? context = null;
        SceneWorldPreparation.Routes? routes = null;
        var known = new Dictionary<(string Owner,string Key),CitedSituation>();
        var development = new Dictionary<(string Owner,string Key),DevelopmentTrack>();
        void RegisterDevelopment(AdaptedScene scene)
        {
            foreach (var (track,_,_) in scene.World?.Development ?? [])
                development.TryAdd((track.ActorId ?? scene.Viewpoint,track.Key),track);
        }
        static IEnumerable<Identity> ExistingIdentities(AdaptedScene scene)
        {
            if (scene.PlaceId is { } place)
                yield return new(place, "place", scene.Location, null, scene.Evidence.FirstOrDefault()?.Quote ?? "");
            foreach (var item in scene.Possessions)
                yield return new(item.Id, "held", item.Name, item.HolderId, item.Evidence.Quote);
            foreach (var prop in scene.Details.Where(d => d.PlacedItemId != null))
                yield return new(prop.PlacedItemId!, "prop", prop.Name, null, prop.Evidence[0].Quote)
                    { Place = scene.Location, Surface = prop.InitialSurface };
        }

        void RegisterExisting(AdaptedScene scene)
        {
            foreach (var entry in scene.SituationEvidence ?? [])
                known.TryAdd((scene.Viewpoint,entry.Key),entry);
            foreach (var item in ExistingIdentities(scene)) previous.TryAdd(item.Id, item);
        }

        object DevelopmentFor(Work w) => new
        {
            scene=w.Index,
            previous=development.Where(p=>p.Key.Owner == w.Scene.Viewpoint &&
                p.Value.EquipmentId == null && p.Value.Condition == null).TakeLast(12)
                .Select(p=>new { p.Value.Key,p.Value.Kind,p.Value.Initial,p.Value.Threshold }).ToArray(),
            observers=w.Scene.Participants.Where(p=>p.ObservesActions).Select(p=>p.PersonId).Take(20)
        };

        var pending = scenes.Select((s,i) => (Scene:s, Index:i)).OrderBy(x => x.Scene.Chapter)
            .ThenBy(x => x.Scene.Order).GroupBy(x => x.Scene.Chapter);
        int completed = scenes.Count(s => situationsOnly ? s.SituationEvidence is not null : s.WorldPrepared);
        foreach (var group in pending)
        {
            token.ThrowIfCancellationRequested();
            var chapter = chapters[group.Key];
            var anchors = excerpts.In(chapter).Where(a => a.WorldFocus != null).ToArray();
            var localAnchors = anchors.ToLookup(a => a.Paragraph.Id, StringComparer.Ordinal);
            var calls = checkpoints.ForRevision(source.RevisionReviewKeys?.GetValueOrDefault(chapter.Number));
            var indices = chapter.Paragraphs.Select((p,i) => (p.Id,i)).ToDictionary(x => x.Id, x => x.i);
            foreach (var batch in group.Chunk(3))
            {
                var work = batch.Where(x=>situationsOnly ? x.Scene.SituationEvidence is null : !x.Scene.WorldPrepared)
                    .Select(x => new Work(x.Index, x.Scene, Excerpts(x.Scene, chapter, indices))).ToArray();
                if (work.Length==0)
                {
                    foreach (var x in batch)
                    {
                        RegisterExisting(x.Scene);
                        RegisterDevelopment(x.Scene);
                    }
                    continue;
                }
                progress?.Report(new("Preparing the world", completed, scenes.Length, $"Checking persistent details in section {chapter.Number}."));
                // Reconstruct old cache keys without committing information from later scenes.
                var identities = PreviousFor(work, previous.Values.Concat(batch.SelectMany(x => ExistingIdentities(x.Scene)))
                    .DistinctBy(item => item.Id));
                var batchMeasures = batch.SelectMany(x => (x.Scene.SituationEvidence ?? [])
                    .Select(entry => new KeyValuePair<(string Owner,string Key),CitedSituation>((x.Scene.Viewpoint,entry.Key), entry)));

                object SceneFor(Work w)
                {
                    var scene = new
                    {
                        scene = w.Index, w.Scene.Chapter, viewpoint = w.Scene.Viewpoint, location = w.Scene.Location,
                        people = w.Scene.Present.Append(w.Scene.Viewpoint).Distinct().Select(id => new { id, name = names[id] }),
                        focus = Clip(w.Scene.Passage, 580), source = w.Source.Paragraphs,
                        existing = w.Scene.Details.Select(d => new { d.Kind, d.Name, d.Basis }).Take(20),
                        held = w.Scene.Possessions, w.Scene.PlaceId, w.Scene.Surfaces, w.Scene.Containers
                    };
                    var reviewFocus = ProjectEvidence(source, w.Scene.Chapter, w.Source, localAnchors);
                    return reviewFocus.Length == 0 ? scene : new
                    {
                        scene.scene, scene.Chapter, scene.viewpoint, scene.location, scene.people, scene.focus, scene.source,
                        scene.existing, scene.held, scene.PlaceId, scene.Surfaces, scene.Containers,
                        reviewFocus
                    };
                }
                var world = new
                {
                    period = draft.Setting.Period, constraints = draft.Setting.Constraints, excluded = draft.Setting.ExcludedTerms,
                    identities, scenes = work.Select(SceneFor)
                };
                var samples = work.Any(w => w.Scene.Viewpoint == FullBookCompiler.BaselineId)
                    ? SituationExcerpts(chapter, anchors) : [];
                object SituationFor(Work w, bool legacy) => new
                {
                    scene = w.Index, situationsOnly,
                    section = w.Scene.Viewpoint == FullBookCompiler.BaselineId ? samples : [],
                    choices = w.Scene.Viewpoint == FullBookCompiler.BaselineId ? [] :
                        w.Scene.Choices.Take(8).Select((c,i) => new { choice=i, c.Label, outcome=Clip(c.Outcome,600) }),
                    previous = excerpts.PriorSituations(known.Concat(legacy ? batchMeasures : []).DistinctBy(pair => pair.Key)
                        .Where(pair => pair.Key.Owner == w.Scene.Viewpoint).Select(pair => pair.Value),
                        anchors, w.Source, w.Scene.Viewpoint == FullBookCompiler.BaselineId ? samples : [])
                        .Select(entry => new { entry.Key,entry.Label,entry.Kind,entry.Unit,entry.CounterpartyId,
                            entry.Minimum,entry.Maximum })
                };
                var situationContext = work.Where(w => w.Scene.SituationEvidence is null).Select(w => SituationFor(w, true)).ToArray();
                // Preserve both the exact prompt and the input shape used by
                // older proposal and independent-review checkpoints.
                var previousPrompt = situationsOnly ? null : PreviousPrompts.FirstOrDefault(prompt =>
                    calls.HasCheckpoint("world preparation",StoryTask.Reasoning,prompt,world));
                var includeSituations = previousPrompt is null && situationContext.Length > 0;
                object input = includeSituations
                    ? new { world.period,world.constraints,world.excluded,world.identities,world.scenes,situationContext }
                    : world;
                var instructions = previousPrompt ?? (includeSituations ? Instructions + "\n" + SituationPreparation.Instructions : Instructions);
                var agency = !situationsOnly && previousPrompt is null && work.Any(w => w.Scene.Viewpoint != FullBookCompiler.BaselineId) &&
                    !calls.HasCheckpoint("world preparation",StoryTask.Reasoning,instructions,input);
                SceneWorldPreparation.Routes? offeredRoutes = null;
                if (agency)
                {
                    context ??= new(draft,source);
                    var capabilityContext = work.Where(w => w.Scene.Viewpoint != FullBookCompiler.BaselineId)
                        .Select(w => context.For(w.Index,w.Scene)).ToArray();
                    input = new { world.period,world.constraints,world.excluded,world.identities,world.scenes,
                        situationContext,capabilityContext };
                    instructions += CapabilityPreparation.Instructions;
                    if (work.Any(w => w.Scene.Viewpoint != FullBookCompiler.BaselineId && w.Scene.World == null) &&
                        !calls.HasCheckpoint("world preparation",StoryTask.Reasoning,instructions,input))
                    {
                        offeredRoutes = routes ??= new(draft);
                        var worldContext = work.Where(w => w.Scene.Viewpoint != FullBookCompiler.BaselineId && w.Scene.World == null)
                            .Select(w => offeredRoutes.Offer(w.Index,w.Scene)).ToArray();
                        input = new { world.period,world.constraints,world.excluded,world.identities,world.scenes,
                            situationContext,capabilityContext,worldContext };
                        instructions += SceneWorldPreparation.Instructions;
                        if (!calls.HasCheckpoint("world preparation",StoryTask.Reasoning,instructions,input))
                        {
                            var developmentContext = work.Where(w => w.Scene.Viewpoint != FullBookCompiler.BaselineId && w.Scene.World == null)
                                .Select(DevelopmentFor).ToArray();
                            input = new { world.period,world.constraints,world.excluded,world.identities,world.scenes,
                                situationContext,capabilityContext,worldContext,developmentContext };
                            instructions += CitedSceneWorld.DevelopmentInstructions;
                            if (!calls.HasCheckpoint("world preparation",StoryTask.Reasoning,instructions,input))
                                instructions += CitedSceneWorld.LawInstructions;
                            if (!calls.HasCheckpoint("world preparation",StoryTask.Reasoning,instructions,input))
                                instructions += CitedSceneWorld.SocialInstructions;
                            if (!calls.HasCheckpoint("world preparation",StoryTask.Reasoning,instructions,input))
                                instructions += CitedSceneWorld.RealityInstructions;
                            if (!calls.HasCheckpoint("world preparation",StoryTask.Reasoning,instructions,input))
                                instructions += BodyInstructions;
                        }
                    }
                }
                if (deferStudyDetails && !situationsOnly && previousPrompt == null &&
                    !calls.HasCheckpoint("world preparation",StoryTask.Reasoning,instructions,input))
                    instructions += DeferredStudyInstructions;
                if (offeredRoutes!=null && !calls.HasCheckpoint("world preparation",StoryTask.Reasoning,instructions,input))
                    instructions+=ReaderPhrase.Instructions;
                if (offeredRoutes!=null && !calls.HasCheckpoint("world preparation",StoryTask.Reasoning,instructions,input))
                    instructions+=RuleCoverage.Instructions;
                var offerMethods = agency && !calls.HasCheckpoint("world preparation", StoryTask.Reasoning, instructions, input);
                if (offerMethods)
                {
                    instructions += MethodInstructions;
                    input = MethodContext(input, work);
                }
                if (draft.Literary != null && includeSituations && work.Any(w => OfferRoutine(w.Scene)) &&
                    !calls.HasCheckpoint("world preparation",StoryTask.Reasoning,instructions,input))
                    instructions += SituationPreparation.RoutineInstructions;
                var fallback = fallbackToSource ? await calls.ReadRejectionAsync("world preparation",StoryTask.Reasoning,instructions,input,token) : null;
                // Resume existing batch checkpoints with their original payload and identities.
                // New imports isolate the source, retries and approvals of each viewpoint.
                if (fallbackToSource && fallback is null && !calls.HasCheckpoint("world preparation", StoryTask.Reasoning, instructions, input))
                {
                    foreach (var candidate in batch)
                    {
                        token.ThrowIfCancellationRequested();
                        RegisterExisting(candidate.Scene);
                        if (Array.Find(work, w => w.Index == candidate.Index) is not { } item)
                        {
                            RegisterDevelopment(candidate.Scene);
                            continue;
                        }
                        var local = item with { Source = CurrentEvidence(item.Scene, chapter, indices) };
                        var register = LocalIdentities(local, previous.Values);
                        var character = local.Scene.Viewpoint != FullBookCompiler.BaselineId;
                        var allowRules = character && !situationsOnly && local.Scene.World is null;
                        object request = new
                        {
                            world.period, world.constraints, world.excluded,
                            identities = register.Select(i => new { i.Id, i.Kind, i.Name, i.Holder, i.Place, i.Surface }),
                            scenes = new[] { SceneFor(local) },
                            situationContext = local.Scene.SituationEvidence is null ? new[] { SituationFor(local, false) } : [],
                            capabilityContext = character && !situationsOnly ? new[] { context!.For(local.Index, local.Scene) } : [],
                            worldContext = allowRules ? new[] { offeredRoutes!.Offer(local.Index, local.Scene) } : [],
                            developmentContext = allowRules ? new[] { DevelopmentFor(local) } : []
                        };
                        var prompt = SceneInstructions(local.Scene, situationsOnly, deferStudyDetails);
                        var focus = ProjectEvidence(source, local.Scene.Chapter, local.Source, localAnchors);
                        if (focus.Length > 0)
                            prompt += "\nUse reviewFocus to inspect the cited local source spans for the named issues.";
                        if (allowRules && focus.Length > 0 && local.Source.Paragraphs.Any(p =>
                            localAnchors[p.Id].Any(a => a.Reference(p) != null)))
                            prompt += """

                                Check what local rules, institutions and routines permit here. Connect them to a cited
                                place, time, person or object, and look for another way to pursue an existing goal.
                                Where an actual condition governs a supplied choice, flag a study of the relevant rule.
                                Use lore for background customs and a situation for a changing limit. A remembered
                                rule or attributed claim does not by itself establish access or current custody.
                                """;
                        var localMethods = character && !situationsOnly &&
                            !calls.HasCheckpoint(SceneStage, StoryTask.Reasoning, prompt, request);
                        if (localMethods)
                        {
                            prompt += MethodInstructions;
                            request = MethodContext(request, [local]);
                        }
                        if (draft.Literary != null && OfferRoutine(local.Scene) &&
                            !calls.HasCheckpoint(SceneStage,StoryTask.Reasoning,prompt,request))
                            prompt += SituationPreparation.RoutineInstructions;
                        void CheckPlan(Plan plan) => Validate(new([plan]), [local], register,
                            draft.Setting.ExcludedTerms, false, known, chapter, indices, samples, offeredRoutes, development,
                            localMethods ? names : null);
                        if (situationsOnly && !provider.Enabled &&
                            !calls.HasCheckpoint(SceneStage, StoryTask.Reasoning, prompt, request) &&
                            !calls.HasCheckpoint(SceneStage + " source fallback", StoryTask.Reasoning, prompt, request))
                            continue;
                        var result = await PrepareSceneAsync(calls, provider, local, request, prompt, CheckPlan, situationsOnly, token);
                        var updated = result.Plan is null ? Retain(item.Scene, result.Note!) :
                            situationsOnly ? item.Scene with { SituationEvidence = result.Plan.Situations ?? [] } :
                            Apply(local, result.Plan, previous, new(StringComparer.Ordinal));
                        if (result.Plan != null)
                        {
                            updated = updated with
                            {
                                SituationEvidence = updated.SituationEvidence ?? [],
                                WorldPreparationNote = result.Note ?? updated.WorldPreparationNote
                            };
                            if (!situationsOnly && result.Plan.Phrasings is { Count: > 0 } phrases)
                                updated = ReaderPhrase.Attach(updated, phrases);
                        }
                        scenes[item.Index] = updated;
                        RegisterExisting(updated);
                        RegisterDevelopment(updated);
                        completed++;
                    }
                    continue;
                }
                foreach (var x in batch) RegisterExisting(x.Scene);
                if (situationsOnly && !provider.Enabled && !calls.HasCheckpoint("world preparation",StoryTask.Reasoning,instructions,input))
                    continue;
                var rejected = false;
                try
                {
                    object request = input;
                    const int reviewAttempts = 3;
                    for (var attempt = 0; fallback is null && attempt < reviewAttempts; attempt++)
                    {
                        var plans = await calls.ReadAsync<Report>("world preparation", StoryTask.Reasoning, instructions, request,
                            report => Validate(report,work,identities,draft.Setting.ExcludedTerms,instructions==LegacyInstructions,
                                known,chapter,indices,samples,offeredRoutes,development,
                                offerMethods ? names : null), token,
                            maxTokens:Math.Min(4096,((includeSituations ? 1250 : 900)+(agency ? 400 : 0)+(offeredRoutes == null ? 0 : 600))*work.Length));
                        var review = await ReviewAsync(calls, input, plans, false, token);
                        var phraseCount = plans.Scenes.Sum(s => s.Phrasings?.Count ?? 0);
                        if (review.Accepted)
                        {
                            plans = ApprovedMethods(plans, review);
                            // Missing or incomplete verdicts discard the optional synonyms only.
                            // Consume verdicts in report order, before reordering by scene ID.
                            var approved=new Dictionary<int,List<ReaderPhrase>>();
                            if (phraseCount>0 && review.PhraseVerdicts?.Length==phraseCount)
                            {
                                int verdict=0;
                                foreach (var scenePlan in plans.Scenes)
                                    approved[scenePlan.Scene]=scenePlan.Phrasings?.Where(p=>review.PhraseVerdicts[verdict++]).ToList() ?? [];
                            }
                            var localIds = new Dictionary<string,string>(StringComparer.Ordinal);
                            foreach (var w in work)
                            {
                                var plan = plans.Scenes.Single(s => s.Scene == w.Index);
                                var updated = situationsOnly ? w.Scene : Apply(w,plan,previous,localIds);
                                if (!situationsOnly && approved.TryGetValue(w.Index,out var alternatives))
                                    updated=ReaderPhrase.Attach(updated,alternatives);
                                scenes[w.Index] = includeSituations && updated.SituationEvidence is null
                                    ? updated with { SituationEvidence=plan.Situations ?? [] } : updated;
                                foreach (var entry in plan.Situations ?? []) known.TryAdd((w.Scene.Viewpoint,entry.Key),entry);
                            }
                            break;
                        }
                        var reason = Clip(review.Reason, 500);
                        if (attempt == reviewAttempts - 1)
                        {
                            calls.ForgetCheckpoint("world preparation",StoryTask.Reasoning,instructions,request);
                            rejected = true;
                            throw new InvalidDataException($"Section {chapter.Number} needs world preparation review. {reason}");
                        }
                        request = new { input, proposed = plans, correction = reason };
                    }
                }
                catch (InvalidDataException error) when (fallbackToSource && provider.Enabled &&
                    (rejected || StudioModelCalls.IsInvalidReply(error)))
                {
                    fallback = Clip(error.Message, 500);
                    await calls.SaveRejectionAsync("world preparation",StoryTask.Reasoning,instructions,input,fallback,token);
                }
                if (fallback is not null)
                {
                    foreach (var w in work)
                    {
                        scenes[w.Index] = Retain(scenes[w.Index], fallback);
                    }
                }
                foreach (var x in batch) RegisterDevelopment(scenes[x.Index]);
                completed += work.Length;
            }
            if (!situationsOnly)
            {
                context ??= new(draft,source);
                foreach (var item in group) context.Remember(scenes[item.Index]);
            }
        }
        progress?.Report(new("Physical world prepared",completed,scenes.Length,"Reviewed details are available for continuity planning."));
        return draft with { Scenes = scenes.ToList() };
    }

    private static bool OfferRoutine(AdaptedScene scene) =>
        scene.Viewpoint != FullBookCompiler.BaselineId && scene.SituationEvidence == null &&
        scene.Present.Any(p => p != scene.Viewpoint) && scene.Passage.Any(char.IsDigit);

    internal sealed record ProjectReviewFocus(string Focus, string Evidence);

    internal static ProjectReviewFocus[] ProjectEvidence(ImportedBook source, int chapter, StudioCitations local,
        ILookup<string, LiteraryExcerpts.Anchor>? anchors = null)
    {
        var hints = source.WorldHints?.GetValueOrDefault(chapter) ?? [];
        var supplied = from paragraph in local.Paragraphs
                       from span in paragraph.Spans
                       from hint in hints
                       where BookProjectImporter.ContainsPhrase(span.Text, hint.Quote)
                       select new ProjectReviewFocus(hint.Focus, span.Ref);
        // A later reference, even in the same paragraph, must not influence the earlier scene.
        var observed = from paragraph in local.Paragraphs
                       from anchor in anchors?[paragraph.Id] ?? []
                       where anchor.WorldFocus != null
                       let reference = anchor.Reference(paragraph)
                       where reference != null
                       select new ProjectReviewFocus(anchor.WorldFocus!, reference!);
        return supplied.Concat(observed).Distinct().Take(8).ToArray();
    }

    private static async Task<Review> ReviewAsync(StudioModelCalls calls, object input, Report plans,
        bool individual, CancellationToken token)
    {
        // For a quantity written as words the reviewer must read the same
        // number independently. Withhold the planner's numeric guess.
        var readings = new List<decimal>();
        var proposed = ForReview(plans,readings);
        var reviewInput = new { input, proposed };
        var reviewPrompt = plans.Scenes.Any(s => s.Elements.Any(e => e.WhenAbsent != null))
            ? ReviewInstructions + "\n" + ReviewPlacement : ReviewInstructions;
        if (plans.Scenes.Any(s => s.Situations is { Count: > 0 })) reviewPrompt += "\n" + SituationPreparation.Review;
        if (plans.Scenes.Any(s => s.Situations?.Any(entry => entry.Routine != null) == true))
            reviewPrompt += SituationPreparation.RoutineReview;
        if (plans.Scenes.Any(s => s.Capabilities != null || s.ItemUses is { Count: > 0 })) reviewPrompt += CapabilityPreparation.Review;
        if (plans.Scenes.Any(s => s.Methods is { Count: > 0 })) reviewPrompt += MethodReview;
        if (plans.Scenes.Any(s => s.World != null)) reviewPrompt += SceneWorldPreparation.Review;
        if (plans.Scenes.Any(s => s.World?.HasDevelopment == true)) reviewPrompt += CitedSceneWorld.DevelopmentReview;
        if (plans.Scenes.Any(s=>s.World?.Laws!=null)) reviewPrompt += CitedSceneWorld.LawReview;
        if (plans.Scenes.Any(s=>s.World?.HasSocial==true)) reviewPrompt += CitedSceneWorld.SocialReview;
        if (plans.Scenes.Any(s=>s.World?.Reality!=null)) reviewPrompt += CitedSceneWorld.RealityReview;
        if (plans.Scenes.Any(s=>s.World?.Body!=null)) reviewPrompt +=
            "\nCheck body dimensions, anatomy, clothing, posture and simultaneous demands against the excerpt. Reject unsupported restrictions.";
        if (plans.Scenes.Any(s=>s.World?.Body?.Rule?.Wardrobe!=null)) reviewPrompt +=
            "\nVerify the exact article, material, wearer, height and platform separately. Confirm any sensory cue is present now. " +
            "Judge personal significance only from evidence about this observer. Reject invented preferences or permissions. " +
            "Check movement evidence, causal material, active environment and any practice independently.";
        if (readings.Count > 0) reviewPrompt += "\n" + QuantityReview;
        var phraseCount=plans.Scenes.Sum(s=>s.Phrasings?.Count??0);
        if (phraseCount>0) reviewPrompt+=ReaderPhrase.Review;
        if (individual) reviewPrompt += IndividualReview;
        var review = await calls.ReadAsync<Review>("world preparation review", StoryTask.Reasoning, reviewPrompt,
            reviewInput, r => Require(r.Accepted ? r.Issues is not { Count: > 0 } : !string.IsNullOrWhiteSpace(r.Reason),
                "A rejection needs one concrete correction in the reason field."), token,
            correction: "When rejecting the plan, give one actionable correction in the reason field in at most 400 characters.",
            maxTokens:650);
        if (review.Accepted && readings.Count > 0 && (review.Readings is null || !readings.SequenceEqual(review.Readings)))
            review = new(false,"The independent readings of the written amounts disagree. Omit uncertain quantities.");
        return review;
    }

    private const string BodyInstructions = """

        Optionally give world.body with one cited rule for this character. Include key, posture,
        grips (number of simultaneously available grasping channels), endurance (positive scale),
        demands (array with actionId as exact choice label). Include only evidenced constraints.
        A demand can require posture, clothing, freeGrips and clearance (same unit as body.width),
        or change endPosture, endClothing, endOccupancy and effort (negative for recovery).
        Body can state clothing, width and unit, initialFatigue and restMinutes per recovered point.
        For a significant worn article include wardrobe:[{"key":"stable article key","name":"exact noun",
          "evidence":"exact local phrase naming it","material":"exact material","traits":{"finish":"source words"}}].
        Default wearer is the viewpoint. Use wearerId for another present person. Use itemId only for a
        matching local object. Outfit must equal a clothing state of the viewpoint. Preserve distinct materials.
        Include heelMm and platformMm only when established. Zero is explicit, never infer a measurement.
        A demand may require wear:{"key":"article key","alternatives":["other article key"],"maximumRiseMm":20}
        for a stated physical limit. At least one choice of footwear must fit. Omit unsupported alternatives.
        Use sound:{"sense":"hearing","text":"exact audible sentence"} only for a sound happening now.
        Use association:{"sense":"sight","text":"exact personal recollection"} only for this observer.
        For an explicit physical consequence, wear.movement can include evidence (an exact sentence),
        material (same as the worn article), environment (such as rain), extraEffort, freeGrips and skill
        (a local practised ability that relieves the burden). Omit every unsupported restriction.
        Leave encounters and conditional reminders for review in the editor.
        Never infer interest, identity, desire, permission or attitudes from dress, sound or posture.
        Use a consistent actor-specific scale, mark estimates inferred, never assume human anatomy.
        Leave one feasible onward choice unrestricted. Omit unsupported profiles.
        """;
    private const string DeferredStudyInstructions = """

        NUMA_STUDY_ON_DEMAND
        Override the optional enrichment request above. Omit purely decorative additions and
        extra descriptions for later inspection. Readers can study visible details on demand.
        Keep descriptions concise. Preserve every supported feature needed for actions, continuity,
        perception, access, custody, world rules, agency, development and situations. Keep citations.
        """;

    private const string QuantityReview = """
        Numeric interpretations for valueWords and deltaWords have been withheld. Read the original evidence
        independently in its own language. For every supplied scene, in array order, read each situation's
        non-null valueWords first, then its updates' non-null deltaWords in order. Include their exact numbers
        in a single additional "readings" array on the review object. Sign a change from its effect on that
        particular measure. Reject imprecise, hypothetical or ambiguous readings.
        """;

    private static Report ForReview(Report proposed, List<decimal> readings)
    {
        CitedSituation Mask(CitedSituation entry)
        {
            if (entry.ValueWords is not null) readings.Add(entry.Value!.Value);
            var updates = entry.Updates?.Select(update =>
            {
                if (update.DeltaWords is null) return update;
                readings.Add(update.Delta!.Value);
                return update with { Delta=null };
            }).ToArray();
            return entry with { Value=entry.ValueWords is null ? entry.Value : null, Updates=updates };
        }
        return new(proposed.Scenes.Select(p => p with { Situations=p.Situations?.Select(Mask).ToList() }).ToList());
    }

    // Include all of a short section, so a change halfway through cannot fall
    // between sample points. Bound the encoded request for longer sections and
    // languages whose script is escaped in provider JSON.
    private static SourceSlice[] SituationExcerpts(ImportedChapter chapter, LiteraryExcerpts.Anchor[] anchors)
    {
        const int budget = 16 * 1024;
        if (chapter.Paragraphs.Sum(p => (long)p.Text.Length) <= budget)
        {
            var all = chapter.Paragraphs.Select(p => new SourceSlice(p.Id,p.Text)).ToArray();
            if (JsonSerializer.SerializeToUtf8Bytes(all,JsonSerializerOptions.Web).Length <= budget) return all;
        }
        var samples = StudioStoryThreads.Samples(chapter).ToArray();
        if (anchors.Length == 0) return samples;
        var candidates = LiteraryExcerpts.World(anchors, 12).Select(a => a.Excerpt(480)).Concat(samples);
        var selected = new List<SourceSlice>();
        var remaining = budget - 2;
        foreach (var slice in candidates.Distinct())
        {
            var bytes = JsonSerializer.SerializeToUtf8Bytes(slice, JsonSerializerOptions.Web).Length + 1;
            if (bytes > remaining) continue;
            selected.Add(slice);
            remaining -= bytes;
        }
        var order = chapter.Paragraphs.Index().ToDictionary(p => p.Item.Id, p => p.Index);
        return selected.OrderBy(s => order[s.Id]).ToArray();
    }

    // Use preceding source context and the focal paragraph. Never include a later
    // paragraph in a character's evidence. The review also checks chronology within it.
    private static StudioCitations Excerpts(AdaptedScene scene, ImportedChapter chapter, Dictionary<string,int> indices)
    {
        var anchor = scene.Evidence.FirstOrDefault(e => indices.ContainsKey(e.ParagraphId))
            ?? throw new InvalidDataException($"World preparation needs local evidence for {scene.Title}.");
        var i = indices[anchor.ParagraphId];
        var slices = new List<SourceSlice>();
        if (i > 0) slices.Add(new(chapter.Paragraphs[i-1].Id, chapter.Paragraphs[i-1].Text[^Math.Min(580,chapter.Paragraphs[i-1].Text.Length)..]));
        var text = chapter.Paragraphs[i].Text;
        var offset = Math.Max(0,text.IndexOf(anchor.Quote,StringComparison.Ordinal)-300);
        slices.Add(new(anchor.ParagraphId, Clip(text[offset..],1000)));
        return new StudioCitations(slices);
    }

    private static Identity[] PreviousFor(Work[] work, IEnumerable<Identity> known)
    {
        var people = work.SelectMany(w => w.Scene.Present.Append(w.Scene.Viewpoint)).ToHashSet();
        var local = string.Join(" ", work.SelectMany(w => w.Source.Paragraphs.SelectMany(p => p.Spans.Select(s => s.Text))));
        var here = work.SelectMany(w=>w.Scene.Possessions.Select(p=>p.Id).Append(w.Scene.PlaceId)).OfType<string>().ToHashSet();
        var identities = known.Reverse().ToArray();
        return identities.Where(k=>here.Contains(k.Id)).Concat(identities.Where(k=>!here.Contains(k.Id))
            .OrderByDescending(item => local.Contains(item.Name,StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(item => item.Holder != null && people.Contains(item.Holder)).Take(32)).ToArray();
    }

    private static void Validate(Report report, Work[] work, Identity[] prior, IReadOnlyList<string> excluded, bool legacy,
        IReadOnlyDictionary<(string Owner,string Key),CitedSituation> known, ImportedChapter chapter,
        IReadOnlyDictionary<string,int> indices, SourceSlice[] samples, SceneWorldPreparation.Routes? routes,
        IReadOnlyDictionary<(string Owner,string Key),DevelopmentTrack> development,
        IReadOnlyDictionary<string,string>? methodActors)
    {
        Require(report.Scenes is not null && report.Scenes.Count == work.Length &&
            report.Scenes.All(p => p != null) && report.Scenes.Select(p => p.Scene).Distinct().Count() == work.Length,
            "Return one plan for every supplied scene, including a reason when empty.");
        var offered = prior.ToDictionary(k=>k.Id);
        var identities = new Dictionary<string,(string Kind,string Name,string? Holder)>(StringComparer.Ordinal);
        var current = new Dictionary<(string Owner,string Key),CitedSituation>();
        var tracks = new Dictionary<(string Owner,string Key),DevelopmentTrack>();
        foreach (var plan in report.Scenes!)
        {
            var w = Array.Find(work, s => s.Index == plan.Scene) ?? throw new InvalidDataException("Unknown scene number.");
            if (plan.Phrasings is { Count:>0 } variants)
                Require(routes!=null && w.Scene.Viewpoint!=FullBookCompiler.BaselineId && variants.Count<=8 &&
                    variants.All(p=>p is { Action.Length:>0 and <=200, Phrase.Length:>0 and <=160 } &&
                        SceneWorldPreparation.Routes.Offered(w.Scene).Any(c=>c.Label==p.Action)),
                    "Bind each short alternative request to an exact local choice.");
            if (plan.Situations is { Count: > 0 } entries)
            {
                Require(w.Scene.SituationEvidence is null && entries.Count <= 3,
                    "Propose up to three situations in a supplied encounter.");
                for (var index = 0; index < entries.Count; index++)
                {
                    var entry = entries[index] ?? throw new InvalidDataException("A situation proposal cannot be empty.");
                    var removedWording = entry.Wording is not null && !SituationPreparation.HasSafeWording(w.Scene,entry);
                    if (removedWording) entries[index] = entry = entry with { Wording = null };
                    if (SituationPreparation.Problem(w.Scene,entry) is { } problem) throw new InvalidDataException(problem);
                    var evidence = entry.Evidence;
                    if (w.Scene.Viewpoint == FullBookCompiler.BaselineId)
                        Require(samples.Any(sample => sample.Id == evidence.ParagraphId && sample.Text.Contains(evidence.Quote,StringComparison.Ordinal)),
                            "A source observation needs an exact quotation from the supplied section samples.");
                    else
                        Require(w.Source.Resolve(evidence) == evidence && CitedEmotionalReaction.AvailableBy(evidence,w.Scene.Evidence,
                            chapter.Paragraphs[indices[evidence.ParagraphId]].Text),
                            "A situation requires a literal quotation available by this encounter.");
                    var key = (w.Scene.Viewpoint,entry.Key);
                    if (known.TryGetValue(key,out var priorEntry) || current.TryGetValue(key,out priorEntry))
                    {
                        Require(entry.Routine == null,"A service clock starts only at the first public observation.");
                        Require(SituationPreparation.Compatible(priorEntry,entry),"Reuse a situation key only for the same measure.");
                        if (removedWording && SituationPreparation.StatesValue(w.Scene.Passage,entry))
                        {
                            // Keep the passage intact when its asserted state cannot be replaced safely on alternate paths.
                            entries.RemoveAt(index--);
                            continue;
                        }
                        Require(entry.Wording is not null || !SituationPreparation.StatesValue(w.Scene.Passage,entry),
                            "A recurring situation asserted in the opening needs a safe alternative or must be omitted.");
                    }
                    current[key] = entry;
                }
                Require(entries.DistinctBy(e => e.Key).Count() == entries.Count && SituationPreparation.HasAlternative(w.Scene,entries),
                    "Use each situation only once here and keep an unguarded choice that moves forward.");
            }
            Require(plan.Elements is {Count: <= 8} && (plan.Elements.Count != 0 || plan.Situations is { Count: > 0 } ||
                plan.Capabilities != null || plan.ItemUses is { Count: > 0 } || plan.Methods is { Count: > 0 } || plan.World != null ||
                plan.Phrasings is { Count: > 0 } || !string.IsNullOrWhiteSpace(plan.Reason)) &&
                plan.Reason is not {Length: > 350}, "Use up to eight elements, or give a short reason when no addition fits.");
            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var looseIds = new HashSet<string>(StringComparer.Ordinal);
            Require(plan.Elements!.Count(e=>e?.Kind=="place")<=1,"A scene has at most one current place.");
            var surfaces = plan.Elements.Where(e=>e?.Kind=="surface").Select(e=>e.Name)
                .Concat(w.Scene.Surfaces).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var e in plan.Elements)
            {
                Require(e is not null && e.Kind is "place" or "fixture" or "surface" or "container" or "held" or "prop" or "detail" or "lore",
                    "Use a supplied kind for every physical detail.");
                Require(e!.Basis is "source" or "inferred" or "invented" && e.Name is {Length:>0 and <=60} &&
                    e.Name==e.Name.Trim() && keys.Add(e.Name) && !string.IsNullOrWhiteSpace(e.Description) &&
                    e.Description.Length<=350, "Provide distinct names, brief observable descriptions and the basis.");
                if(e.Kind is "prop" or "surface" or "container" or "held")
                    Require(PhysicalName().IsMatch(e.Name), "Physical object names must be ordinary noun phrases.");
                if(e.Surface != null) Require(e.Kind=="prop" && surfaces.Contains(e.Surface),
                    "Put a loose prop only on an accessible surface supplied in this scene.");
                if (e.Surface != null && !legacy)
                    Require(e.Identity != null && looseIds.Add(e.Identity), "Each placed prop needs one distinct identity in this scene.");
                var citation = w.Source.Resolve(new(e.Paragraph,e.Quote));
                Require(citation.Quote.Length<=350,"Use a short citation.");
                if (e.WhenAbsent != null)
                    Require(e.Kind == "prop" && e.Surface != null && e.Identity != null && e.Basis == "source" &&
                        StudioSource.Short(e.WhenAbsent,500) && !e.WhenAbsent.Any(char.IsControl) &&
                        citation.Quote == e.Quote && e.WhenAbsent != citation.Quote,
                        "A placement alternative needs an exact source quote and a distinct, short replacement for a placed prop.");
                Require(!excluded.Any(term => !string.IsNullOrWhiteSpace(term) && Regex.IsMatch(e.Name+" "+e.Description+" "+e.WhenAbsent,
                    @"(?<![\p{L}\p{N}])" + Regex.Escape(term) + @"(?![\p{L}\p{N}])",RegexOptions.CultureInvariant|RegexOptions.IgnoreCase)),
                    "A proposed detail uses a term excluded for this period.");
                if(e.Kind=="held")
                    Require(e.Holder!=null && e.Holder!=FullBookCompiler.BaselineId &&
                        (e.Holder==w.Scene.Viewpoint || w.Scene.Present.Contains(e.Holder)), "Held possessions need a present holder ID.");
                else Require(e.Holder==null, "Only a held possession takes a holder.");
                if(e.Kind=="container") Require(w.Scene.Viewpoint!=FullBookCompiler.BaselineId,"Personal storage belongs to a character viewpoint.");
                if(e.Kind is "held" or "place" || e.Kind=="prop" && e.Surface!=null && e.Identity!=null)
                {
                    Require(e.Identity!=null && (offered.ContainsKey(e.Identity) || NewIdentity().IsMatch(e.Identity)),
                        "A place or held item needs an offered identity or new- followed by a short slug.");
                    if(e.Kind=="place" && w.Scene.PlaceId!=null) Require(e.Identity==w.Scene.PlaceId,"Retain the existing scene place identity.");
                    if (offered.TryGetValue(e.Identity!,out var old))
                        Require(old.Kind==e.Kind && (e.Kind!="held" || old.Holder==e.Holder && old.Name.Equals(e.Name,StringComparison.OrdinalIgnoreCase)),
                            "A reused possession must keep its registered name and initial holder. Describe a later transfer separately.");
                    if(identities.TryGetValue(e.Identity!,out var same))
                        Require(same.Kind==e.Kind && same.Holder==e.Holder && (e.Kind=="prop" || same.Name==e.Name),
                            "Use consistent kinds and holders for identities within a group.");
                    identities[e.Identity!]=(e.Kind,e.Name,e.Holder);
                }
                else Require(e.Identity==null,"Only a place, held possession, or loose prop on a surface takes an identity.");
            }
            string? Text(string id) => indices.TryGetValue(id,out var i) ? chapter.Paragraphs[i].Text : null;
            if (plan.Capabilities != null || plan.ItemUses is { Count: > 0 })
            {
                // A provider can propose a fixed outcome. Only the local source
                // parser can mark the result of a method as unresolved.
                Require(plan.ItemUses?.Any(entry => entry?.Use?.InferenceEvidence != null) != true,
                    "Do not supply inference evidence for a proposed item use.");
                var reachable = CapabilityPreparation.Reachable(w.Scene);
                foreach (var e in plan.Elements.Where(e => e.Identity != null && e.Basis != "invented" &&
                    (e.Kind == "prop" && e.Surface != null || e.Kind == "held" && e.Holder == w.Scene.Viewpoint)))
                    reachable.TryAdd(e.Identity!, (e.Name, w.Source.Resolve(new(e.Paragraph, e.Quote))));
                var issue = CapabilityPreparation.Problem(w.Scene, plan.Capabilities, plan.ItemUses, reachable, Text, w.Source);
                if (issue is not null) throw new InvalidDataException(issue);
            }
            if (plan.World is { } world)
            {
                if (routes == null || w.Scene.World != null) throw new InvalidDataException("This scene is not open for new world rules.");
                var items = SceneWorldPreparation.Items(w.Scene);
                foreach (var e in plan.Elements.Where(e => e.Identity != null && e.Basis != "invented" &&
                             (e.Kind == "prop" && e.Surface != null || e.Kind == "held")))
                    items.TryAdd(e.Identity!, (e.Kind == "prop",w.Source.Resolve(new(e.Paragraph,e.Quote))));
                var proposal = w.Scene with { SituationEvidence=w.Scene.SituationEvidence ?? plan.Situations };
                var issue = SceneWorldPreparation.Problem(proposal,world,routes,items,Text,w.Source);
                if (issue != null) throw new InvalidDataException(issue);
                foreach (var (track,_,_) in world.Development ?? [])
                {
                    var key = (track.ActorId ?? w.Scene.Viewpoint,track.Key);
                    if (development.TryGetValue(key,out var existing) || tracks.TryGetValue(key,out existing))
                        Require(track.SameScale(existing),"Keep the original kind, initial level and threshold for this actor's earlier development.");
                    else
                        Require(track.EquipmentId != null || track.Experiences.Count != 0,
                            "A new development track requires local experiences or specific equipment.");
                    tracks[key] = track;
                }
            }
            if (plan.Methods is { Count: > 0 }) ValidateMethods(w, plan, methodActors, Text);
            CheckMethodBindings(w.Scene, plan);
        }
    }

    private static void CheckMethodBindings(AdaptedScene scene, Plan plan)
    {
        var proposed = plan.ItemUses ?? [];
        var existing = scene.ItemUses ?? [];
        var reserved = existing.Where(c => c.Use.InferenceEvidence != null).Select(c => c.Use).ToArray();
        if (reserved.Length > 0)
        {
            Require(existing.Count + proposed.Count <= 16 && (plan.Capabilities == null ||
                reserved.All(u => plan.Capabilities.Profile.Abilities.Contains(u.Label, StringComparer.OrdinalIgnoreCase))),
                "Keep the cited item methods and their corresponding abilities.");
            var commands = reserved.SelectMany(u => u.Aliases.Prepend(u.Label)).Select(StoryEngine.MatchText).ToHashSet();
            Require(!proposed.Any(c => c.Use.Aliases.Prepend(c.Use.Label).Select(StoryEngine.MatchText).Any(commands.Contains)),
                "An added item use cannot replace a cited method.");
        }

        // An unconditional item command would bypass any condition or tool
        // required by the law, even while the operation itself is unavailable.
        if ((scene.World ?? plan.World)?.Laws is not { Count: > 0 } laws ||
            proposed.Count == 0 && plan.Methods is not { Count: > 0 } && (plan.World == null || existing.Count == 0)) return;
        var local = new Scene
        {
            World = new() { Laws = laws.Select(c => c.Rule).ToArray() },
            InitialPlacements = [..scene.Details.Where(d => d.PlacedItemId != null && d.InitialSurface != null)
                .Select(d => new InitialPlacement(d.PlacedItemId!, d.Name, d.InitialSurface!)),
                ..plan.Elements.Where(e => e.Kind == "prop" && e.Surface != null && e.Identity != null)
                    .Select(e => new InitialPlacement(e.Identity!, e.Name, e.Surface!))],
            Possessions = [..scene.Possessions.Select(p => new ScenePossession(p.Id, p.Name, p.HolderId)),
                ..plan.Elements.Where(e => e.Kind == "held").Select(e => new ScenePossession(e.Identity!, e.Name, e.Holder!))]
        };
        Require(!proposed.Concat(existing).SelectMany(c => c.Use.Aliases.Prepend(c.Use.Label))
            .Concat((plan.Methods ?? []).Select(m => m.Label))
            .Any(name => WorldLaws.NamesOperation(local, name)), "An item command cannot bypass a cited world rule.");
    }

    private static AdaptedScene Apply(Work w, Plan plan, IDictionary<string,Identity> registry, Dictionary<string,string> localIds)
    {
        var scene = w.Scene;
        if (plan.Methods is { Count: > 0 }) plan = BindMethods(w, plan);
        var details = scene.Details.ToList();
        var surfaces = scene.Surfaces.ToList();
        var containers = scene.Containers.ToList();
        var held = scene.Possessions.ToList();
        var place = scene.PlaceId;
        foreach (var e in plan.Elements)
        {
            var evidence = w.Source.Resolve(new(e.Paragraph,e.Quote));
            if(e.Kind=="surface" && !surfaces.Contains(e.Name,StringComparer.OrdinalIgnoreCase)) surfaces.Add(e.Name);
            if(e.Kind=="container" && !containers.Contains(e.Name,StringComparer.OrdinalIgnoreCase)) containers.Add(e.Name);
            string? placedId=null;
            if(e.Identity!=null)
            {
                var existing = e.Kind=="place" ? scene.PlaceId :
                    e.Kind=="prop" ? details.Find(d=>d.Name.Equals(e.Name,StringComparison.OrdinalIgnoreCase))?.PlacedItemId :
                    held.FirstOrDefault(p=>p.HolderId==e.Holder && p.Name.Equals(e.Name,StringComparison.OrdinalIgnoreCase))?.Id;
                string id;
                if(registry.ContainsKey(e.Identity)) id=e.Identity;
                else if(localIds.TryGetValue(e.Identity,out var known)) id=known;
                else
                {
                    var identitySeed=$"{scene.Chapter}/{scene.Viewpoint}/{scene.Order}/{e.Identity}";
                    id=existing ?? e.Kind+"-"+Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(identitySeed)).AsSpan(0,12));
                    localIds[e.Identity]=id;
                }
                registry.TryAdd(id,new(id,e.Kind,e.Name,e.Holder,evidence.Quote) {Place=e.Kind=="prop"?scene.Location:null,Surface=e.Surface});
                if(e.Kind=="place") place??=id;
                else if(e.Kind=="prop") placedId=id;
                else if(held.All(p=>p.Id!=id)) held.Add(new(id,e.Name,e.Holder!,evidence) { Basis=e.Basis });
            }
            var present = details.FindIndex(d=>d.Name.Equals(e.Name,StringComparison.OrdinalIgnoreCase));
            if(present<0)
                details.Add(new SceneDetail(e.Kind=="held"?"object":e.Kind, e.Name, e.Description, e.Basis, [evidence]) { InitialSurface=e.Surface, PlacedItemId=placedId });
            else if(e.Surface!=null && (details[present].Kind=="prop" ||
                details[present].Kind=="object" && (plan.ItemUses?.Any(u=>u.Use.ItemId==e.Identity)==true || plan.World != null)))
                details[present]=details[present] with { Kind="prop", InitialSurface=details[present].InitialSurface ?? e.Surface,
                    PlacedItemId=details[present].PlacedItemId ?? placedId, Evidence=[.. details[present].Evidence.Append(evidence).Distinct()] };
            if (e.WhenAbsent is { } alternative)
            {
                var index = present < 0 ? details.Count - 1 : present;
                var detail = details[index];
                if (detail.WhenAbsent is null && detail.PlacedItemId == placedId && detail.InitialSurface == e.Surface)
                    details[index] = detail with { WhenAbsent = new(evidence,alternative) };
            }
        }
        var bound = (plan.ItemUses ?? []).Select(c => c with
        {
            Use = c.Use with { ItemId = localIds.GetValueOrDefault(c.Use.ItemId, c.Use.ItemId) }
        });
        // New methods append to the established order so the existing action
        // identifiers still refer to the same items.
        var original = scene.ItemUses ?? [];
        var uses = (plan.Methods is { Count: > 0 } ? original.Concat(bound) : bound.Concat(original))
            .DistinctBy(c => (c.Use.ItemId,StoryEngine.MatchText(c.Use.Label))).Take(16).ToArray();
        return scene with { Details=details, Surfaces=surfaces, Containers=containers, PlaceId=place,
            Capabilities=plan.Capabilities ?? scene.Capabilities,
            World=scene.World ?? plan.World?.BindItems(localIds),
            ItemUses=uses.Length == 0 ? null : uses,
            Possessions=held, WorldPrepared=true, WorldPreparationNote=plan.Reason,
            SituationEvidence=scene.SituationEvidence ?? plan.Situations };
    }

    private static string Clip(string value,int length) => value[..Math.Min(value.Length,length)];
    private static void Require(bool valid,string reason)
    {
        if (!valid) throw new InvalidDataException(reason);
    }

    [GeneratedRegex(@"^[\p{L}\p{N}'’ -]+$",RegexOptions.CultureInvariant)]
    private static partial Regex PhysicalName();
    [GeneratedRegex("^new-[a-z0-9][a-z0-9-]{0,55}$",RegexOptions.CultureInvariant)]
    private static partial Regex NewIdentity();

    private const string LegacyPlacementRule = "Omit identity except for place and held. Use bare noun phrases in name, without articles.";
    private const string PlacementRule = """
        For a prop on a surface, also assign an identity. A similar name or a shared surface alone cannot prove it
        is the same object. When the source refers back to a known individual object, reuse its earlier identity
        even if this passage calls it something else. Give distinct objects separate identities, including pairs.
        Omit identity for all other elements. Use bare noun phrases in name, without articles.
        """;
    private static readonly string PlacementInstructions = LegacyInstructions.Replace(LegacyPlacementRule,PlacementRule,StringComparison.Ordinal)
        .Replace("canonical name for a registered item","canonical name for a held possession",StringComparison.Ordinal);
    private static readonly string Instructions = PlacementInstructions + "\n" + """
        For a placed prop whose presence the source directly asserts, supply an optional string field whenAbsent.
        For this field use basis source and copy into quote the exact smallest self-contained assertion from the
        cited paragraph, with its punctuation. Use literal text instead of a q-reference. In whenAbsent write the
        same span as it would read if that prop were no longer on the surface. Match the manuscript language,
        voice, tense and local viewpoint. Keep all other details intact. Omit the field for speech, uncertain
        identity, reported or hypothetical placements, memories or evidence that cannot be replaced in isolation.
        """;
    private static readonly string[] PreviousPrompts = [Instructions,PlacementInstructions,LegacyInstructions];
    private const string ReviewPlacement = """
        For each whenAbsent, verify the quote states the named object's current location at this particular site.
        Check that replacing just those words is grammatical in its context, keeps all other actions and details,
        matches the source voice and language, and discloses neither where the object went nor who moved it.
        Reject ambiguous evidence, quoted speech, negation, speculation and references to other times or places.
        """;
    private const string LegacyInstructions = """
        NUMA_WORLD_PREPARATION. Populate the physical and ordinary social setting for each supplied scene.
        Work in the manuscript language. Keep details local to this viewpoint at the focal instant.
        Cite an exact short quote or a q-reference from that scene and its paragraph ID for every element.
        A held item is something actually in a named present person's custody at scene entry. Prioritise distinctive
        objects used or exchanged in the source. Keep similarly named objects distinct. Preserve a recurring item's
        initial holder for its registered identity. Following a transfer, leave later custody to the engine.
        A prop is a loose accessible item suitable for ordinary pickup. A fixture is fixed. A surface can support items.
        If a loose prop sits on an accessible surface, include that surface as kind surface, and put its exact name
        in the prop's optional surface field. Give the same named prop a consistent name on returning to that place.
        Omit surface for other elements. A drawer used to store an item in the room is a surface, not personal storage.
        A container is accessible personal storage on the viewpoint character (use a natural command noun such as
        pocket when that character's clothing supports a pocket). Do not give the narrator personal storage or property.
        A place is the particular physical site occupied now. Link repeated sites only with evidence establishing
        identity. A view, adjacent space, access restriction, sound, smell, material, routine or custom can be a
        detail or lore. Describe what is observable without private motives, future action or secrets. Descriptions
        should stay true if a movable item is subsequently carried elsewhere.
        Provide a useful selection, usually 2–5 elements. When plausible include an ordinary mundane addition
        suitable for optional exploration. A quiet or abstract moment can have an empty list. Preserve existing
        details. Never impose an object or setting inconsistent with the period, genre, clothing or local facts.
        For source use only visible facts the passage states; for inferred use supported deductions; for invented
        use plausible new material whose grounding citation establishes the setting. Do not invent plot evidence.
        Each place and held item uses the exact id of the same offered identity or a new ID of form new-short-slug;
        within this batch use the SAME slug for the same object/place, distinct slugs for distinct objects/places.
        Reuse the canonical name for a registered item, and use unique names like "small brass key" and "second key"
        when the source distinguishes two. For held give holder as a supplied character id. Omit holder otherwise.
        Omit identity except for place and held. Use bare noun phrases in name, without articles.
        Return {"scenes":[{"scene":0,"elements":[{"kind":"prop","name":"...","description":"...",
        "basis":"source","paragraph":"...","quote":"q1"}],"reason":null}]}.
        Use the supplied scene numbers. Keep the optional reason short and supply it when empty.
        """;
    private const string ReviewInstructions = """
        NUMA_WORLD_REVIEW. Check each proposed element against that exact scene's focal instant, viewpoint,
        location, local access, period and manuscript. Source, inferred and invented must be attributed correctly.
        Review proposals together for continuity. Loose props must truly be available, held objects must belong to
        the named person at entry, and containers must be on the acting character. Reject duplicate identities for
        the same object or place, or merging different sites, rooms, garments or possessions. A passage mentioning
        a place, future handoff, remembered event or offscreen person does not establish visible presence. Reject
        generic empty plans in clearly material encounters when important usable details are missing. Allow a quiet
        passage to remain sparse. A harmless invented detail grounded in local circumstances is welcome.
        Return {"accepted":true,"reason":""} or {"accepted":false,"reason":"concise actionable corrections"}.
        """;
}
