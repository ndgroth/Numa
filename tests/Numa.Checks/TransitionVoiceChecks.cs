using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class TransitionVoiceChecks
{
    private const string Question="Do you remember how many boats came in before we left, and which of them had lights?";
    private const string Reply="One. Then another. Then the third. I counted every last light. All the way to the quay.";
    private const string Source="“You can count the lights from here if the fog holds off until the boats arrive.”";
    private const string Aside="A ripple touches the bottom step. The light on the water pulls apart and comes together again.";

    internal static async Task RunAsync()
    {
        var package=Harbour();
        var edition=new PublishedBook(package.Book,package.Guide,"test",new Dictionary<string,string>());
        var run=PreviewNavigation.Open(edition,package.StartReading());
        await CheckMixedPassageAsync(edition,run);
        var live=new LongRunEvaluation(package.Book);
        var replay=new LongRunEvaluation(package.Book);
        void Observe()
        {
            live.Observe(run);
            replay.Observe(JsonSerializer.Deserialize<SavedRun>(
                JsonSerializer.SerializeToUtf8Bytes(run,JsonSerializerOptions.Web),JsonSerializerOptions.Web)!);
        }
        Observe();

        async Task<string> Speak(string target)
        {
            var (action,state)=CharacterDialogue.Speak(package.Book,run.State,target,Question,Reply);
            var (text,source,speech)=await ReaderActions.RenderAsync(edition,run,action,state,Question,()=>null);
            var scene=edition.Scene(state.SceneId);
            var moment=new Moment(action.Label,scene.Id,scene.Location,scene.Chapter,state.Minute,[],
                text,null,Question,source,ViewpointId:scene.ViewpointId) { GeneratedSpeech=speech };
            run=run with { State=state,Moments=[..run.Moments,moment] };
            Observe();
            var answer=state.Turns[^1].Speech![1];
            return text.Substring(answer.Start,answer.Length);
        }

        await Speak("lin");
        await Speak("lin");
        await Speak("lin");
        await Speak("pia");
        await Speak("jo");
        Check.That(live.Report().Voice.Dialogue is { GeneratedMoments:5,ComparedPassages:4,Windows:0 },
            "a different speaker cannot complete the window and an unattributed reference cannot substitute for Jo");
        var reply=await Speak("lin");
        var dialogue=live.Report().Voice.Dialogue;
        Check.That(dialogue is { ComparedPassages:5,Windows:1 } &&
            dialogue.LastCandidate==LiteraryReview.Measure(string.Join("\n",Enumerable.Repeat(reply,4))) &&
            dialogue.LastReference==LiteraryReview.Measure(string.Join("\n",Enumerable.Repeat(Source,4))),
            "only the resolved reply and its speaker's own edition lines enter the comparison");

        var side=new ReaderDetour("The bottom step","Quay",Aside,[new("Wait by the step","The water recedes.")]);
        for (int i=0;i<4;i++)
        {
            run=await ReaderDetours.RecordAsync(run,edition,(book,state)=>Task.FromResult(MenuComposer.Local(book,state)),
                side,side.Title,side.Passage,"Look down at the water",false);
            Observe();
            run=await PreviewNavigation.AdvanceAsync(edition,run,null,"return to the story",()=>null);
            Observe();
            Check.That(run.Moments[^1] is { Source:"authored",Detour:null } &&
                run.Moments[^1].Text==edition.Scene(run.State.SceneId).Passage,
                "returning to the edition restores its exact text");
        }
        var report=live.Report();
        Check.That(report.Voice is { GeneratedMoments:10,ComparedPassages:0,Windows:0,
            Detours:{ GeneratedMoments:4,ComparedPassages:4,Windows:1 } } &&
            report.Voice.Dialogue==dialogue &&
            report.Voice.Detours.LastCandidate==LiteraryReview.Measure(string.Join("\n",Enumerable.Repeat(Aside,4))),
            "side scenes exclude unused outcomes and chapter returns and cannot fill a narrative or dialogue window");
        var serialized=JsonSerializer.Serialize(report);
        Check.That(serialized==JsonSerializer.Serialize(replay.Report()) && report.Conflict==null &&
            !serialized.Contains("lights") && !serialized.Contains("ripple") && !serialized.Contains("Lin"),
            "reloaded voice reports retain counts and measurements without names or prose");
        Console.WriteLine("Passed independent dialogue, detour and narration windows and exact returns to the edition.");
    }

    private static async Task CheckMixedPassageAsync(PublishedBook edition,SavedRun opening)
    {
        var after=await PreviewNavigation.AdvanceAsync(edition,opening,"go",null,()=>null);
        var origin=edition.Scene(opening.State.SceneId);
        var destination=edition.Scene(after.State.SceneId);
        const string prefix="I pause on the bridge. ";
        const string quoted="“Wait for the next boat.”";
        var passage=ReaderActions.ComposePassage(edition.Book,origin,destination,after.State,prefix+quoted);
        VoiceReview Observe(int length)
        {
            var probe=new LongRunEvaluation(edition.Book);
            probe.Observe(opening);
            var sample=after.Moments[^1] with
            {
                Source="ai",Text=passage,GeneratedSpeech=[new(prefix.Length,length,"lin")]
            };
            probe.Observe(after with { Moments=[sample] });
            return probe.Report().Voice;
        }
        Check.That(Observe(quoted.Length) is { ComparedPassages:0, Dialogue.ComparedPassages:1 } &&
            Observe(quoted.Length+2) is { ComparedPassages:0, Dialogue.ComparedPassages:0 },
            "an attributed line is isolated from its fixed arrival and a speech span crossing that boundary is excluded");
    }

    private static StoryPackage Harbour()
    {
        const string other="“Hurry.”";
        const string opening=Source+" Lin points to the bend in the harbour. The water shines under the curve of the bridge. "+other;
        var book=new BookEdition
        {
            Id="harbour",Edition="1.0",FormatVersion=12,Title="The harbour",Author="Writer",
            Description="Lights under a bridge.",Cover="cover.png",StartScene="quay",IncidentalPolicy=new(),
            NarrativeStyle=new(){ Perspective="First person",Tense="Present",Tone="Quiet" },
            Characters=[new(){ Id="protagonist",Name="Vera" },new(){ Id="lin",Name="Lin" },
                new(){ Id="pia",Name="Pia" },new(){ Id="jo",Name="Jo" }],
            Scenes=[
                new()
                {
                    Id="quay",Title="The quay",Location="Quay",Chapter=1,Passage=opening,ViewpointName="Vera",
                    People=[Partner("lin","Lin"),Partner("pia","Pia"),Partner("jo","Jo")],
                    Speech=[new(0,Source.Length,"lin"),new(opening.Length-other.Length,other.Length,"pia")],
                    Actions=[new(){ Id="go",Label="Cross the bridge",Passage="I cross the bridge.",To="home" }]
                },
                new(){ Id="home",Chapter=2,Title="Home",Location="Home",Passage="I close the door.",Ending=true }
            ]
        };
        return StoryPackage.Load(JsonSerializer.SerializeToUtf8Bytes(book,JsonSerializerOptions.Web),"""{"entries":[]}"""u8.ToArray());

        static ScenePerson Partner(string id,string name)=>new()
            { Id=id,Name=name,SubjectName="Vera",CanConverse=true,HearsSpeech=true,ObservesActions=true };
    }
}
