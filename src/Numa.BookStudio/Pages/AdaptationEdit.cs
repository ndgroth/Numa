using Numa.Core;

namespace Numa.BookStudio.Pages;

internal static class AdaptationEdit
{
    internal static readonly string[] Stances=["adapt","resist","strategic","resigned","prefer","uncertain"];
    internal static readonly string[] Phases=["starting","practised","guarded","mixed","interrupted"];

    internal static AdaptationCondition? Condition(IFormCollection form,string prefix)
    {
        string? Value(string name)=>form[prefix+name].ToString().Trim() is {Length:>0} value ? value : null;
        var stance=Value("stance");
        var phase=Value("phase");
        return stance==null && phase==null ? null : new(stance,phase);
    }

    internal static PrivateAdaptationPlan Read(IFormCollection form)
    {
        string Text(string key)=>form["inner.arc."+key].ToString().Trim();
        int Number(string key)=>int.TryParse(Text(key),out var n) ? n :
            throw new InvalidDataException($"Choose a number for {key} in the routine.");
        var occasions=new List<PriorEncounter>();
        for (int i=0;i<8;i++)
        {
            string key=$"past{i}.";
            if (Text(key+"order").Length==0 && Text(key+"choice").Length==0 &&
                Text(key+"cue").Length==0 && Text(key+"meaning").Length==0) continue;
            occasions.Add(new(Number(key+"order"),Number(key+"choice"),Text(key+"cue"),
                Text(key+"effect"),Text(key+"meaning")));
        }
        var positions=new List<SelfAssessment>();
        for (int i=0;i<3;i++)
        {
            string stance=Text($"position{i}.stance"), meaning=Text($"position{i}.meaning");
            if (stance.Length>0 || meaning.Length>0) positions.Add(new(stance,meaning));
        }
        var reflections=new Dictionary<string,string>();
        foreach (var phase in Phases)
            if (Text("now."+phase) is {Length:>0} text) reflections.Add(phase,text);
        var decisions=new List<AdaptationFollowUp>();
        for (int i=0;i<6;i++)
        {
            var key=$"next{i}.";
            if (Text(key+"choice").Length==0) continue;
            var condition=Condition(form,"inner.arc."+key) ??
                throw new InvalidDataException("A linked decision needs a recorded experience or a chosen position.");
            decisions.Add(new(Number(key+"choice"),condition));
        }
        return new(Text("routine"),Number("familiar"),Number("sensitive"),
            Text("recovery").Length==0 ? null : Number("recovery"),occasions,positions,
            reflections.Count==0 ? null : reflections,decisions);
    }
}
