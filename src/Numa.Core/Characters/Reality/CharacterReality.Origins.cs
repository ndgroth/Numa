namespace Numa.Core;

public static partial class CharacterReality
{
    private static IEnumerable<CharacterExperience> Recent(Reading state,string actor) =>
        state.ExperienceHistory.TakeLast(256).Reverse().Where(e=>e.ActorId==actor &&
            e.Revision<=state.Revision && e.Minute<=state.Minute);

    private static string? Attribution(Reading state,CharacterExperience receipt)
    {
        if (receipt.OriginKey is { } key && (Latest(state,receipt.ActorId,key) is not
            { Kind:"impression",State:"observed" } signature || !Current(state,signature))) return null;
        return receipt.OriginLabel;
    }

    // Search only existing personal receipts. The opaque source identifier is
    // for comparison and must never be shown in place of a learned attribution.
    private static string? OriginAnswer(Scene scene,Reading state,string words)
    {
        bool compare=words is "are these independent sources" or "are the sources independent" or
            "are these reports independent" or "are these independent reports" or "how many independent sources are there";
        string[] prefixes=["who originally saw ","who first saw ","who actually saw ","who saw ",
            "who originally reported ","who first reported ","who reported ","who originally said ",
            "who first said ","who originally made ","who made ","who was the original source of "];
        var prefix=prefixes.FirstOrDefault(p=>words.StartsWith(p,StringComparison.Ordinal));
        if (prefix==null && !compare && words is not ("who was the original source" or "where did that come from" or
            "who is the original source" or "where did this claim come from")) return null;
        var subject=prefix==null ? "" : words[prefix.Length..];
        if (subject is "it" or "this" or "that" or "the claim" or "that claim" or "this claim" or "the report" or
            "the original claim" or "something") subject="";
        var terms=subject.Split(' ',StringSplitOptions.RemoveEmptyEntries)
            .Where(s=>s is not ("a" or "an" or "the" or "that" or "about")).ToArray();
        bool Matches(CharacterExperience e)
        {
            if (terms.Length==0) return true;
            string text=" "+StoryEngine.MatchText(e.Detail)+" ";
            return terms.All(term=>text.Contains(" "+term+" ",StringComparison.Ordinal));
        }
        var receipts=Recent(state,scene.ViewpointId).Where(e=>e.Kind is "impression" or "report")
            .DistinctBy(e=>e.Key).Where(e=>e.OriginId!=null && e.Detail!=null &&
                e.State is "observed" or "reported" or "doubted" && Current(state,e) && Matches(e))
            .Take(24).ToArray();
        if (receipts.Length==0) return null;
        if (compare)
        {
            var group=scene.World?.Reality?.Deductions.Where(d=>d.ActorId==scene.ViewpointId)
                .Select(d=>d.Routes.SelectMany(route=>route).ToHashSet(StringComparer.Ordinal))
                .FirstOrDefault(keys=>keys.Contains(receipts[0].Key));
            var latest=receipts[0];
            receipts=receipts.Where(e=>group?.Contains(e.Key) ??
                (e.OriginId==latest.OriginId || StoryEngine.MatchText(e.Detail)==StoryEngine.MatchText(latest.Detail))).ToArray();
            if (receipts.Length<2 || receipts.Any(e=>Attribution(state,e)==null))
                return "I cannot establish whether the sources are independent.";
            int count=receipts.DistinctBy(e=>e.OriginId).Count();
            return count==1 ? "All these accounts come from one source." :
                $"{receipts.Length} accounts trace back to {count} independent sources.";
        }
        var matches=terms.Length==0 ? receipts.TakeWhile(e=>e.Revision==receipts[0].Revision) : receipts;
        string Line(CharacterExperience e)
        {
            var origin=Attribution(state,e);
            if (origin==null) return e.ReportedBy==null ? "I do not know the original source." :
                $"{e.ReportedBy} passed it on. I do not know the original source.";
            return e.ReportedBy==null || e.ReportedBy==origin ? $"The source was {origin}." :
                $"{e.ReportedBy} credited {origin}.";
        }
        return string.Join("\n",matches.Select(Line).Distinct().Take(6));
    }
}
