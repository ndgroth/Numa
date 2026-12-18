namespace Numa.Core;

public static partial class SceneObservation
{
    // The application supplies the exact server-selected window of this saved
    // moment. The normal observation API has no authority to open a source cut.
    // Cite one literal assertion only, never inventory, a role or a guide detail.
    public static (StoryAction Action,Reading State)? TryReadSource(BookEdition book,WorldGuide guide,Reading state,
        string request,string visiblePassage)
    {
        if (state.BookId!=book.Id || state.Edition!=book.Edition || state.Branch!=null ||
            ReadingWorld.Position(state)>=0 || state.Turns.LastOrDefault()?.ActionId=="reader-detour" ||
            string.IsNullOrWhiteSpace(visiblePassage) || visiblePassage.Length>64000 ||
            book.FindScene(state.SceneId)?.At(state) is not { Ending:false } scene || scene.Id=="choose-viewpoint" ||
            scene.Interventions.Count==0 && scene.ViewpointId!="source-narrator" ||
            ReaderIntentions.Freedom(state)==NarrativeFreedom.Faithful || !WorldRules.CanSense(scene,scene.ViewpointId,"sight") ||
            ParseFocus(request) is not {} focus || !Accessible(scene,state,focus))return null;

        // A segment can stop inside a quotation or follow a prior citation.
        // Neither the unfinished words nor a previous interpretation can be
        // promoted to a new visible observation.
        if (state.Turns.LastOrDefault()?.ActionId==WorldStudy.ActionId)
        {
            var prior=state.Turns[^1].Passage;
            if(visiblePassage.StartsWith(prior,StringComparison.Ordinal))
            {
                var old=state.Studies.FindLast(s=>s.SceneId==scene.Id && s.ActorId==scene.ViewpointId &&
                    s.Source=="passage" && s.Interpretation==null && prior=="Passage · "+s.Evidence);
                visiblePassage=(old?.Evidence+"\n\n"+visiblePassage[prior.Length..]).Trim();
            }
        }
        var quote='\0';
        int start=0;
        int from=0;
        foreach(var (i,c) in visiblePassage.Index())
        {
            if(quote!='\0')
            {
                if(c==quote)quote='\0';
            }
            else if(c is '”' or '»')
            {
                // A retained segment may begin in the middle of a line.
                from=i+1;
            }
            else if(c is '“' or '«' or '"')
            {
                quote=c=='“'?'”':c=='«'?'»':'"';
                start=i;
            }
        }
        visiblePassage=visiblePassage[from..(quote=='\0'?visiblePassage.Length:start)];
        return ObserveDetail(book,guide,scene,state,visiblePassage,focus,source:true);
    }
}
