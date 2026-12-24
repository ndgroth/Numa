using System.Text.Json;
using System.Text.Json.Serialization;
using Numa.Core;

namespace Numa.Web.Services;

// Reviewed additions reference the exact published text. They cannot change
// the package, its reading digest, a character's identity or a story decision.
public sealed record ReaderMediaGuide(int Version, string BookId, string Edition, string Digest,
    ReaderMediaGuide.Portrait[] Portraits, ReaderMediaGuide.Plate[] Plates)
{
    public sealed record Portrait(string[] Roles, int FromChapter, int ToChapter, string File, string Sha256,
        bool Replace = false);
    public sealed record Plate(string SceneId, string File, int Start, int Length);
    public sealed record Omission(string SceneId,string Cue,int Start);
    public Omission[] OmittedSounds { get; init; } = [];
    public sealed record Stop(string PlaceId,string File,string Sha256,string Arrival,string Inspect,string Observation,int Minutes);
    public Stop[] Stops { get; init; } = [];

    private static readonly JsonSerializerOptions Strict = new(JsonSerializerDefaults.Web)
    {
        AllowDuplicateProperties = false, MaxDepth = 5, RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    public static ReaderMediaGuide Parse(ReadOnlySpan<byte> json)
    {
        static bool Id(string text) => text is { Length: >0 and <=256 } && char.IsAsciiLetterOrDigit(text[0]) &&
            text.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.');
        static bool Image(string file) => Id(file) && Path.GetExtension(file) is ".jpg" or ".jpeg" or ".png" or ".webp";
        static bool Hash(string value) => value is { Length:64 } && value.All(char.IsAsciiHexDigit);
        if (json.Length is <2 or >524288 || JsonSerializer.Deserialize<ReaderMediaGuide>(json,Strict) is not
                { Version:1, Portraits.Length: <=1024, Plates.Length: <=2048 } guide ||
            !Id(guide.BookId) || !System.Version.TryParse(guide.Edition,out _) || !Hash(guide.Digest) ||
            guide.Stops is not {Length: <=256} || guide.Stops.Any(s=>s==null || !Id(s.PlaceId) ||
                !Image(s.File) || !Hash(s.Sha256) || s.Arrival.Length is <3 or >320 ||
                s.Inspect.Length is <3 or >120 || s.Observation.Length is <3 or >480 || s.Minutes is <1 or >60) ||
            guide.OmittedSounds is not {Length: <=2048} || guide.OmittedSounds.Any(s=>s==null ||
                !Id(s.SceneId) || s.Start<0 || !(StorySound.IsAudibleCue(s.Cue) || s.Cue==StorySound.Custom)) ||
            guide.Portraits.Any(p => p is null || p.Roles is not {Length: >0 and <=64} || !p.Roles.All(Id) ||
                p.FromChapter < 1 || p.FromChapter > p.ToChapter || !Image(p.File) || !Hash(p.Sha256)) ||
            guide.Plates.Any(p => p is null || !Id(p.SceneId) || !Image(p.File) || p.Start < 0 || p.Length is <1 or >512))
            throw new InvalidDataException("Invalid reader media guide.");
        return guide;
    }

    internal void Apply(BookEdition book, StoryGeography? geography, string digest, IReadOnlyDictionary<string,byte[]> hashes,
        Dictionary<string,string> files, Dictionary<string,string> approved)
    {
        if (BookId != book.Id || Edition != book.Edition || Digest != digest)
            throw new InvalidDataException("Reader media belongs to a different edition.");
        foreach (var stop in Stops)
        {
            if (geography?.Place(stop.PlaceId) is null || !files.ContainsKey(stop.File) ||
                !approved.TryGetValue(stop.File,out var reviewed) || !reviewed.Equals(stop.Sha256,StringComparison.OrdinalIgnoreCase) ||
                !book.WalkStops.TryAdd(stop.PlaceId,new(stop.File,stop.Arrival,new(stop.Inspect,stop.Observation),stop.Minutes)))
                throw new InvalidDataException("A map stop requires a known place and an approved, unchanged image.");
        }
        foreach (var group in OmittedSounds.GroupBy(x=>x.SceneId))
        {
            if (book.FindScene(group.Key) is not { } target ||
                group.Any(x=>target.PassageSounds?.Any(s=>s.Cue==x.Cue && s.Start==x.Start)!=true))
                throw new InvalidDataException("The selected source sound is no longer present.");
            target.OmittedSounds=group.Select(x=>(x.Cue,x.Start)).ToHashSet();
        }
        var known = book.Characters.Select(c=>c.Id).Concat(book.Scenes.SelectMany(s=>s.Speakers.Select(p=>p.Id)))
            .Concat(book.Scenes.SelectMany(s=>s.People.Select(p=>p.Id))).ToHashSet(StringComparer.Ordinal);
        foreach (var portrait in Portraits)
        {
            if (!portrait.Roles.All(known.Contains) || !hashes.TryGetValue(portrait.File,out var hash) ||
                !portrait.Sha256.Equals(Convert.ToHexString(hash),StringComparison.OrdinalIgnoreCase) ||
                !files.ContainsKey(portrait.File) &&
                Path.GetFileNameWithoutExtension(portrait.File) != "cast-" + Convert.ToHexStringLower(hash))
                throw new InvalidDataException("Unknown reader portrait or mismatched asset hash.");
            files.TryAdd(portrait.File,portrait.File);
            approved.TryAdd(portrait.File,portrait.Sha256);
        }

        foreach (var chapter in book.Scenes.Where(s=>s.HistoryScope==null).GroupBy(s=>s.Chapter))
        {
            var cast = new Dictionary<string,(string File,bool Replace)>(StringComparer.Ordinal);
            foreach (var portrait in Portraits.Where(p=>chapter.Key >= p.FromChapter && chapter.Key <= p.ToChapter))
                foreach (var role in portrait.Roles)
                    if (!cast.TryAdd(role,(portrait.File,portrait.Replace)))
                        throw new InvalidDataException("Overlapping reader portrait assignments.");
            if (cast.Count > 0)
                foreach (var scene in chapter) scene.ReaderPortraits = cast;
        }
        var sources = book.Scenes.Where(s => !s.Ending && s.ViewpointId == "source-narrator")
            .ToLookup(s => s.Chapter);
        foreach (var plate in Plates)
        {
            if (book.FindScene(plate.SceneId) is not { } scene ||
                scene.PlateEvidence is not null || plate.Start > scene.Passage.Length - plate.Length ||
                scene.Passage.AsSpan(plate.Start,plate.Length).IsWhiteSpace())
                throw new InvalidDataException("Invalid chapter illustration placement.");
            // A standalone account may share a reviewed picture from its own
            // chapter. The edition digest binds both passages and the image.
            if (scene.Image != plate.File)
            {
                if (scene.ViewpointId == "source-narrator" || scene.Ending || PassageLayout.HasPlate(scene) ||
                    !files.ContainsKey(plate.File) || !hashes.TryGetValue(plate.File, out var hash) ||
                    !sources[scene.Chapter].Any(s => s.Image == plate.File ||
                        s.Insets?.Any(i => i.File == plate.File) == true))
                    throw new InvalidDataException("A viewpoint picture must come from its own chapter.");
                approved.TryAdd(plate.File, Convert.ToHexString(hash));
                scene.ReviewedOpeningPlate = plate.File;
            }
            scene.PlateEvidence = (plate.Start,plate.Start+plate.Length);
        }
    }
}
