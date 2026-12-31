using Numa.Core;

namespace Numa.Web.Services;

// No cache, generator or provider dependency. Re-evaluate the exact saved
// wording after each change. A recommendation never grants access to art.
internal static class PhotoEstimator
{
    private const int Limit=12,Clearance=60;
    private static PhotoEstimate Quiet(string reason)=>new("Withhold",reason,[]);

    internal static PhotoEstimate Evaluate(PublishedBook edition,SavedRun save,int part,int start,int end,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var state=save.State;
        var book=edition.Book;
        if (part<0 || start<0 || end<=start || state.Id==Guid.Empty || state.BookId!=book.Id ||
            state.Edition!=book.Edition || save.EditionDigest!=edition.Digest || save.Moments.Count==0 ||
            save.Moments[^1] is not {ReadThrough:null} moment || state.SceneId!=moment.SceneId ||
            book.FindScene(state.SceneId) is not {} role ||
            state.Branch!=null || PovChoices.IsPicker(book,role) ||
            !WorldRules.CanSense(role.At(state),role.ViewpointId,"sight") ||
            moment.Narration is {} link && book.FindScene(link.SceneId)==null ||
            SourceReading.Window(edition,save,part) is not {} window)
            return Quiet("No visible illustration window.");
        var parts=PassageLayout.Parts(book,save,save.Moments.Count-1);
        var source=parts.Scene;
        if (moment.Narration!=null && moment.Narration.SceneId!=source.Id ||
            moment.Repair!=null && !parts.Repaired ||
            !WorldRules.CanSense(source,source.ViewpointId,"sight"))
            return Quiet("No verified visual source.");
        string text=moment.Text;
        if (AnnotationText.Selection(new(0,0,end,text),start,end) is not {} range)
            return Quiet("No text on this page.");
        int from=Math.Max(Math.Max(range.Start.Value,window.Start),parts.VisibleStart);
        // A transition receipt can still name the prior actor. Only the
        // destination's delivered words belong to the new viewpoint.
        if (moment.ViewpointId!=role.ViewpointId || parts.Origin.ViewpointId!=role.ViewpointId)
            from=Math.Max(from,parts.ArrivalStart ?? text.Length);
        int through=Math.Min(range.End.Value,window.End);
        if (from>=through) return Quiet("No visible passage on this page.");

        var results=new List<PhotoPlacement>();
        int Word(int after)=>ChoiceWindow.WordCount(text.AsSpan(0,after))-1;
        int Paragraph(int after)=>1+text.AsSpan(0,after).Count("\n\n".AsSpan());
        void Place(string kind,string decision,string subject,string side,int after,string reason)
        {
            if (after<=from || after>through || results.Count>=Limit) return;
            int word=Word(after);
            if (word<start || word>=end || results.Any(p=>p.Word==word && p.Kind==kind)) return;
            results.Add(new(kind,decision,subject,side,Paragraph(after),word,reason));
        }

        bool changedCast=CharacterReality.CastChanged(role,state) || CharacterReality.CastChanged(source,state);
        bool weather=moment.Source=="environment" && parts.Turn?.ActionId==StoryEnvironment.ActionId &&
            state.Environment is {Kind:"rain" or "snow" or "fog" or "storm" or "wind"} sky &&
            sky.Revision==state.Revision;
        bool canSuggest=!changedCast && moment is { Detour:null,Expansion:null,Wording:null } &&
            (weather || moment.Source is "ai" or "authored") && AuthorialIntegrity.CanRewrite(book,role) &&
            AuthorialIntegrity.CanRewrite(book,source);
        var arrival=parts.ArrivalStart;
        var plate=PassageLayout.CurrentIllustration(edition,save);
        bool reviewed=window.Complete || SourceReading.ReviewedPlate(edition,save,window.End);
        bool changed=moment.ArrivalIndex!=null || moment.ChangedClaims is {Count:>0} ||
            state.Environment is {Kind:not "quiet"} || WorldRules.HasVisibleItemCondition(role,state);
        int anchor=Math.Max(parts.VisibleStart,arrival ?? 0);
        if (!weather && source.PlateEvidence is {} span)
            anchor=arrival is int offset && span.Start>=parts.OpeningOffset ?
                offset+parts.Opening.Position(span.End)-parts.OpeningOffset-1 : -1;
        while (anchor>=0 && anchor<through && char.IsWhiteSpace(text[anchor])) anchor++;
        bool onPage=anchor>=from && anchor<through;
        if (reviewed && onPage && plate!=null)
        {
            bool exists=edition.Assets.ContainsKey(plate);
            if (exists || canSuggest)
                Place("Plate",exists ? "Retain" : "Update","Setting","rail",anchor+1,exists ?
                    "The approved scene image still fits." : "The approved image is absent from the edition assets.");
        }
        else if (reviewed && onPage && (arrival!=null || weather) && canSuggest && changed)
        {
            if (role.Image!=null || role.ReviewedOpeningPlate!=null)
                Place("Plate","Update","Setting","rail",anchor+1,"The previous scene image does not cover the current conditions.");
            else if (weather)
                Place("Plate","Add","Setting","rail",anchor+1,"The new weather is visible and no approved setting matches it.");
        }

        token.ThrowIfCancellationRequested();
        if (!changedCast && source.Insets is {Count:>0} && moment.Detour==null)
        {
            foreach (var inset in PassageLayout.InsetsForPart(edition,save,part))
            {
                if (inset.End<=from || inset.End>through) continue;
                bool exists=edition.Assets.ContainsKey(inset.File);
                if (exists || canSuggest)
                    Place("Inset",exists ? "Retain" : "Update","Detail",inset.Side,inset.End,exists ?
                        (parts.Repaired ? "The approved anchor survives the edit." : "The approved detail is visible here.") :
                        "The approved inset is missing at this anchor.");
            }
            // Never project an old anchor onto a different arrival. An exact
            // text match can invite fresh review but cannot authorize reuse.
            if (canSuggest && changed && moment.ArrivalIndex==null && arrival is int at)
                foreach (var inset in source.Insets)
                {
                    token.ThrowIfCancellationRequested();
                    int original=source.Passage.IndexOf(inset.AfterText,StringComparison.Ordinal);
                    if (original<parts.OpeningOffset) continue;
                    int after=at+parts.Opening.Position(original+inset.AfterText.Length)-parts.OpeningOffset;
                    if (after<=from || after>through || after-inset.AfterText.Length<Math.Max(window.Start,at) ||
                        !text.AsSpan(after-inset.AfterText.Length,inset.AfterText.Length).SequenceEqual(inset.AfterText)) continue;
                    Place("Inset","Update","Detail",inset.Side,after,"The anchor remains, but the setting or object has changed.");
                }
        }

        if (canSuggest && results.Count<Limit)
        {
            // One additional picture at most. Prefer a concrete result over
            // a new setting. Dialogue and correspondence cannot supply it.
            var blocks=PassageLayout.Current(book,save);
            bool opening=onPage && arrival!=null && plate==null && reviewed;
            var items=SceneObservation.AccessibleInventory(role,state).Where(i=>i.Container==null).Select(i=>i.Name)
                .Concat(role.InitialPlacements.Where(i=>IncidentalActions.VisibleInScene(role,state,i.Id)).Select(i=>i.Name))
                .Where(s=>s.Length>=3).Distinct().Take(32).ToArray();
            foreach (var block in blocks)
            {
                token.ThrowIfCancellationRequested();
                if (block.TextStart>=through) break;
                if (block.Speaker!=null || block.IsCorrespondence) continue;
                int first=Math.Max(from,block.TextStart),last=Math.Min(through,block.TextStart+block.Text.Length);
                if (first>=last) continue;
                var prose=text.AsSpan(first,Math.Min(2048,last-first));
                int? evidence=ItemEnd(prose,items);
                string subject=evidence!=null ? "Object" : "Visible action";
                evidence??=ReaderImagePlan.VisualActionEnd(prose);
                if (evidence==null && opening && block.TextStart>=arrival && block.TextStart>=from &&
                    ChoiceWindow.WordCount(prose)>=16 && prose.Contains(role.Location,StringComparison.OrdinalIgnoreCase) &&
                    role.Location.Length>=3)
                {
                    evidence=prose.IndexOf(role.Location,StringComparison.OrdinalIgnoreCase)+role.Location.Length;
                    subject="Setting";
                }
                if (evidence==null) continue;
                int after=first+evidence.Value;
                int word=Word(after);
                if (results.Any(p=>Math.Abs(p.Word-word)<Clearance)) continue;
                bool rail=reviewed && plate==null && !results.Any(p=>p.Kind=="Plate") &&
                    (opening || first<parts.OutcomeEnd && part==0);
                if (rail)
                    Place("Plate","Add",subject,"rail",after,"The visible passage establishes a new subject without an approved scene image.");
                else
                {
                    var previous=results.LastOrDefault(p=>p.Kind=="Inset" && p.Word<word);
                    string side=previous?.Side=="right" ? "left" : "right";
                    if (after==text.TrimEnd().Length && window.Complete) side="center";
                    Place("Inset","Add",subject,side,after,"A distinct visible detail has room beside the prose.");
                }
                break;
            }
        }
        if (results.Count==0) return Quiet("No supported picture is needed on this page.");
        var priority=results.FirstOrDefault(x=>x.Decision=="Update") ?? results.FirstOrDefault(x=>x.Decision=="Add") ?? results[0];
        return new(priority.Decision,priority.Reason,results.OrderBy(x=>x.Word).ToArray());
    }

    private static int? ItemEnd(ReadOnlySpan<char> text,IReadOnlyList<string> names)
    {
        int? earliest=null;
        foreach (var name in names)
        {
            int index=text.IndexOf(name,StringComparison.OrdinalIgnoreCase);
            if (index<0 || index>0 && char.IsLetterOrDigit(text[index-1])) continue;
            int end=index+name.Length;
            if (end<text.Length && char.IsLetterOrDigit(text[end])) continue;
            if (earliest==null || end<earliest) earliest=end;
        }
        return earliest;
    }
}
