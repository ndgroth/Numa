using Numa.Core;

namespace Numa.Web.Services;

public sealed record VoiceExcerpt(int Chapter,string Language,string Speaker,string Passage,bool Generated);
public sealed record VoiceJudgment(VoiceExcerpt Sample,string Guess,bool Generated,IReadOnlyList<int> Scores,string Cue);

public static class BlindVoiceReview
{
    public static IReadOnlyList<string> Dimensions { get; }=Array.AsReadOnly(new[]{
        "Emotional authenticity","Consistency","Recognizable consequences","Surprise","Reader agency","Restraint","Long-term coherence"});

    public static IReadOnlyList<VoiceExcerpt> Prepare(IEnumerable<VoiceExcerpt> candidates)
    {
        var pool=candidates.Take(128).Where(s=>s.Speaker.Length is >0 and <=96 &&
            s.Passage.Length is >=18 and <=420 && s.Chapter>0).ToArray();
        var names=pool.Select(s=>s.Speaker).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var groups=pool.Where(s=>!names.Any(n=>s.Passage.Contains(n,StringComparison.OrdinalIgnoreCase)))
            .GroupBy(s=>s.Passage,StringComparer.OrdinalIgnoreCase).Where(g=>g.Count()==1).Select(g=>g.First())
            .GroupBy(s=>s.Speaker,StringComparer.OrdinalIgnoreCase).OrderByDescending(g=>g.Count()).Take(8).ToArray();
        if (groups.Length<2) return [];
        var lines=groups.SelectMany(g=>g.OrderBy(_=>Random.Shared.Next()).DistinctBy(s=>s.Generated)
            .Concat(g).Distinct().Take(3)).ToArray();
        Random.Shared.Shuffle(lines);
        return lines;
    }

    internal static IReadOnlyList<VoiceExcerpt> From(PublishedBook edition,SavedRun save)
    {
        var book=edition.Book;
        var state=save.State;
        if (save.EditionDigest!=edition.Digest || state.Branch!=null || state.Revision!=state.Turns.Count ||
            save.Moments.Count!=state.Revision+1) return [];
        var scene=edition.Scene(state.SceneId);
        var owner=book.ProfileIdentities.At(scene.ViewpointId,null,scene.Chapter);
        var language=StoryEnvironment.French(book) ? "French" :
            book.NarrativeStyle?.Voice?.Language.Trim() is {Length:>0} label ? label : "Unspecified";
        var pool=new List<VoiceExcerpt>();
        // Exclude the current screen. Use the same historical cuts and speaker attribution as replay.
        for (int i=state.Revision-1;i>=Math.Max(1,state.Revision-48) && pool.Count<128;i--)
        {
            if (RecordedTurn.At(book,save,i) is not {SameViewpoint:true,Typed:false} step ||
                step.Origin.ViewpointId!=scene.ViewpointId || step.Origin.HistoryScope!=scene.HistoryScope ||
                step.Destination.HistoryScope!=scene.HistoryScope ||
                book.ProfileIdentities.At(scene.ViewpointId,null,step.Origin.Chapter)!=owner ||
                book.ProfileIdentities.At(scene.ViewpointId,null,step.Destination.Chapter)!=owner ||
                step.After is not {Source:"ai" or "authored",Detour:null,ReadThrough:null,Repair:null,Request:null,
                    Expansion:null,Wording:null} ||
                step.Origin.Interventions.Count!=0 || step.Destination.Interventions.Count!=0 ||
                !AuthorialIntegrity.CanRewrite(book,step.Origin) || !AuthorialIntegrity.CanRewrite(book,step.Destination)) continue;
            var parts=PassageLayout.Parts(book,save,i);
            foreach (var b in PassageLayout.At(book,save,i).Take(64))
            {
                if (b.Speaker is not {Length:>0} name || b.IsCorrespondence || b.VoicedLength is <18 or >420) continue;
                string line=b.Text[..b.VoicedLength].Trim();
                bool outcome=b.TextStart>=parts.OutcomeStart && b.TextStart+b.VoicedLength<=parts.OutcomeEnd;
                bool generated=outcome && step.After.Source=="ai";
                var source=outcome ? step.Origin : step.Destination;
                if (generated ? step.After.GeneratedSpeech is not {Count:>0} :
                    !source.Passage.Contains(line,StringComparison.Ordinal) &&
                    !source.Actions.Any(a=>a.Passage.Contains(line,StringComparison.Ordinal))) continue;
                pool.Add(new(source.Chapter,language,name,line,generated));
            }
        }
        return Prepare(pool);
    }
}
