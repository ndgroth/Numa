using Numa.Core;

namespace Numa.BookStudio.Pages;

internal static class ExpansionEdit
{
    internal static StudioDraft Apply(StudioDraft draft,ImportedBook source,int index,IFormCollection form)
    {
        string Field(string name)=>form["expansion."+name].ToString().Trim();
        var scene=draft.Scenes[index];
        if (!int.TryParse(Field("target"),out var position) || position<0 || position>scene.Choices.Count)
            throw new InvalidDataException("Choose the scene opening or one of its voluntary stages.");
        int? choice=position==0 ? null : position;
        if (Field("mode")=="withdraw") return ExpansionReview.Apply(draft,source,index,choice,null,null);
        if (Field("mode")!="approve" || !int.TryParse(Field("source"),out var reference) ||
            reference<0 || reference>=scene.Evidence.Count || Field("adults")!="yes" || Field("voluntary")!="yes" ||
            Field("reviewed")!="yes")
            throw new InvalidDataException("Verify both ages, voluntary agreement, and the exact passage for this optional expansion.");
        var partner=Field("partner");
        var first=Field("first");
        var second=Field("second");
        if (position==0)
        {
            var speech=new List<SpokenQuote>(scene.Speech);
            foreach (var statement in new[]{new SpokenQuote(scene.Viewpoint,first),new SpokenQuote(partner,second)})
            {
                if (!SpeechAttribution.IsQuotedLine(statement.Quote) || !scene.Passage.Contains(statement.Quote,StringComparison.Ordinal) ||
                    speech.Any(s=>s.Quote==statement.Quote && s.CharacterId!=statement.CharacterId))
                    throw new InvalidDataException("Paste each speaker’s exact affirmative statement, including quotation marks.");
                if (!speech.Contains(statement)) speech.Add(statement);
            }
            if (speech.Count>32) throw new InvalidDataException("A scene supports up to 32 attributed lines.");
            draft.Scenes[index]=scene with {Speech=speech};
        }
        else
        {
            var stage=scene.Choices[position-1].Participation;
            if (stage is not { Kind:"voluntary",Stage:not null } ||
                scene.Choices.FirstOrDefault(c=>c.Participation?.Scope==stage.Scope &&
                    c.Participation?.Kind=="agreed")?.Participation is not {Roles.Intimate:true,PartnerEvidence:{ } other} grant)
                throw new InvalidDataException("A stage needs a current adult agreement with both speakers’ words.");
            partner=stage.Scope.PartnerId;
            first=grant.Evidence;
            second=other;
        }
        return ExpansionReview.Apply(draft,source,index,choice,scene.Evidence[reference],
            new(Field("cue"),partner,first,second,true,true));
    }
}
