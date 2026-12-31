using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;

namespace Numa.Checks;

internal static class ManuscriptIntelligenceChecks
{
    internal static Task RunAsync()
    {
        var book=ChapterAgentChecks.Edition(6,longRoute:true).Book;
        var (draft,_)=ReplySceneChecks.Pier();
        var initial=JsonSerializer.Serialize(book,JsonSerializerOptions.Web);
        var report=ManuscriptIntelligence.Compile(book,draft,default);
        var evidence=ManuscriptIntelligence.Evidence(book,"current",default);
        Check.That(report.Version==1 && report.Suggestions==evidence.Count && evidence.Count>0 &&
            report.Signals.Any(s=>s is {Name:"Physical continuity",Covered:6,Total:7}) &&
            report.Signals.Any(s=>s is {Name:"Shared material",Total:0}) &&
            report.Signals.All(s=>s.Score is >=0 and <=100) &&
            !JsonSerializer.Serialize(report).Contains("canal gate",StringComparison.OrdinalIgnoreCase),
            "The scored authoring summary missed a physical claim or retained a copy of the manuscript.");
        var chosen=evidence.First();
        var start=book.FindScene(chosen.Link.Origin)!;
        var end=book.FindScene(chosen.Link.Destination)!;
        Check.That(start.Chapter<end.Chapter && start.ViewpointId==end.ViewpointId &&
            end.Passage.Contains(chosen.Link.Quote,StringComparison.Ordinal) &&
            start.Actions.Any(a=>a.Id==chosen.Link.Action && a.Label==chosen.Choice && a.Passage==chosen.Outcome),
            "A recommendation lost its authored decision or exact later citation.");
        var settings=new AuthorPolicy {Epilogue=true,AdditionalDialogue=false};
        var unchanged=ManuscriptIntelligence.Approve(book,"current",settings,[],default);
        Check.That(ReferenceEquals(unchanged,settings) && unchanged.PassageDependencies==null,
            "Opening the coverage report approved a connection.");
        var approved=ManuscriptIntelligence.Approve(book,"current",settings,[chosen.Key],default);
        Check.That(approved.PassageDependencies is [var link] && link==chosen.Link && approved.Epilogue &&
            !approved.AdditionalDialogue && JsonSerializer.Serialize(book,JsonSerializerOptions.Web)==initial,
            "Review changed story content, other permissions or unselected suggestions.");
        Check.Throws<InvalidDataException>(()=>ManuscriptIntelligence.Approve(book,"stale",settings,[chosen.Key],default),
            "A different draft accepted a stale recommendation.");
        Check.Throws<InvalidDataException>(()=>ManuscriptIntelligence.Approve(book,"current",settings,["unknown"],default),
            "A forged recommendation entered the policy.");
        Check.Throws<InvalidDataException>(()=>ManuscriptIntelligence.Approve(book,"current",settings,
            [chosen.Key,chosen.Key],default),"A recommendation was approved twice.");
        Check.Throws<OperationCanceledException>(()=>ManuscriptIntelligence.Compile(book,draft,new(true)),
            "A cancelled analysis explored the manuscript.");
        Console.WriteLine("Passed edition coverage, source citations, explicit approval, stale draft isolation and cancellation.");
        return Task.CompletedTask;
    }
}
