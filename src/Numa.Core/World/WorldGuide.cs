using System.Text.Json;
using System.Text.Json.Serialization;

namespace Numa.Core;

public sealed class WorldGuide
{
    // Index only static tags. Access, knowledge and custody are always
    // evaluated against the current reading. Small guides keep a simple scan.
    private ILookup<string,WorldEntry>? sceneEntries;
    internal IEnumerable<WorldEntry> EntriesAt(string id)
    {
        var key="scene:"+id;
        if (Entries.Count<128) return Entries.Where(e=>e.Tags.Contains(key,StringComparer.Ordinal));
        var lookup=LazyInitializer.EnsureInitialized(ref sceneEntries,()=>Entries.SelectMany(e=>
            e.Tags.Where(t=>t.StartsWith("scene:",StringComparison.Ordinal)).Distinct(StringComparer.Ordinal)
                .Select(tag=>(tag,e))).ToLookup(p=>p.tag,p=>p.e,StringComparer.Ordinal));
        return lookup[key];
    }

    public void Prepare(IEnumerable<string> sceneIds)
    {
        if (Entries.Count<128) return;
        foreach (var id in sceneIds.Take(3)) _=EntriesAt(id).Any();
    }
    [JsonRequired]
    public List<WorldEntry> Entries { get; init; } = [];
    public List<FactDefinition> Facts { get; init; } = [];
    public List<Scene> Scenes { get; init; } = [];
    public List<ActionRule> Rules { get; init; } = [];
    public List<Scenario> Scenarios { get; init; } = [];
    public List<StoryArc> Arcs { get; init; } = [];
    public List<StoryCharacter> Characters { get; init; } = [];
    public List<StoryEventRule> EventRules { get; init; } = [];
    public List<SituationDefinition> Situations { get; init; } = [];
    [JsonInclude, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public StoryGeography? Geography { get; internal set; }

    public static WorldGuide Load(string file)
    {
        using var stream = File.OpenRead(file);
        var guide = Read(stream, file);
        guide.Validate();
        return guide;
    }

    internal static WorldGuide Read(Stream stream, string file)
    {
        WorldGuide? guide;
        try
        {
            guide = JsonSerializer.Deserialize<WorldGuide>(stream, new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
                RespectNullableAnnotations = true,
                AllowDuplicateProperties = false
            });
        }
        catch (JsonException ex)
        {
            throw new BookValidationException($"Invalid world JSON in {file}: {ex.Message}", ex);
        }
        if (guide is null)
            throw new BookValidationException($"Expected a world guide in {file}.");
        return guide;
    }

    public void Validate(BookEdition? book = null)
    {
        sceneEntries=null;
        if (Situations is null) throw new BookValidationException("World situations cannot be null.");
        if (Entries is null || Facts is null || Scenes is null || Rules is null || Scenarios is null || Arcs is null || Characters is null || EventRules is null)
            throw new BookValidationException("World entries, facts, scenes, rules, scenarios, arcs and characters cannot be null.");
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in Entries)
        {
            if (entry is null || string.IsNullOrWhiteSpace(entry.Id) || !ids.Add(entry.Id))
                throw new BookValidationException("World entries must have unique, nonempty IDs.");
            if (string.IsNullOrWhiteSpace(entry.Name) || string.IsNullOrWhiteSpace(entry.Kind) ||
                string.IsNullOrWhiteSpace(entry.Description) || string.IsNullOrWhiteSpace(entry.Source))
                throw new BookValidationException($"World entry '{entry.Id}' needs a kind, name, description and source.");
            if (entry.Status is not ("established" or "proposed"))
                throw new BookValidationException($"World entry '{entry.Id}' needs established or proposed status.");
            if (entry.PublicFrom < 0 || entry.Chapters.Any(n => n < 0) || entry.Chapters.Distinct().Count() != entry.Chapters.Count)
                throw new BookValidationException($"Invalid or repeated chapter number on world entry '{entry.Id}'.");
            if (entry.Tags.Any(string.IsNullOrWhiteSpace))
                throw new BookValidationException($"World entry '{entry.Id}' has an empty tag.");
            if (entry.InspectAliases is null || entry.InspectAliases.Any(string.IsNullOrWhiteSpace) ||
                (entry.InspectText is not null && string.IsNullOrWhiteSpace(entry.InspectText)))
                throw new BookValidationException($"World entry '{entry.Id}' has an invalid inspection description or alias.");
            if (entry.Tags.Any(tag => tag is "scene:" or "requires:" or "visited:"))
                throw new BookValidationException($"World entry '{entry.Id}' has a tag without a referenced ID.");
        }
        if (book is not null) ValidateReferences(book);
    }

    internal void ValidateReferences(BookEdition book)
    {
        var sceneIds = book.Scenes.Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
        var factIds = book.Facts.Select(f => f.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var entry in Entries)
        foreach (var tag in entry.Tags)
        {
            var known = tag.StartsWith("scene:", StringComparison.Ordinal) ? sceneIds.Contains(tag[6..]) :
                tag.StartsWith("requires:", StringComparison.Ordinal) ? factIds.Contains(tag[9..]) :
                !tag.StartsWith("visited:", StringComparison.Ordinal) || sceneIds.Contains(tag[8..]);
            if (!known) throw new BookValidationException($"World entry '{entry.Id}' references unknown '{tag}'.");
        }
    }

    public IEnumerable<WorldEntry> VisibleIn(BookEdition book, Scene scene, Reading state) =>
        !WorldRules.CanSense(scene,scene.ViewpointId,"sight") ? [] :
        ForScene(scene.Chapter, scene.Id, book.Facts.Where(fact => FactVisibility.ForViewpoint(fact, scene) && state.Facts.Contains(fact.Id))
            .Select(fact => fact.Id).ToHashSet(StringComparer.Ordinal), StoryEngine.VisitedForViewpoint(book, state, scene.ViewpointId))
            .Where(entry => entry.PhysicalItemId is null || IncidentalActions.VisibleInScene(scene,state,entry.PhysicalItemId));

    public IEnumerable<WorldEntry> ForScene(int chapter, string sceneId, IReadOnlySet<string> facts, IReadOnlySet<string>? visited = null) =>
        EntriesAt(sceneId).Where(entry => entry.IsPublicBy(chapter) &&
            entry.Tags.Where(tag => tag.StartsWith("visited:", StringComparison.Ordinal))
                .All(tag => visited?.Contains(tag[8..]) == true) &&
            entry.Tags.Where(tag => tag.StartsWith("requires:", StringComparison.Ordinal))
                .All(tag => facts.Contains(tag[9..])));

    public IEnumerable<WorldEntry> ForChapter(int chapter, bool author = false) =>
        Entries.Where(entry => (entry.Chapters.Count == 0 || entry.Chapters.Contains(chapter)) &&
            (author || entry.IsPublicBy(chapter) &&
                !entry.Tags.Any(tag => tag.StartsWith("requires:", StringComparison.Ordinal) || tag.StartsWith("visited:", StringComparison.Ordinal))));
}

public sealed class WorldEntry
{
    public string? PhysicalItemId { get; init; }
    public string? InspectAs { get; init; }
    public string? InspectText { get; init; }
    public List<string> InspectAliases { get; init; } = [];
    public bool Repeatable { get; init; }
    public string Id { get; init; } = "";
    public string Kind { get; init; } = "";
    public string Name { get; init; } = "";
    public string Status { get; init; } = "";
    public List<int> Chapters { get; init; } = [];
    public int? PublicFrom { get; init; }
    public string Description { get; init; } = "";
    public string Detail { get; init; } = "";
    public string Source { get; init; } = "";
    public string Continuity { get; init; } = "";
    public List<string> Tags { get; init; } = [];

    internal bool IsPublicBy(int chapter) => Status == "established" && PublicFrom <= chapter;
}
