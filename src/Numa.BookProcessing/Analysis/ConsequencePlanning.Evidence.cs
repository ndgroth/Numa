using Numa.Core;

namespace Numa.BookStudio;

internal static partial class ConsequencePlanning
{
    private static bool Short(string? text,int max=240) =>
        text != null && StudioSource.Short(text,max) && !text.Any(char.IsControl) && text.Any(char.IsLetterOrDigit);

    private static bool Cited(Visit site,string phrase) =>
        Short(phrase,100) && phrase.Length >= 6 &&
        site.Evidence.Quote.IndexOf(phrase,StringComparison.Ordinal) is >=0 and var index &&
        site.Evidence.Quote.LastIndexOf(phrase,StringComparison.Ordinal) == index;

    private static bool Same(string first,string second) => StudioSource.Key(first) == StudioSource.Key(second);

    private static bool PublicText(AdaptedScene scene,SettingProfile setting,string label,string outcome,string cue)
    {
        if (!Short(label,100) || !Short(outcome,300) || Same(label,outcome) ||
            scene.Exploration?.ConflictsWith([label]) == true || scene.AdditionalExploration?.ConflictsWith([label]) == true ||
            scene.Choices.Any(c => Same(label,c.Label) || Same(outcome,c.Outcome))) return false;
        var text = label+" "+outcome;
        return text.Contains(cue,StringComparison.OrdinalIgnoreCase) &&
            !setting.ExcludedTerms.Any(t => text.Contains(t,StringComparison.OrdinalIgnoreCase));
    }

    private static bool ValidPlan(Site site,Design plan,SettingProfile setting)
    {
        bool Valid(Link link) => link != null &&
            link.Method is "record" or "observe" or "practise" or "prepare" or "choose" or "request" or "assist" or
                "entrust" or "disclose" or "withhold" &&
            Cited(site.Opening,link.Cue) && Cited(site.Later,link.LaterCue) &&
            Short(link.Requirement,200) && PublicText(site.Later.Scene,setting,link.Label,link.Outcome,link.LaterCue);
        return Cited(site.Opening,plan.Constraint) && Short(plan.Compatibility,300) &&
            Valid(plan.First) && Valid(plan.Second) && !Same(plan.First.Cue,plan.Second.Cue) &&
            !Same(plan.First.Label,plan.Second.Label) && !Same(plan.First.Outcome,plan.Second.Outcome) &&
            !Same(plan.First.Requirement,plan.Second.Requirement);
    }

    private static bool ValidOpening(Site site,Design plan,Opening pair,SettingProfile setting)
    {
        var scene = site.Opening.Scene;
        bool Valid(Move move,Link link) => move != null && Short(move.Motivation) && Short(move.Cost) &&
            !Same(move.Motivation,move.Cost) && PublicText(scene,setting,move.Label,move.Outcome,link.Cue);
        if (!Valid(pair.First,plan.First) || !Valid(pair.Second,plan.Second) ||
            Same(pair.First.Label,pair.Second.Label) || Same(pair.First.Outcome,pair.Second.Outcome) ||
            Same(pair.First.Cost,pair.Second.Cost)) return false;
        var openingText = string.Join(" ",pair.First.Label,pair.First.Outcome,pair.Second.Label,pair.Second.Outcome);
        var publicText = string.Join(" ",openingText,plan.First.Label,plan.First.Outcome,plan.Second.Label,plan.Second.Outcome);
        foreach (var reaction in new[] { pair.First.Reaction,pair.Second.Reaction }.OfType<Response>())
        {
            if (!Short(reaction.Behavior) || !Short(reaction.Memory) ||
                publicText.Contains(reaction.Memory,StringComparison.OrdinalIgnoreCase) ||
                reaction.Behavior.Contains(reaction.Memory,StringComparison.OrdinalIgnoreCase)) return false;
            publicText += " "+reaction.Behavior;
            openingText += " "+reaction.Behavior;
        }
        foreach (var link in new[] { plan.First,plan.Second })
            if (openingText.Contains(link.Label,StringComparison.OrdinalIgnoreCase) ||
                !scene.Passage.Contains(link.LaterCue,StringComparison.OrdinalIgnoreCase) &&
                    openingText.Contains(link.LaterCue,StringComparison.OrdinalIgnoreCase)) return false;
        foreach (var note in new[] { pair.First.Motivation,pair.Second.Motivation,pair.First.Cost,pair.Second.Cost,
            plan.First.Requirement,plan.Second.Requirement,plan.Compatibility })
            if (publicText.Contains(note,StringComparison.OrdinalIgnoreCase)) return false;
        return true;
    }

    private static Person[] Witnesses(Visit visit,IReadOnlyDictionary<string,CastProfile> cast) =>
        visit.Scene.Present.Where(id => id != visit.Scene.Viewpoint && cast.ContainsKey(id))
            .Where(id => visit.Evidence.Quote.Contains(cast[id].Name,StringComparison.Ordinal))
            .Distinct().Take(4).Select((id,i) => new Person(i+1,cast[id].Name)).ToArray();

    private static SceneChoice? Bind(Site site,Link link,Move move,Person[] witnesses,IReadOnlyDictionary<string,CastProfile> cast)
    {
        var start = site.Opening;
        var choice = new SceneChoice(move.Label,move.Outcome,"",null,null,link.Label,link.Outcome)
        {
            ChoiceEvidence=new(start.Evidence.ParagraphId,link.Cue),
            CallbackTarget=new(site.Later.Scene.Order,new(site.Later.Evidence.ParagraphId,link.LaterCue)),
            RecoveredFromReview=true
        };
        if (move.Reaction is not {} response) return choice;
        if (witnesses.FirstOrDefault(w => w.Number == response.Recipient) is not {} who ||
            !Cited(start,response.Evidence) || !response.Evidence.Contains(who.Name,StringComparison.Ordinal) ||
            !Short(response.Emotion,80) || !Short(response.Contact,300) ||
            start.Scene.Present.Where(id => cast[id].Name == who.Name).ToArray() is not [var recipient]) return null;
        var effect = new EmotionalEffect(recipient,response.Emotion,response.Memory,response.Behavior);
        var cited = new CitedEmotionalReaction(effect,new(start.Evidence.ParagraphId,response.Evidence),response.Contact);
        var names = cast[recipient].Aliases.Append(who.Name);
        var others = cast.Values.Where(c => c.Id != recipient).SelectMany(c => c.Aliases.Append(c.Name));
        return cited.Problem(choice,start.Scene.Viewpoint,names,others) == null
            ? choice with { EmotionalReaction=cited } : null;
    }
}
