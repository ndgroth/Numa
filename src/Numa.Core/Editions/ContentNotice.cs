using System.Text.Json.Serialization;

namespace Numa.Core;

// Public, spoiler-free editorial guidance. No character or world rules depend on it.
public sealed record ContentNotice(string Text,int Intensity=0,int Language=0,int Detail=0)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public int Violence { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public int SexualContent { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? Summary { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public bool AdultsOnly { get; init; }
    [JsonIgnore] public bool RequiresThematicFormat => Violence!=0 || SexualContent!=0 || AdultsOnly || Summary!=null;
    [JsonIgnore] public bool Valid => !string.IsNullOrWhiteSpace(Text) && Text.Length<=180 &&
        !Text.Any(char.IsControl) && Intensity is >=0 and <=3 && Language is >=0 and <=3 && Detail is >=0 and <=3 &&
        Violence is >=0 and <=3 && SexualContent is >=0 and <=3 &&
        (Summary==null || !string.IsNullOrWhiteSpace(Summary) && Summary.Length<=600 && !Summary.Any(char.IsControl));
}

public sealed partial class Scene
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public ContentNotice? ContentNotice { get; init; }
}
