using System.Text.Json;
using Numa.Core;

namespace Numa.BookStudio;

public sealed partial class StudioIllustrator
{
    // Reviewed visual interpretations live with the imported PDF and are kept out of the reader payload.
    private sealed record CastLook(string Name, string Brief, List<StudioEvidence> Evidence);
    private sealed record StageLook(int FromChapter, int ToChapter, string Brief, List<StudioEvidence> Evidence);
    private sealed record ArtRegister(string Sha256, string Direction, string Cover, List<CastLook> Characters, List<StageLook> Stages)
    {
        public int Version { get; init; } = 1;
        public IReadOnlyList<VisualState> States { get; init; } = [];
    }
    private sealed record ArtDirection(ArtRegister Register, Dictionary<string,string> ById,string Root);

    private static ArtDirection? ReadDirection(string editionDirectory, string cache, BookEdition book)
    {
        var project = Directory.GetParent(cache);
        if (project is null) return null;
        var path = Path.Combine(project.FullName, "appearance.json");
        if (!File.Exists(path)) return null;
        var register = JsonSerializer.Deserialize<ArtRegister>(File.ReadAllText(path), Json);
        if (register?.Characters is null || register.Stages is null || register.Version is <1 or >2 ||
            register.States is not { Count: <= 4096 } || register.Version == 1 && register.States.Count > 0 ||
            !StudioSource.Short(register.Direction, 1600) || !StudioSource.Short(register.Cover, 900))
            throw new InvalidDataException("The appearance register needs art direction, a cover description, characters and stages.");

        using var manifest = File.OpenRead(Path.Combine(editionDirectory, "authoring", "adaptation.json"));
        using var edition = JsonDocument.Parse(manifest);
        using var input = File.OpenRead(Path.Combine(project.FullName, "source.json"));
        var source = JsonSerializer.Deserialize<ImportedBook>(input, Json);
        if (source is null || !string.Equals(source.Sha256, register.Sha256, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(edition.RootElement.GetProperty("sha256").GetString(), register.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The visual references must match the imported manuscript and the compiled edition.");

        var paragraphs = source.Chapters.SelectMany(c => c.Paragraphs).ToDictionary(p => p.Id, p => p.Text);
        bool Cited(List<StudioEvidence>? evidence) => evidence is { Count: > 0 and <= 12 } && evidence.All(e =>
            e is not null && !string.IsNullOrWhiteSpace(e.ParagraphId) && StudioSource.Short(e.Quote, 480) &&
            paragraphs.TryGetValue(e.ParagraphId, out var text) && text.Contains(e.Quote, StringComparison.Ordinal));
        if (register.Version == 2)
            CheckStates(register,source,book,project.FullName,Cited);

        var notes = new Dictionary<string,string>(StringComparer.Ordinal);
        foreach (var actor in register.Characters)
        {
            if (actor is null || !StudioSource.Short(actor.Name, 120) || !StudioSource.Short(actor.Brief, 700) || !Cited(actor.Evidence) ||
                !notes.TryAdd(StudioSource.Key(actor.Name), actor.Brief))
                throw new InvalidDataException($"Check the name, visual brief and exact manuscript citations for {actor?.Name}.");
        }
        foreach (var stage in register.Stages)
            if (stage is null || stage.FromChapter < 1 || stage.ToChapter < stage.FromChapter ||
                stage.ToChapter > source.Chapters.Max(c => c.Number) || !StudioSource.Short(stage.Brief, 700) || !Cited(stage.Evidence))
                throw new InvalidDataException("Check the chapter range, visual brief and exact manuscript citations for this stage.");

        var byId = new Dictionary<string,string>(StringComparer.Ordinal);
        foreach (var actor in book.Characters)
        {
            if (notes.TryGetValue(StudioSource.Key(actor.Name), out var brief))
                byId.Add(actor.Id, brief);
            else
            {
                var links = actor.Aliases.Select(StudioSource.Key).Where(notes.ContainsKey).Distinct().Take(2).ToArray();
                if (links.Length == 1) byId.Add(actor.Id, notes[links[0]]);
            }
        }
        return new ArtDirection(register, byId,project.FullName);
    }

    private static string DirectedPrompt(BookEdition book, Sheet sheet, string[] references, ArtDirection direction)
    {
        var guide = direction.Register;
        Slot Describe(Slot slot)
        {
            if (sheet.Kind == "cover") return slot with { Subject = guide.Cover };
            if (sheet.Kind == "portrait")
            {
                var actor = book.Characters.Single(person => person.Id == slot.Id);
                var note = direction.ById.GetValueOrDefault(actor.Id) ?? actor.PublicDescription;
                return slot with { Subject = $"{actor.Name}. {note} Show this subject at first appearance. " +
                    "For people use a head-and-shoulders portrait. Preserve a nonhuman subject’s own anatomy, materials and scale in a centered character study." };
            }
            if (slot.Chapter is not int chapter ||
                slot.SceneId is { } site && book.FindScene(site)?.HistoryScope != null) return slot;
            var stage = guide.Stages.Where(s => s.FromChapter <= chapter && chapter <= s.ToChapter).Select(s => s.Brief);
            return slot with { Subject = string.Join(" ", stage.Prepend(slot.Subject)) };
        }

        var directed = sheet with { Slots = sheet.Slots.Select(Describe).ToArray() };
        return guide.Direction + "\nAll children wear age-appropriate period clothing. Keep depictions suitable for young readers. " +
            "For any dangerous event, show surroundings, expressions or a calm adjacent moment. No injuries or graphic content. " +
            "Apply any stated change of age or form in this scene over the opening likeness.\n" + Prompt(book, directed, references);
    }
}
