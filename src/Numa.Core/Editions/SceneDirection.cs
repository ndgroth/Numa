using System.Text.Json.Serialization;

namespace Numa.Core;

// The cue must appear in this passage. Only controlled techniques enter the
// style prompt. The optional paragraph belongs to the resolved action.
public sealed record SceneDirection(string Cue, IReadOnlyDictionary<string,string> Techniques)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public NarrativeReturn? Return { get; init; }
    [JsonIgnore] public bool RequiresMotiveFormat => Return!=null ||
        Techniques?.Keys.Any(k=>k is "attention" or "anticipation" or "judgment")==true;

    public static IReadOnlyDictionary<string,IReadOnlyList<string>> Vocabulary { get; } =
        new Dictionary<string,IReadOnlyList<string>>(StringComparer.Ordinal)
        {
            ["tradition"]=["psychological suspense","dark romance","adult romance","erotic fiction","gothic fiction",
                "psychological horror","domestic suspense","material study","consensual power exchange","transformation",
                "literary fiction","social drama"],
            ["phase"]=["anticipation","encounter","immediate response","aftermath","long-term change"],
            ["distance"]=["observational","close","intimate"],
            ["psychology"]=["outward behaviour","interior","conflicting feelings"],
            ["pace"]=["compressed","measured","extended"],
            ["sensory"]=["sparse","selective","detailed"],
            ["material"]=["incidental","foreground","recurring motif"],
            ["intensity"]=["restrained","uneasy","intense"],
            ["dialogue"]=["minimal","balanced","conversation-led"],
            ["subtext"]=["direct","implicit","unresolved"],
            ["attention"]=["the task","a familiar gesture","a missing detail","an ordinary sound","another person's response"],
            ["anticipation"]=["hold the pause","delay recognition","release the tension","interrupt the expectation"],
            ["judgment"]=["withhold the explanation","allow self-justification","leave conflicting accounts open"],
            ["detail"]=["implied","source level","authored only"],
            ["consequence"]=["brief","practical cost","lingering effect"]
        }.AsReadOnly();

    public bool Valid(string passage) => Cue is { Length:>=6 and <=240 } && Cue==Cue.Trim() &&
        Cue.Any(char.IsLetter) && !Cue.Any(char.IsControl) && passage.Contains(Cue,StringComparison.Ordinal) &&
        Recognised(Techniques);

    internal static bool Recognised(IReadOnlyDictionary<string,string>? choices) =>
        choices is { Count:>0 } && choices.Count<=Vocabulary.Count &&
        choices.All(p=>Vocabulary.TryGetValue(p.Key,out var values) && values.Contains(p.Value));

    internal IReadOnlyDictionary<string,string> For(BookEdition book,Scene scene,Reading state)
    {
        if (Return is not {} change || !change.Applies(book,scene,state,Cue,change.ActionId)) return Techniques;
        var result=new Dictionary<string,string>(Techniques,StringComparer.Ordinal);
        foreach (var (key,value) in change.Techniques) result[key]=value;
        return result;
    }
}

public sealed partial class Scene
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public SceneDirection? Direction { get; init; }
}
