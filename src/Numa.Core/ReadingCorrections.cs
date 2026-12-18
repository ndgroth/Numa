using System.Globalization;

namespace Numa.Core;

public sealed record CorrectionTarget(string Key,string Label,string Current,IReadOnlyList<string> Alternatives);

public static class ReadingCorrections
{
    public static IEnumerable<CorrectionTarget> Targets(BookEdition book,Reading state)
    {
        if (book.FindScene(state.SceneId) is not { } scene || !ReaderIntentions.Available(scene,state)) yield break;
        foreach (var concept in ReadingConcepts.Visible(scene,state).Where(c=>c.Alternatives.Count>0))
            yield return new($"concept.{concept.Id}",concept.Label,concept.Value,concept.Alternatives);
        foreach (var definition in book.Situations.Where(d=>d.SubjectId==scene.ViewpointId && d.ShowValue))
        {
            var latest=Situations.Last(state,definition.Id);
            if (latest?.Value is not decimal number || !Situations.HasCurrentKnowledge(state,latest,scene.ViewpointId)) continue;
            yield return new("amount."+definition.Id,definition.Label,number.ToString(CultureInfo.InvariantCulture),[]);
        }
        foreach (var (index,m) in state.CharacterMemories.Index().Reverse().Where(x=>
            x.Item.CharacterId==scene.ViewpointId && x.Item.Kind is "observed-detail" or "inferred" or "account-inferred" or "account-mistaken" &&
            x.Item.Item.Length is >0 and <=240 && x.Item.ConceptOrigin==null && ReadingConcepts.Remembered(state,x.Item)).Take(12))
            yield return new($"memory.{index}","Personal recollection",m.Item,[]);
    }

    public static (StoryAction Action,Reading State) Correct(BookEdition book,Reading state,string command)
    {
        int split=command.IndexOf('=');
        var target=split>0 ? Targets(book,state).FirstOrDefault(t=>t.Key==command[..split].Trim()) : null;
        var scene=book.FindScene(state.SceneId)!.At(state);
        var value=split<0 ? "" : command[(split+1)..].Trim();
        if (target==null || value.Length is 0 or >240 || value==target.Current || value.Any(char.IsControl) ||
            target.Alternatives.Count!=0 && !target.Alternatives.Contains(value))
            throw new InvalidOperationException("Choose a visible detail and supply a different supported value.");
        var parts=target.Key.Split('.',2);
        var key=parts[1];
        var viewer=scene.ViewpointId;
        SituationChange[] updates=[];
        var memories=state.CharacterMemories;
        ConceptEvent? concept=null;
        if (parts[0]=="amount")
        {
            if (!decimal.TryParse(value,NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture,out var number))
                throw new InvalidOperationException("Enter a number using a decimal point.");
            value=number.ToString(CultureInfo.InvariantCulture);
            if (number==Situations.Last(state,key)?.Value) throw new InvalidOperationException("This value is unchanged.");
            updates=[new(key){Set=number,KnownTo=[viewer]}];
        }
        else if (parts[0]=="concept") concept=new(int.Parse(key,CultureInfo.InvariantCulture),value,Correction:true);
        else
        {
            if (!PassageSafety.Allows(book,scene,state,value))
                throw new InvalidOperationException("This recollection contradicts the available evidence.");
            var index=int.Parse(key,CultureInfo.InvariantCulture);
            memories=[..memories];
            memories[index]=memories[index] with { Item=value,Revision=state.Revision+1 };
        }
        var action=new StoryAction
        {
            Id="correct-reading", Label="Correct "+target.Label, Passage=$"{target.Label} — {value}",
            Concept=concept, SituationChanges=updates,IsReaderControl=true
        };
        if (!Situations.Eligible(book,scene,state,action)) throw new InvalidOperationException("This is outside the established scale.");
        var receipt=new ReadingCorrection(state.Revision+1,viewer,parts[0],key,target.Current,value);
        var result=StoryEngine.ApplyResolved(book,state with
            { CharacterMemories=memories,Corrections=[..state.Corrections,receipt] },action);
        return (action,result);
    }
}
