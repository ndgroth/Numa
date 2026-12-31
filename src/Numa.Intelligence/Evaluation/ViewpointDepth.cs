using System.Runtime.CompilerServices;
using Numa.Core;

namespace Numa.Intelligence;

// Recommendation based on the extent of the published role. No future content
// or guarantee of reaching a particular chapter is exposed in the picker.
public sealed record ViewpointDepth(string Category,int Chapters,int Scenes,int Decisions)
{
    private static readonly ConditionalWeakTable<BookEdition,Dictionary<string,ViewpointDepth>> Index=new();

    public static ViewpointDepth For(BookEdition book,string actor) =>
        Index.GetValue(book,Build).GetValueOrDefault(actor) ?? new("Cameo",0,0,0);

    private static Dictionary<string,ViewpointDepth> Build(BookEdition book)
    {
        var result=new Dictionary<string,ViewpointDepth>(StringComparer.Ordinal);
        var scenes=book.Scenes.Where(s=>!s.Ending && s.ViewpointId!="source-narrator" &&
            (s.Id!=book.StartScene || !PovChoices.IsPicker(book,s))).GroupBy(s=>s.ViewpointId);
        foreach (var group in scenes)
        {
            int chapters=group.Select(s=>s.Chapter).Distinct().Count();
            int decisions=group.Sum(s=>s.Actions.Count(a=>!a.IsReaderControl && !ReadingControls.Utility(a)));
            int count=group.Count();
            string category=count<=1 ? "Cameo" :
                chapters>=5 && decisions>=5 || count>=8 && decisions>=8 ? "Principal" : "Supporting";
            result.Add(group.Key,new(category,chapters,count,decisions));
        }
        return result;
    }
}
