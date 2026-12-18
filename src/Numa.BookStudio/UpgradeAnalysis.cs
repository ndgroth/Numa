using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.BookStudio;

// Rerun local analysis on exact published passages. Interpretations do not
// grant an ability, change a character's identity or add a new story event.
internal sealed class UpgradeAnalysis(BookEdition source)
{
    internal sealed record Anchor(string File,string? Scene,string Field,string Kind,string Basis,string Value,
        int? Start = null,int? Length = null);
    internal List<Anchor> Evidence { get; } = [];
    private readonly LegacyUpgrade? legacy = LegacyUpgrade.For(source);
    private readonly IReadOnlySet<string> feminineNames = SoundDirector.FeminineSoundNames(source);
    private readonly HashSet<string> recurring = source.Scenes.Where(CanScore)
        .GroupBy(Place,StringComparer.Ordinal).Where(g=>g.Count()>1).Select(g=>g.Key).ToHashSet(StringComparer.Ordinal);

    internal void SetDefaults(JsonObject document)
    {
        if (source.NarrativeStyle==null)
        {
            document["narrativeStyle"] = new JsonObject
            {
                ["perspective"]="Follow the current passage and viewpoint.",
                ["tense"]="Follow the supplied passage.",
                ["tone"]="Preserve the diction of the supplied passage."
            };
            Evidence.Add(new("book.json",null,"narrativeStyle","default","compatibility","preserve passage"));
        }
        if (legacy!=null)
        {
            document["incidentalPolicy"] = JsonSerializer.SerializeToNode(legacy.Policy,JsonSerializerOptions.Web);
            Evidence.Add(new("book.json",null,"incidentalPolicy","default","compatibility","legacy policy"));
        }
    }

    internal void Enrich(string file,JsonObject node)
    {
        var scene = source.FindScene(node["id"]!.GetValue<string>()) ?? throw new InvalidDataException("Unknown source scene.");
        if (legacy?.SceneEnvironments.TryGetValue(scene.Id,out var setting)==true)
        {
            node["environments"] = new JsonArray(setting);
            Evidence.Add(new(file,scene.Id,"location","environment","compatibility",setting));
        }
        if (scene.Ending || scene.Id=="choose-viewpoint" || !WorldRules.CanSense(scene,scene.ViewpointId,"hearing")) return;

        if (CanScore(scene) && scene.Media?.Music==null && recurring.Contains(Place(scene)))
        {
            // A repeated location gets a stable motif, with the same neutral
            // starting mood the player uses before evaluating the visible page.
            var theme = "setting-"+Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Place(scene))))[..16];
            var media = node["media"]?.AsObject();
            if (media==null) node["media"] = media = [];
            media["music"] = JsonSerializer.SerializeToNode(new MusicDirection(theme,"still",.2),JsonSerializerOptions.Web);
            Evidence.Add(new(file,scene.Id,scene.PlaceId==null ? "location" : "placeId","theme","proposal",theme));
        }

        EnrichSound(file,node);

        var added = NewLines(source,scene).ToArray();
        if (added.Length==0) return;
        node["speech"] = JsonSerializer.SerializeToNode(scene.Speech.Concat(added).OrderBy(l=>l.Start),JsonSerializerOptions.Web);
        foreach (var line in added)
            Evidence.Add(new(file,scene.Id,"passage","speaker","inferred",line.CharacterId,line.Start,line.Length));
    }

    private static bool CanScore(Scene scene) => !scene.Ending && scene.Id!="choose-viewpoint" &&
        scene.Ambience!=StorySound.Silence && scene.Interventions.Count==0 && scene.ViewpointId!="source-narrator" &&
        WorldRules.CanSense(scene,scene.ViewpointId,"hearing");

    private static string Place(Scene scene) => scene.PlaceId!=null ? "id/"+scene.PlaceId : "location/"+scene.Location;

    internal void EnrichSound(string file,JsonObject node,bool describeUnmatched = false)
    {
        var scene = source.FindScene(node["id"]!.GetValue<string>()) ?? throw new InvalidDataException("Unknown source scene.");
        if (scene.Ending || scene.Id=="choose-viewpoint" || !WorldRules.CanSense(scene,scene.ViewpointId,"hearing") ||
            SoundDirector.IsExposition(scene.Location,scene.Passage)) return;
        var existing = scene.PassageSounds ?? [];
        var cues = SoundDirector.MergeSourceSounds(scene.Passage,existing,feminineNames,describeUnmatched);
        var added = cues.Except(existing).ToArray();
        if (added.Length==0) return;
        node["passageSounds"] = JsonSerializer.SerializeToNode(cues,JsonSerializerOptions.Web);
        foreach (var cue in added)
            Evidence.Add(new(file,scene.Id,"passage","sound","inferred",cue.Cue,cue.Start,cue.Length));
    }

    private static IEnumerable<SpokenSpan> NewLines(BookEdition book,Scene scene)
    {
        // Leave dynamic recognition and changing casts to the active reading.
        if (scene.World?.Reality!=null || scene.World?.Social!=null) yield break;
        var cast = DialogueCast.For(book,scene,scene.Speech);
        if (cast.Count==0) yield break;
        var names = DialogueCast.Candidates(book,scene,cast);
        var position = 0;
        var existing = 0;
        foreach (var end in scene.Interventions.Select(c=>c.Offset).Distinct().Order().Append(scene.Passage.Length))
        {
            // Never bind a quotation to a name appearing beyond a decision.
            foreach (var found in SpeechAttribution.Find(scene.Passage[position..end],names))
            {
                var line = found with { Start = found.Start+position };
                while (existing<scene.Speech.Count && scene.Speech[existing].Start+scene.Speech[existing].Length<=line.Start) existing++;
                if (existing<scene.Speech.Count && scene.Speech[existing].Start<line.Start+line.Length) continue;
                if (!CharacterDialogue.CanQuote(scene,line.CharacterId)) continue;
                if (line.CharacterId!=scene.ViewpointId && !scene.People.Any(p=>p.Id==line.CharacterId) &&
                    !scene.Speakers.Any(p=>p.Id==line.CharacterId) &&
                    !scene.Actions.Any(a=>a.Id.StartsWith($"enter-role.{line.CharacterId}.",StringComparison.Ordinal))) continue;
                yield return line;
            }
            position = end;
        }
    }
}
