using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using Numa.Core;

namespace Numa.Web.Services;

// A location can select the character of a background. It cannot establish
// weather, people, activity, a particular vehicle or an unvisited destination.
internal sealed partial record AcousticSite(string Kind, string Precision, int? Word)
{
    [JsonIgnore]
    internal int After { get; init; }
    internal string? Profile { get; init; }
    internal string Signature { get; init; } = "";
    internal string? Neighbour { get; init; }
    internal double Metres { get; init; }
    internal int? NeighbourWord { get; init; }

    internal static string Fingerprint(string? bookId, string placeId) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"soundscape-1\0{bookId}\0{placeId}")).AsSpan(0,12));

    internal static AcousticSite? Disclosed(PublishedBook edition, SavedRun reading, Scene role, int from, int through)
    {
        var state = reading.State;
        var moment = reading.Moments[^1];
        if (reading.EditionDigest != edition.Digest || edition.Geography is not { Version: 3 } map || role.Id != state.SceneId ||
            role.Id != moment.SceneId || role.ViewpointId != moment.ViewpointId || state.Branch != null ||
            ReadingWorld.Position(state) >= 0 || moment.Repair != null || moment.Detour != null ||
            moment.ChangedClaims is { Count: > 0 } || PovChoices.IsPicker(edition.Book,role) ||
            ReadingGeography.Site(map,edition.Book,role,moment,state.Revision,out var after) is not { } site ||
            site.SceneId != role.Id || after <= 0 || after > through ||
            map.Place(site.PlaceId) is not { Precision: "approximate" or "fictional" or "verified" } place ||
            !PassageSafety.Allows(edition.Book,role,state,place.Name) || Classify(place) is not { } setting) return null;

        int? word = after <= from ? null : ChoiceWindow.WordCount(moment.Text.AsSpan(0,after)) - 1;
        if (word < 0) return null;
        var current = new AcousticSite(setting.Setting,place.Precision,word)
        {
            After=after, Profile=setting.Profile, Signature=Fingerprint(edition.Book.Id,place.Id)
        };
        if (current.Kind is "waterfront" or "garden") return current;

        // A map pin can appear early, but a list of other places is public
        // only after the whole passage. Earlier visits belong to this voice
        // and continuity alone. Never search the atlas for hidden neighbours.
        var closest = current;
        var checkedPlaces = new HashSet<string>(StringComparer.Ordinal) { place.Id };
        void Consider(string id, int? onset)
        {
            if (checkedPlaces.Count >= 64 || !checkedPlaces.Add(id) ||
                map.Place(id) is not { } other || Classify(other) is not { Setting:"waterfront" or "garden" } nearby)
                return;
            var metres = Math.Round(place.Point.DistanceTo(other.Point));
            if (metres > (nearby.Setting=="garden" ? 75 : 500) ||
                closest.Neighbour != null && closest.Metres <= metres ||
                !PassageSafety.Allows(edition.Book,role,state,other.Name)) return;
            closest = current with { Neighbour=nearby.Setting, Metres=metres, NeighbourWord=onset };
        }

        for (var back=1; back<=12 && back<reading.Moments.Count && checkedPlaces.Count<64; back++)
        {
            var prior = reading.Moments[^(back+1)];
            if (prior.Detour != null || prior.ViewpointId != role.ViewpointId ||
                edition.Book.FindScene(prior.SceneId) is not { } previous || previous.ViewpointId != role.ViewpointId ||
                previous.HistoryScope != role.HistoryScope || map.At(previous.Id) is not { } previousSite ||
                previousSite.PlaceId == place.Id && previousSite.KnownPlaces.Count == 0 ||
                ReadingGeography.Site(map,edition.Book,previous,prior,state.Revision-back,out _) == null)
                continue;
            Consider(previousSite.PlaceId,word);
            if (prior.ReadThrough == null && (prior.SourceOffset is null or 0 || prior.Narration != null))
                foreach (var id in previousSite.KnownPlaces.Take(16)) Consider(id,word);
        }
        if (through==moment.Text.Length && moment.ReadThrough==null &&
            (moment.SourceOffset is null or 0 || moment.Narration != null) && site.KnownPlaces.Count>0)
        {
            var lastWord = ChoiceWindow.WordCount(moment.Text.AsSpan()) - 1;
            foreach (var id in site.KnownPlaces.Take(16)) Consider(id,lastWord);
        }
        return closest;
    }
}
