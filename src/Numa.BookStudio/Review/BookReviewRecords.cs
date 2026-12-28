using System.Globalization;
using Numa.Core;

namespace Numa.BookStudio;

public sealed record ReviewCitation(string Label, string? Quote = null, string? Paragraph = null, int? Chapter = null);
public sealed record ReviewField(string Label, string? Value);
internal sealed record ReviewedPath(string Label, IReadOnlyList<ReviewField> Fields,string? Caption=null);
public sealed record ReviewEdit(string Kind, int Index = 0);
public sealed record ReviewEntry(string Title, string Kind, string? Id = null, string? Summary = null)
{
    public IEnumerable<int> Chapters { get; init; } = [];
    public IEnumerable<ReviewField> Fields { get; init; } = [];
    public IEnumerable<ReviewCitation> Evidence { get; init; } = [];
    public ReviewEdit? Edit { get; init; }
    internal int? Relationship { get; init; }
    internal Scene? CompareEncounter { get; init; }
    internal bool CompareRoute { get; init; }
    internal string? HistoryThread { get; init; }
    internal int? HistorySection { get; init; }
    internal RouteDetails? Route { get; init; }
    internal IReadOnlyList<ReviewedPath> PlannedPaths { get; init; } = [];

    internal bool Matches(string query, int? chapter, Func<string, int?> sectionFor)
    {
        return (!chapter.HasValue || Chapters.Contains(chapter.Value) ||
            Evidence.Any(source => source.Chapter == chapter || source.Paragraph is { } paragraph && sectionFor(paragraph) == chapter)) &&
        (query.Length == 0 || Contains(Title) || Contains(Id) || Contains(Kind) || Contains(Summary) ||
            Fields.Any(MatchesField) ||
            PlannedPaths.Any(path => Contains(path.Label) || Contains(path.Caption) || path.Fields.Any(MatchesField)) ||
            Evidence.Any(source => Contains(source.Label) || Contains(source.Quote) || Contains(source.Paragraph)));
        bool MatchesField(ReviewField field) => Contains(field.Label) || Contains(field.Value);
        bool Contains(string? value) => value?.Contains(query, StringComparison.OrdinalIgnoreCase) == true;
    }
}

internal sealed partial class BookReviewRecords(StudioDraft? draft, BookEdition? book, WorldGuide? guide,
    AuthoredReview? authored, WholeBookReview? wholeBook, ConsequencePlanReview? consequencePlans = null,
    CausalStudy? causality = null, EditorialRouting? routing = null, InitiativeStudy? reviewedGoals = null,
    GoalRevisitCoverage? goalCoverage = null, AmbitionStudy? reviewedAmbitions = null,
    AmbitionCoverage? ambitionCoverage = null)
{
    private IEnumerable<AdaptedScene> DraftScenes => draft?.Scenes ?? [];
    private IReadOnlyList<Scene> Scenes => book?.Scenes ?? [];
    private IReadOnlyDictionary<string, Scene>? scenesById;
    private Scene? At(string id) =>
        (scenesById ??= Scenes.ToDictionary(s => s.Id, StringComparer.Ordinal)).GetValueOrDefault(id);

    internal IEnumerable<ReviewEntry> Get(string tab) => tab switch
    {
        "analysis" => Analysis(),
        "characters" => Characters(),
        "routes" when book != null => Routes(book),
        "events" => Events().Concat(World(e => !Place(e) && !Item(e) && !Condition(e))),
        "items" => World(Item).Concat(Items()),
        "arcs" => Arcs(),
        "progression" => Progression(),
        "situations" => Situations().Concat(World(Condition)),
        "environments" => World(Place).Concat(Environments()),
        _ => []
    };

    private static ReviewField F(string label, string? value) => new(label, value);
    private static string Join<T>(IEnumerable<T>? values) => string.Join(" · ", values ?? []);
    private static string? Number(decimal? value) => value?.ToString(CultureInfo.InvariantCulture);
    private static string? Yes(bool? value) => value is bool flag ? flag ? "Yes" : "No" : null;
    private static IEnumerable<ReviewCitation> Cite(IEnumerable<StudioEvidence> sources, string label = "View source") =>
        sources.Select(source => new ReviewCitation(label, source.Quote, source.ParagraphId));
    private IEnumerable<ReviewCitation> Reference(string? source) =>
        string.IsNullOrWhiteSpace(source) ? [] : [new("Source reference", source, Chapter: authored?.ChapterOf(source))];
    private static bool Place(WorldEntry entry) => entry.Kind is "place" or "location" or "environment";
    private static bool Item(WorldEntry entry) => entry.Kind is "prop" or "object" or "item" or "document" or "record" or "wardrobe";
    private static bool Condition(WorldEntry entry) => entry.Kind is "clock" or "condition" or "obligation";

    private IEnumerable<int> SceneChapters(IEnumerable<string> ids) =>
        ids.Select(At).OfType<Scene>().Select(scene => scene.Chapter).Distinct().Order();

    private IEnumerable<ReviewEntry> World(Func<WorldEntry, bool> include) =>
        (guide?.Entries ?? []).Where(include).OrderBy(entry => entry.Chapters.DefaultIfEmpty(int.MaxValue).Min())
            .ThenBy(entry => entry.Name).Select(entry => new ReviewEntry(entry.Name, $"{entry.Status} · {entry.Kind}", entry.Id, entry.Description)
            {
                Chapters = entry.Chapters,
                Fields = [F("Detail", entry.Detail), F("Continuity", entry.Continuity), F("Public from chapter", Number(entry.PublicFrom)),
                    F("Tags and disclosure gates", Join(entry.Tags)), F("Physical item", entry.PhysicalItemId),
                    F("Inspection", entry.InspectText ?? entry.InspectAs), F("Inspection aliases", Join(entry.InspectAliases))],
                Evidence = Reference(entry.Source)
            });

    private IEnumerable<ReviewEntry> Analysis()
    {
        if (draft != null && routing != null)
            foreach (var record in SpecialistEntries(draft, routing)) yield return record;
        if (draft != null && causality != null)
            foreach (var record in CausalEntries(draft, causality, routing != null)) yield return record;
        if (draft != null && consequencePlans != null)
            foreach (var record in ConsequenceEntries(draft, consequencePlans)) yield return record;
        if (draft?.DecisionReview is { } decisions && wholeBook != null && decisions.Matches(draft))
        {
            yield return new("Decision review","Character choices",
                Summary:"These counts describe the automatic rehearsal before publication. Open the two cited scenes to check the proposed motivation and opportunity.")
            {
                Fields=[F("Pairs tested",decisions.Tested.ToString()),F("Same later options",decisions.Cosmetic.ToString()),
                    F("Approved proposals",decisions.Proposed.ToString()),F("Verified after reload",decisions.Verified.Count.ToString())]
            };
            foreach (var row in decisions.Verified)
            {
                var name = draft.Cast.FirstOrDefault(c => c.Id == row.Viewpoint)?.Name;
                yield return new(name ?? "Character","Decision review · Earned opportunity",Summary:row.Opportunity)
                {
                    Fields=[F("Earlier choice",row.Choice),F("Alternative",row.Alternative),
                        F("Possible motivation",row.Motivation),F("What the alternative gives up",row.Cost),
                        F("Moves to the opportunity",row.Steps.ToString()),
                        F("Available after reload",row.Suggested ? "Shown as a suggestion" : "Available beyond the suggestions")],
                    Evidence=Cite([row.Earlier],"Earlier evidence").Concat(Cite([row.Later],"Later evidence")).ToArray()
                };
            }
        }
        if (wholeBook != null)
            foreach (var record in WholeBookEntries(wholeBook)) yield return record;
        if (draft?.Histories is { } histories && (draft.Causality == null || causality != null))
        {
            yield return new("Alternative histories", "Private analysis",
                Summary:"An optional intervention can replace the normal sequence. A source link alone does not establish that the route was reached.")
            {
                Fields=[F("Developments examined",histories.Examined.ToString()),
                    F("Reviewed alternatives",histories.Paths.Count.ToString()), F("Invalid replies",histories.InvalidReplies.ToString())]
            };
            foreach (var path in histories.Paths)
            {
                var reconstruction = path.Continuation?.Reconstruction;
                yield return new(path.Story.Goal,"Alternative history",path.ThreadId,path.Story.Dependency)
                {
                    HistoryThread=path.ThreadId,
                    Chapters=reconstruction==null
                        ? [path.Chapter,path.LaterChapter,.. path.Continuation?.Encounters.Select(e=>e.Chapter) ?? []]
                        : [path.Chapter,path.LaterChapter],
                    Fields=[F("Viewpoint",draft.Cast.FirstOrDefault(c=>c.Id == path.Viewpoint)?.Name),
                        F("Optional preparation",path.Story.Prepare.Label),F("Leave the original route",path.Story.Commit.Label),
                        F("Concession",path.Story.Relent.Label),F("Continued effort",path.Story.Pursue.Label),
                        F("Available conclusion",path.Story.Close.Title),F("After continued effort",path.Story.Fulfil.Title),
                        F("After preparation and effort",path.Story.Combine.Title)],
                    Evidence=Cite([path.Earlier],"Original opportunity").Concat(Cite([path.Later],"Prevented event"))
                        .Concat(Cite(path.Dependencies,"Potential downstream effect"))
                        .Concat((reconstruction==null ? path.Continuation?.Encounters ?? [] : []).SelectMany(e=>Cite([e.Evidence],
                            e.Treatment=="preserve" ? "Retained encounter" : "Replaced encounter")))
                };
                // Every section is separately searchable and uses the existing
                // record pager. A single record never renders hundreds of scenes.
                if (reconstruction==null) continue;
                var included=path.Continuation!.Encounters.ToDictionary(e=>e.Chapter);
                foreach (var chapter in reconstruction.Chapters)
                {
                    var scene=included.GetValueOrDefault(chapter.Chapter);
                    var row=new HistoryChapter(chapter,scene,null);
                    yield return new($"Section {chapter.Chapter} · {row.Status}","Alternative history · Section plan",
                        path.ThreadId,scene?.Passage ?? chapter.Reason)
                    {
                        HistoryThread=path.ThreadId, HistorySection=chapter.Chapter,
                        Chapters=[chapter.Chapter], Fields=[F("Goal",path.Story.Goal),F("Reason",chapter.Reason),
                            F("Decision",scene?.Choice?.Decision.Label),
                            F("Later response",scene?.Choice?.Followup.Label)],
                        Evidence=(chapter.Evidence==null ? [] : Cite([chapter.Evidence])).Concat(Cite(chapter.Causes,"Earlier cause"))
                    };
                }
            }
        }
        if (draft?.Literary is { } reading)
            foreach (var record in LiteraryEntries(reading,draft.Cast)) yield return record;
        var style = book?.NarrativeStyle;
        if (style is not null)
            yield return new("Narrative direction", "Playable edition", Summary: style.Tone)
            {
                Fields = [F("Perspective", style.Perspective), F("Tense", style.Tense), F("Guidelines", Join(style.Guidelines))]
            };
        if ((draft?.Voice ?? style?.Voice) is { } voice)
        {
            var analysis = draft?.VoiceAnalysis;
            yield return new("Manuscript voice", analysis?.Method ?? (draft?.Voice is null ? "Edition voice" : "Saved draft"), Summary: voice.NarrativeStance)
            {
                Fields = [F("Language", voice.Language), F("Rhythm", voice.Rhythm), F("Diction", voice.Diction),
                    F("Dialogue", voice.Dialogue), F("Imagery", voice.Imagery), F("Guidance", Join(voice.Guidance)),
                    F("Analysis source SHA-256", analysis?.SourceSha256)],
                Evidence = (analysis?.Evidence ?? []).SelectMany(e => Cite([e.Source], e.Aspect))
            };
        }
        foreach (var (scene, index) in DraftScenes.Select((scene, index) => (scene, index))
            .OrderByDescending(pair => pair.scene.ReviewFindings?.Count > 0).ThenBy(pair => pair.scene.Order))
        {
            yield return new(scene.Title, scene.ReviewFindings?.Count > 0 ? "Needs review" : "Scene analysis", scene.Viewpoint, scene.WorldPreparationNote)
            {
                Chapters = [scene.Chapter], Edit = new("scene", index),
                Fields = [.. (scene.ReviewFindings ?? []).Select(finding => F("Review finding", finding)),
                    F("Place", scene.Location), F("Participants", Join(scene.Present)), F("Viewpoint traits", Join(scene.Traits)),
                    F("World preparation complete", Yes(scene.WorldPrepared)), F("Character route enriched", Yes(scene.RoleEnriched)),
                    .. (scene.SocialNotes ?? []).Select(note => F($"{note.Kind} · {note.Basis}", note.Text)),
                    .. scene.Details.Select(detail => F($"{detail.Name} · {detail.Basis}", detail.Description)),
                    .. scene.Choices.Select(choice => F(choice.Label, choice.Outcome))],
                Evidence = Cite(scene.Evidence).Concat(scene.Details.SelectMany(detail => Cite(detail.Evidence, detail.Name)))
                    .Concat((scene.SocialNotes ?? []).SelectMany(note => Cite([note.Evidence], note.Kind)))
            };
        }
    }

    private IEnumerable<ReviewEntry> Characters()
    {
        var chapters = Scenes.SelectMany(scene => scene.People.Select(p => p.Id).Append(scene.ViewpointId).Distinct()
                .Select(id => (id, scene.Chapter))).Concat(DraftScenes.SelectMany(scene => scene.Present.Append(scene.Viewpoint).Distinct()
                .Select(id => (id, scene.Chapter)))).ToLookup(row => row.id, row => row.Chapter, StringComparer.Ordinal);
        foreach (var (person, index) in (draft?.Cast ?? []).Select((person, index) => (person, index)).OrderBy(row => row.person.Name))
        {
            yield return new(person.Name, "Editorial profile", person.Id, person.PublicDescription)
            {
                Chapters = chapters[person.Id].Distinct().Order(), Edit = new("cast", index),
                Fields = [F("Aliases", Join(person.Aliases)), F("Motivation", person.Motivation), F("Private profile", person.PrivateProfile),
                    .. person.Phases.Select(phase => F($"Section {phase.Chapter} · {phase.Disposition}", Outlook(phase.Outlook))),
                    .. person.CharacterDetails.Select(detail => F(detail.Label, detail.Value)),
                    .. person.Communication.Select(entry => F(entry.EncounterOnly ? "Encounter communication" : "Communication", Communication(entry.Profile))),
                    F("Suggested reading voice", person.ReadingVoice is { Profile: var voice } ? Join([voice.Range, voice.Age, voice.Delivery, voice.Locale]) : null)],
                Evidence = Cite(person.Evidence)
                    .Concat(person.Phases.SelectMany(phase => Cite([phase.Evidence], phase.Disposition)))
                    .Concat(person.CharacterDetails.SelectMany(detail => Cite([detail.Evidence], detail.Label)))
                    .Concat(person.Communication.SelectMany(entry => Cite([entry.Evidence], "Communication")))
                    .Concat(person.ReadingVoice is { } reading ? Cite([reading.Evidence], "Reading voice") : [])
            };
        }
        foreach (var person in (book?.Characters ?? []).OrderBy(p => p.Name))
        {
            yield return new(person.Name, "Playable profile", person.Id, person.PublicDescription)
            {
                Chapters = chapters[person.Id].Distinct().Order(),
                Fields = [F("Aliases", Join(person.Aliases)), F("Viewpoint traits", Join(person.ViewpointTraits)),
                    F("Communication", person.Communication is { } profile ? Communication(profile) : null), F("Portrait asset", person.Portrait)]
            };
        }
        var appearances = (authored?.Chapters ?? []).SelectMany(chapter => (chapter.Cast ?? []).Select(id => (id, chapter.Chapter)))
            .ToLookup(pair => pair.id, pair => pair.Chapter, StringComparer.Ordinal);
        foreach (var person in (authored?.Manifest?.Cast ?? []).OrderBy(person => authored?.CastNames.GetValueOrDefault(person.Id) ?? person.Id))
        {
            yield return new(authored?.CastNames.GetValueOrDefault(person.Id) ?? person.Id, "Manuscript cast", person.Id)
            {
                Chapters = appearances[person.Id],
                Fields = [F("Profile reference", person.Profile), F("Portrait references", Join((person.Portraits ?? []).Select(p => p.Path)))]
            };
        }
        var profiled = (draft?.Cast ?? []).Select(person => person.Id).Concat((book?.Characters ?? []).Select(person => person.Id))
            .ToHashSet(StringComparer.Ordinal);
        foreach (var person in Scenes.SelectMany(scene => scene.People.Select(p => (p.Id, Name: (string?)p.Name))
            .Append((Id: scene.ViewpointId, Name: scene.ViewpointName))).Where(p => !profiled.Contains(p.Id))
            .DistinctBy(p => p.Id).OrderBy(p => p.Name ?? p.Id))
        {
            yield return new(person.Name ?? person.Id, "Scene role", person.Id) { Chapters = chapters[person.Id].Distinct().Order() };
        }
    }

    private static string Outlook(CharacterOutlook? outlook) => outlook is null ? "Character phase" :
        Join(new[] { F("Objective", outlook.Objective), F("Intention", outlook.Intention), F("Habit", outlook.Habit),
            F("Boundary", outlook.Boundary), F("Secret", outlook.Secret), F("Commitment", outlook.Commitment) }
            .Where(field => !string.IsNullOrWhiteSpace(field.Value)).Select(field => $"{field.Label} · {field.Value}"));

    private static string Communication(CommunicationProfile profile) =>
        Join(new[] { profile.Speaks is { } spoken ? $"Speaks {LanguageList(spoken)}" : null,
            profile.Understands is { } understood ? $"Understands {LanguageList(understood)}" : null,
            profile.DoesNotUnderstand is { Count: > 0 } unfamiliar ? $"Does not understand {Join(unfamiliar)}" : null, profile.Signal }.OfType<string>());

    private static string LanguageList(IReadOnlyCollection<string> languages) => languages.Count == 0 ? "no spoken language" : Join(languages);
}
