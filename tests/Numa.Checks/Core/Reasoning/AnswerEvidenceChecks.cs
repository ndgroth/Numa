using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;
using System.Text.Json;

namespace Numa.Checks;

internal static class AnswerEvidenceChecks
{
    internal static async Task RunAsync()
    {
        await CounterAsync();
        Reports();
        Console.WriteLine("Passed answers to witnessed questions, contrary demonstrations, repeated clues and independent reports.");
    }

    private static Reading Reload(Reading state) =>
        JsonSerializer.Deserialize<Reading>(JsonSerializer.SerializeToUtf8Bytes(state))!;

    private static SocialChange Question(Reading state) => state.SocialHistory.Last(h => h.Inquiry != null);

    private static async Task CounterAsync()
    {
        const string clerk="clerk",topic="the luggage",box="looking for luggage",board="reading the board";
        const string gesture="points to the brass case",look="Look over the counter";
        var probe = new StoryAction
        {
            Id="look-over", Label=look, Passage=look + ".", WitnessSummary=look,
            Motives=[new(clerk,topic,look,[new(box,2),new(board,2)])]
        };
        var social = new SocialRules
        {
            Conversations = [
                new("which",topic,[new(clerk,"protagonist","say","What are you looking for?")])
                {
                    ActionId="look-over", Motive=new("protagonist",topic,box,Probe:true),
                    Answers=[
                        new("partial",["Something of his."]),
                        new("evaded",["Does that matter?"]),
                        new("refused",["I refuse."]),
                        new("misleading",["Only the fare."]) { Explanation=board },
                        new("answered",["His luggage."]) { Explanation=box, Reply="tip" },
                        new("answered",[gesture]) { Explanation=box, Reply="tip", Signal=true }
                    ]
                },
                new("tip",topic,[new(clerk,"protagonist","say","He checked his suitcase.")])
                {
                    ActionId="inquire", Motive=new("protagonist",topic,box)
                }
            ]
        };
        var edition=Dialogue19Checks.Counter(social,probe);
        var start=PreviewNavigation.Open(edition,edition.StartReading(null));
        Task<SavedRun> Choose(SavedRun run, string input) => PreviewNavigation.AdvanceAsync(edition,run,null,input,()=>null);
        var pending = await Choose(start,look);
        var partial = await Choose(pending,"Something of his.");
        var evaded = await Choose(partial,"Does that matter?");
        var answered = await Choose(evaded,"His luggage.");
        Check.That(Question(partial.State).Response=="partial" && Question(evaded.State).Response=="evaded" &&
            Question(answered.State).Response=="answered" && answered.Moments[^1].Text.Contains("suitcase") &&
            answered.State.Facts.SequenceEqual(pending.State.Facts), "An evasive answer can be completed without taking an action.");
        var refused = await Choose(pending,"I refuse.");
        var misled = await Choose(pending,"Only the fare.");
        var signal = await Choose(pending,gesture);
        Check.That(Question(refused.State).Response=="refused" && Question(misled.State).Response=="misleading" &&
            Question(signal.State).Response=="answered" && signal.Moments[^1].Text.Contains("suitcase") &&
            !misled.Moments[^1].Text.Contains(board), "An answer stays separate from a private interpretation.");
    }

    private static void Reports()
    {
        const string topic="the fare", price="The fare is five dollars.", viewer="protagonist";
        StoryAction Read(string speaker, string? source=null, int? duration=null, string text=price) => new()
        {
            Id="read-"+speaker, Label="Hear "+speaker, Passage=text,
            Account=new(speaker,topic,text,"observed") { Source=source, ValidForMinutes=duration, HeardBy=[viewer] }
        };
        var book = new BookEdition
        {
            Id="fares", Edition="1.0", Title="The fare", FormatVersion=18, Author="Writer", Cover="cover.png",
            Description=price, StartScene="desk", IncidentalPolicy=new(),
            NarrativeStyle = new() { Perspective="First person", Tense="Present", Tone="Quiet" },
            Scenes=[new()
            {
                Id="desk", Title="Tickets", Location="Hall", Passage=price, ViewpointName="Jo",
                People=new[] {"ana","ben","cal","dee"}.Select(name => new ScenePerson
                    { Id=name, Name=name, CanConverse=true, SubjectName="Jo" }).ToList(),
                Actions=[
                    Read("ana","board",10), Read("ben","board",10), Read("cal"),
                    new() { Id="pay", Label="Pay now", Passage="I pay again.",
                        BeliefRequires=new(viewer,topic,price) { MinimumSources=2 } },
                    new() { Id="wait-here", Label="Wait here", Passage="Ten minutes pass.", Minutes=10 }
                ]
            }]
        };
        var start = StoryEngine.Start(book);
        Reading Choose(Reading state,string command) => StoryEngine.Apply(book,state,command);
        int Count(Reading state,string observer=viewer) => EvidenceLineage.IndependentSources(state,observer,topic,price);
        bool Pay(Reading state) => StoryEngine.Available(book,state).Any(a=>a.Id=="pay");
        var first = Choose(start,"read-ana");
        var copy = Choose(Choose(first,"read-ana"),"read-ben");
        Check.That(Count(copy)==1 && !Pay(copy) && Count(copy,"dee")==0,
            "Two readings of one board do not corroborate each other or inform an absent observer.");
        var relay = StoryEngine.Available(book,copy).Single(a=>a.Label=="Tell dee about the fare");
        var shared = Choose(copy,relay.Id);
        var receipt = shared.CharacterMemories.Last(m=>m.CharacterId=="dee" && m.Topic==topic);
        var origin = copy.CharacterMemories.Last(m=>m.CharacterId==viewer && m.Topic==topic);
        Check.That(Count(shared,"dee")==1 && receipt.ObservedAt==origin.ObservedAt && receipt.ValidUntil==origin.ValidUntil &&
            receipt.EvidenceSource==origin.EvidenceSource, "A relayed claim retains its source and original expiry.");
        var corroborated = Reload(Choose(shared,"read-cal"));
        var later = Choose(corroborated,"wait-here");
        Check.That(Count(corroborated)==2 && Pay(corroborated) && Count(later)==1 && !Pay(later) &&
            Count(later,"dee")==0, "A fresh second origin opens a belief gate until independent support expires.");
    }
}
