using Numa.Core;

namespace Numa.BookStudio.Pages;

internal static class SceneDirectionEdit
{
    internal static EditorialDirection? Read(AdaptedScene scene,IFormCollection form,string passage,StudioDraft? draft=null)
    {
        if (!form.ContainsKey("directionCue")) return scene.Direction;
        if (form["clearDirection"]=="yes") return null;
        static Dictionary<string,string> Values(IEnumerable<string> names,IFormCollection fields,string prefix) =>
            names.Select(k=>(Key:k,Value:fields[prefix+k].ToString().Trim())).Where(p=>p.Value.Length>0)
                .ToDictionary(p=>p.Key,p=>p.Value,StringComparer.Ordinal);
        var techniques=Values(SceneDirection.Vocabulary.Keys,form,"style.");
        var notes=Values(EditorialDirection.Fields,form,"brief.");
        var cue=form["directionCue"].ToString().Trim();
        if (cue.Length==0 && techniques.Count==0 && notes.Count==0 && form["returnReview"]!="yes") return null;
        if (!int.TryParse(form["directionEvidence"],out var index) || index<0 || index>=scene.Evidence.Count)
            throw new InvalidDataException("Choose the source passage supporting the direction.");
        var plan=form["returnClear"]=="yes" ? null : scene.Direction?.Revisit;
        if (form["returnReview"]=="yes" && form["returnClear"]!="yes")
        {
            if (form["returnFrom"].ToString().Split('/') is not [var orderText,var choiceText] ||
                !int.TryParse(orderText,out var order) || !int.TryParse(choiceText,out var first) ||
                !int.TryParse(form["returnTo"],out var later) || later<0 || later>=scene.Choices.Count ||
                draft?.Scenes.FirstOrDefault(s=>s.Order==order && s.Viewpoint==scene.Viewpoint) is not {} earlier ||
                first<0 || first>=earlier.Choices.Count)
                throw new InvalidDataException("Choose two decisions on the same route.");
            var edited=scene with {Passage=passage};
            plan=new(order,first,later,form["returnText"].ToString().Trim(),
                Values(SceneDirection.Vocabulary.Keys,form,"return."),
                ReturnPlan.Fingerprint(earlier,first)+ReturnPlan.Fingerprint(edited,later));
            if (!plan.Matches(earlier,edited))
                throw new InvalidDataException("Select an earlier chapter, a change of technique and a short reflection without dialogue.");
        }
        var direction=new EditorialDirection(scene.Evidence[index],new(cue,techniques),notes) {Revisit=plan};
        if (!direction.Valid(scene with {Passage=passage}))
            throw new InvalidDataException("Use an exact phrase from this scene and at least one technique. Keep each private note within 600 characters.");
        return direction;
    }
}
