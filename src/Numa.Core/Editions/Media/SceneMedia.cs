namespace Numa.Core;

public sealed record PassageInset(string File, string Sha256, string AfterText, string Alt, string Side);

// A direction can depend only on information already available to this listener.
// Facts, item conditions and numeric tracks are defined by the edition.
public sealed record MediaCondition
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? Wearing { get; init; }
    public string? Environment { get; init; }
    public IReadOnlyList<string> Facts { get; init; } = [];
    public IReadOnlyDictionary<string,string> Items { get; init; } = new Dictionary<string,string>();
    public IReadOnlyDictionary<string,decimal> Situations { get; init; } = new Dictionary<string,decimal>();

    internal bool Matches(Scene scene,Reading state) =>
        (Wearing == null || Wearing.All(key => Wardrobe.Visible(scene,state,key))) &&
        (Environment is null || state.Environment?.Kind == Environment) &&
        Facts.All(state.Facts.Contains) &&
        Items.All(p => WorldRules.ItemCondition(state,p.Key) == p.Value && IncidentalActions.VisibleInScene(scene,state,p.Key)) &&
        Situations.All(p => Core.Situations.Last(state,p.Key,scene.ViewpointId)?.Value == p.Value);
}

public sealed record VoiceDirection(string CharacterId,string Delivery,MediaCondition When,int? LineStart = null);
public sealed record SoundPosition(double Pan,double Metres,string Material = "open");
public sealed record MusicDirection(string Theme,string Mood,double Tension);
public sealed record SpatialCue(int Start,string Cue,SoundPosition From,SoundPosition? To = null,MediaCondition? When = null);

// Review binds a specific set of depicted characters and a specific file to
// an appearance. A portrait has one subject; a plate may depict an empty room.
public sealed record ReviewedImage(string File,string Sha256,IReadOnlyList<string> Subjects,MediaCondition When,
    string? PortraitFor = null,int? Arrival = null)
{
    public const int MaximumBytes = 24 * 1024 * 1024;
}

public sealed record SceneMedia
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public MusicDirection? Music { get; init; }
    public IReadOnlyList<VoiceDirection> Voices { get; init; } = [];
    public IReadOnlyList<SpatialCue> Sounds { get; init; } = [];
    public IReadOnlyList<ReviewedImage> Images { get; init; } = [];

    public string? Delivery(Scene scene,Reading state,string speaker,int? start) =>
        Voices.FirstOrDefault(d => d.CharacterId == speaker && (d.LineStart is null || d.LineStart == start) &&
            d.When.Matches(scene,state))?.Delivery;

    public SpatialCue? Position(Scene scene,Reading state,PassageSound sound) =>
        Sounds.FirstOrDefault(s => s.Start == sound.Start && s.Cue == sound.Cue && s.When?.Matches(scene,state) != false);

    public string? Image(Scene scene,Reading state,string? portraitFor,string? original)
    {
        if (Images.Count == 0) return original;
        var choices = Images.Where(i => i.PortraitFor == portraitFor).ToArray();
        if (choices.Length == 0) return original;
        var facts = choices.SelectMany(i=>i.When.Facts).Where(state.Facts.Contains).Distinct().ToArray();
        var outfits = choices.SelectMany(i=>i.When.Wearing ?? []).Distinct().ToArray();
        var worn = outfits.Where(key=>Wardrobe.Visible(scene,state,key)).ToArray();
        var tracks = choices.SelectMany(i=>i.When.Situations.Keys).Distinct()
            .Where(id => Situations.Last(state,id,scene.ViewpointId)?.Value is not null).ToArray();
        var items = state.ItemConditions?.Keys.Where(id => IncidentalActions.VisibleInScene(scene,state,id) &&
            (portraitFor is null || choices.Any(i=>i.When.Items.ContainsKey(id)))).ToArray() ?? [];
        var arrival = SceneContinuity.ArrivalIndex(scene,state);
        var environment = state.Environment?.Kind;
        if (portraitFor is not null && !choices.Any(i => i.When.Environment != null)) environment = null;
        if (environment == "quiet" && !choices.Any(i => i.When.Environment == "quiet")) environment = null;
        // A picture approved for a coat or a storm alone is not approval for
        // both together. Reject incomplete combinations and moved objects.
        if (portraitFor is null && SceneContinuity.ChangedClaims(scene,state) is { } changes &&
            changes.Any(n => scene.Claims[n] is not SituationClaim claim || !tracks.Contains(claim.SituationId))) return null;
        foreach (var image in choices)
        {
            if (image.Arrival != arrival || image.When.Environment != environment ||
                !worn.All(key=>image.When.Wearing?.Contains(key)==true) ||
                !image.When.Matches(scene,state) || !facts.All(image.When.Facts.Contains) ||
                !tracks.All(image.When.Situations.ContainsKey) || !items.All(image.When.Items.ContainsKey) ||
                image.Subjects.Any(id => id != scene.ViewpointId && !scene.People.Any(p => p.Id == id))) continue;
            return image.File;
        }
        return outfits.Length == 0 && facts.Length == 0 && tracks.Length == 0 && items.Length == 0 && environment is null && arrival is null
            ? original : null;
    }
}
