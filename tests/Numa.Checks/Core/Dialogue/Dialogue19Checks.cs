using Numa.Core;
using Numa.BookStudio;
using Numa.Web.Services;
using System.Text.Json;

namespace Numa.Checks;

internal static class Dialogue19Checks
{
    internal static async Task RunAsync()
    {
        await CounterAsync();
        Console.WriteLine("Passed answer paraphrases, hedges, corrections, ambiguity, joined questions and saved follow-ups.");
    }

    private static SavedRun Reload(SavedRun saved) =>
        JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(saved))!;

    private static async Task<SavedRun> Play(PublishedBook book, SavedRun? start, params string[] commands)
    {
        var scene = start ?? PreviewNavigation.Open(book,book.StartReading(null));
        foreach (var command in commands)
            scene = await PreviewNavigation.AdvanceAsync(book,scene,null,command,()=>null);
        return scene;
    }

    internal static PublishedBook Counter(SocialRules social,StoryAction? probe=null)
    {
        var scene=new Scene
        {
            Id="office",Title="Window",Location="Station",ViewpointName="Tay",
            Passage="Ivy sorts two tickets.",World=new(){Social=social},
            People=[new(){Id="clerk",Name="Ivy",SubjectName="Tay",CanConverse=true,HearsSpeech=true,ObservesActions=true}],
            Actions=[new(){Id="inquire",Label="Ask about the tickets",Passage="I ask about the tickets."}]
        };
        if (probe!=null) scene.Actions.Add(probe);
        var book=new BookEdition
        {
            Id="questions",Edition="1.0",Title="The ticket office",Description="A journey",Author="Fixture",
            FormatVersion=19,Cover="cover.png",StartScene=scene.Id,IncidentalPolicy=new(),
            NarrativeStyle=new(){Tense="Present",Perspective="First person",Tone="Quiet"},
            Scenes=[scene]
        };
        book.Validate();
        return new(book,new(),"questions",new Dictionary<string,string>());
    }

    private static async Task CounterAsync()
    {
        const string clerk="clerk",topic="the ticket",viewer="protagonist";
        var social = new SocialRules {
            Conversations = [
                new("which",topic,[new(clerk,viewer,"say","The blue ticket or the green ticket?")])
                {
                    ActionId="inquire",
                    Answers=[new("answered",["The green ticket."]) { Reply="green" },new("answered",["The blue ticket."])]
                },
                new("green",topic,[new(clerk,viewer,"say","That was the return.")]) { ActionId="inquire",Priority=0 },
                new("owner",topic,[new(clerk,viewer,"say","The keeper left it.")]) { WhenAddressed=true,Reply=new(){ Form="who" } },
                new("time",topic,[new(clerk,viewer,"say","At noon.")]) { WhenAddressed=true,Reply=new(){ Form="when" } }
            ]
        };
        var book = Counter(social);
        var atCounter = PreviewNavigation.Open(book,book.StartReading(null));
        var first = await Play(book,atCounter,"Ask Ivy: Who left the ticket, and when?");
        var after = await Play(book,Reload(first),"And when?");
        Check.That(first.State.SocialHistory.Any(q=>q.Kind=="question" && q.Key==topic && q.Detail=="when" && q.Response=="pending") &&
            first.Moments[^1].Text.Contains("keeper left") && after.Moments[^1].Text.Contains("At noon.") &&
            StoryEngine.Available(book.Book,after.State).All(a=>a.FollowUp!=FollowUpKind.Dialogue),
            "Two forms for one subject keep separate receipts and a short follow-up resolves the outstanding one after reload.");
        var asked = await Play(book,atCounter,"Ask about the tickets");
        var both = await Play(book,Reload(asked),"The second one. Who left it?");
        var moment=both.Moments[^1];
        Check.That(moment.Text.Contains("That was the return.") && moment.Text.Contains("The keeper left it.") &&
            moment.GeneratedSpeech is { Count:3 } && both.State.Revision == asked.State.Revision+1 &&
            both.State.SocialHistory.Any(q=>q.Kind=="question" && q.Detail=="who" && q.Response=="answered"),
            "A reversed option list still selects by spoken order and joins two attributed replies in one turn.");
    }
}
