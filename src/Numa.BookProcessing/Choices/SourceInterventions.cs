using Numa.Core;

namespace Numa.BookStudio;

internal static class SourceInterventions
{
    internal static int? Boundary(ImportedChapter chapter,string paragraphId,string? quote,bool allowSectionEnd=false)
    {
        int offset=0;
        foreach (var p in chapter.Paragraphs)
        {
            if(p.Id==paragraphId)
            {
                var end=p.Text.Length;
                if(quote is not null)
                {
                    if(string.IsNullOrWhiteSpace(quote) || quote.Length>350) return null;
                    var at=p.Text.IndexOf(quote,StringComparison.Ordinal);
                    if(at<0 || p.Text.IndexOf(quote,at+1,StringComparison.Ordinal)>=0) return null;
                    end=at+quote.Length;
                    if(end<p.Text.Length && !char.IsWhiteSpace(p.Text[end])) return null;
                }
                return end==0 || !allowSectionEnd && end==p.Text.Length && p.Id==chapter.Paragraphs[^1].Id ? null : offset+end;
            }
            offset += p.Text.Length+2;
        }
        return null;
    }

    internal static void BindPersonas(BookEdition book, StudioDraft draft, ImportedBook source)
    {
        var chapters=source.Chapters.ToDictionary(c=>c.Number);
        var playable=book.Scenes.ToDictionary(s=>s.Id);
        var episodes=draft.Scenes.GroupBy(s=>s.Viewpoint).SelectMany(route=>route.OrderBy(s=>s.Order)
            .Select((s,index)=>(Id:$"role.{s.Viewpoint}.{index+1}",Scene:s))).Where(e=>e.Scene.InterventionAfter!=null &&
                playable.ContainsKey(e.Id)).ToLookup(e=>e.Scene.Chapter);
        foreach (var scene in book.Scenes.Where(s=>s.ViewpointId==FullBookCompiler.BaselineId && !s.Ending))
        {
            foreach(var (id,episode) in episodes[scene.Chapter])
            {
                var paragraph=episode.InterventionAfter!;
                if (Boundary(chapters[scene.Chapter],paragraph,episode.InterventionQuote) is not int offset ||
                    scene.Interventions.Count>=24) continue;
                var action=scene.Actions.FirstOrDefault(a=>a.Id=="enter-"+id);
                if (action is null)
                {
                    var target=playable[id];
                    action=new StoryAction {Id="at-"+id, To=id, Label=$"Follow {target.ViewpointName} here",
                        Add=book.Facts.Where(f=>f.Id.StartsWith(id+".mind.",StringComparison.Ordinal)).Select(f=>f.Id).ToList(),
                        Passage=$"The viewpoint shifts to {target.ViewpointName}."};
                    scene.Actions.Add(action);
                }
                scene.Interventions.Add(new(paragraph,offset,action.Id,episode.InterventionQuote));
            }
        }
    }
}
