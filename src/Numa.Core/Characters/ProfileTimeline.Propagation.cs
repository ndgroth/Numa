namespace Numa.Core;

// Restricted inspection only. A path is a chain of matched deliveries, not
// permission for any participant to learn the identities of prior sources.
public sealed record InformationStep(int Revision,int Minute,string From,string To,string Kind);
public sealed record InformationPath(IReadOnlyList<InformationStep> Steps,string Status);

public static partial class ProfileTimeline
{
    public static IReadOnlyList<InformationPath> InformationPaths(BookEdition book,Reading state,string actor)
    {
        if (!CanRecall(book,state,actor,null,out var here) || state.Turns.Count!=state.Revision ||
            state.Revision==0 || state.Turns[^1].SceneId!=here.Id || state.Branch!=null ||
            AuthorialIntegrity.Protected(book,here)) return [];
        var exchanges=Experiences(book,state,here).Exchanges.Where(e=>
            e.Origin is {Confidential:false} && e.Received is {Confidential:false} &&
            e.Minute<=state.Minute && e.Revision<=state.Revision &&
            book.ProfileIdentities.At(e.From,e.To,e.Chapter)==book.ProfileIdentities.At(e.From,e.To,here.Chapter) &&
            !AuthorialIntegrity.CharacterProtected(book,e.From) && !AuthorialIntegrity.CharacterProtected(book,e.To) &&
            !DiscreetAddress.Restricted(here,state,e.From) && !DiscreetAddress.Restricted(here,state,e.To) &&
            !CharacterReality.Masked(here,state,e.From) && !CharacterReality.Masked(here,state,e.To))
            .OrderByDescending(e=>e.Revision).ThenByDescending(e=>e.Minute).Take(256).ToArray();
        var result=new List<InformationPath>();
        foreach (var last in exchanges.Where(e=>e.To==actor && RecallAllowed(here,state,actor,e.From)))
        {
            var next=last;
            var chain=new List<InformationStep>();
            var seen=new HashSet<string>(StringComparer.Ordinal) {actor};
            while (seen.Add(next.From) && chain.Count<4)
            {
                string kind=next.Origin!.Item!=next.Received!.Item ? "different interpretation" :
                    next.Received.Kind=="account-correction" ? "correction" : next.Kind;
                chain.Add(new(next.Revision,next.Minute,next.From,next.To,kind));
                // Match the exact delivered receipt. Equal words or topics
                // alone cannot establish that two conversations were linked.
                var prior=exchanges.FirstOrDefault(e=>ReferenceEquals(e.Received,next.Origin) &&
                    e.To==next.From && e.Revision<=next.Revision && e.Minute<=next.Minute);
                if (prior==null) break;
                next=prior;
            }
            if (chain.Count==0 || next.Origin!.RelayPath is {Count:>0}) continue;
            chain.Reverse();
            var active=KnowledgeHistory.Current(state,last.Received!);
            var held=KnowledgeHistory.Preferred(state,actor,last.Topic);
            result.Add(new(chain.ToArray(),!active ? "superseded" :
                ReferenceEquals(held,last.Received) ? "in use" : held==null ? "unresolved" : "other evidence preferred"));
            if (result.Count==12) break;
        }
        return result;
    }

    // Only the speaker's own confirmed receipts can justify caution. Do
    // not tell them whether another person passed on their confidence.
    internal static bool NeedsQualification(BookEdition book,Reading state,string speaker,string listener,string words)
    {
        if (words.Length is 0 or >1200 || !CanRecall(book,state,speaker,listener,out _)) return false;
        // A report may come from someone other than this listener. Its
        // source, subject and wording never enter the delivery instruction.
        return Knowledge(book,state,speaker).Any(b=>!b.Confidential &&
            b.Basis is "Relayed account" or "Report" or "Answer to an inquiry" &&
            b.Disclosure is "eligible to discuss" or "reported" && b.Status is "believed" or "disputed" &&
            b.Topic is not ("Undisclosed subject" or "Confidential matter") &&
            b.Sources<=1 && b.Truth=="unknown" &&
            WorldStudy.FindPhrase(words,b.Topic,StringComparison.OrdinalIgnoreCase)>=0);
    }
}
