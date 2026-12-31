using System.Text.Json;
using Numa.Core;
using Numa.Intelligence;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class LiteraryDirectorChecks
{
    private const string Actor="traveller";
    private const string Owner="route-test";
    private const string Ticket="I slid the creased blue ticket under the brass clock.";
    private const string Other="The porter took a secret photograph.";
    private const string Anchor="Under the brass clock lay a creased blue ticket.";
    private const string Return="I recognised the crease in the blue ticket.";
    private const string Journal="I came back to the station with the sound of the clock still in my mind.";
    private const string Train="The evening train leaves in ten minutes.";
    private const string Hint="Ten minutes for the evening train.";

    internal static BookCatalog Catalog(bool opportunity)
    {
        var book=new BookEdition
        {
            Id="station-life",Title="Late platform",Author="Fixture",Description="A station visit.",
            StartScene="stop0",Edition="1.0",Cover="cover.png",FormatVersion=BookEdition.AdaptationFormat,
            NarrativeStyle=new(){Tense="Past",Perspective="First person",Tone="Quiet"},IncidentalPolicy=new(),
            Characters=[new(){Id=Actor,Name="Ada"}]
        };
        for(int i=0;i<8;i++)
        {
            book.Scenes.Add(new()
            {
                Id="stop"+i,Title="The crossing",ViewpointId=Actor,ViewpointName="Ada",
                Location="Bridge",Chapter=i+1,Passage="The towpath followed the canal.",
                Actions=[
                    new(){Id="act",Label=i==0?"Leave my blue ticket":i==7?"Return to the station":"Follow the canal",
                        Passage=i==0?Ticket:i==7?"I returned to the station and heard the clock.":"I passed another mooring.",
                        To="stop"+(i+1),Minutes=2},
                    new(){Id="other",Label="Keep walking",Passage=i==0?Other:"I kept to the other bank.",
                        To="stop"+(i+1),Minutes=2}]
            });
        }
        book.Scenes.Add(new()
        {
            Id="stop8",Title="The platform",ViewpointId=Actor,ViewpointName="Ada",Chapter=9,Location="Station",
            Passage=opportunity?Train:Anchor,
            World=opportunity?new(){Opportunities=[
                new("board","Evening train",Train){ExpiresAfter=10,Alternatives=["walk"]}]}:null,
            Actions=[new(){Id="board",Label="Board the evening train",Passage="I stepped aboard the train.",To="home"},
                new(){Id="walk",Label="Walk home",Passage="I walked up the path.",To="home"}]
        });
        book.Scenes.Add(new(){Id="home",Chapter=10,Title="Home",ViewpointId=Actor,ViewpointName="Ada",
            Passage="My neighbour knew the code to a hidden safe.",Location="Home",Ending=true});
        return ProviderAccountingChecks.CreateCatalog(JsonSerializer.SerializeToUtf8Bytes(book,JsonSerializerOptions.Web));
    }

    private sealed class Model(AiCreditAccess credit,bool train,bool approve) : IStoryProvider
    {
        public bool Enabled => credit.Current?.Model=="fixture/literature";
        public Task<IReadOnlyList<ReadingModelOption>> ReadingModelsAsync(CancellationToken token=default) =>
            Task.FromResult<IReadOnlyList<ReadingModelOption>>([new("fixture/literature","Fixture",false)]);
        internal int Directors, Reviews, Journals;
        internal bool Applied;
        internal Guid Operation;
        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,
            CancellationToken token=default)
        {
            static Task<JsonElement?> Answer(object result) => Task.FromResult<JsonElement?>(
                JsonSerializer.SerializeToElement(result));
            var json=JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
            if (AgentContract.Schema(task,json)==null)
            {
                if (instruction.Contains("Within the approved wording",StringComparison.Ordinal)) Applied=true;
                return Task.FromResult<JsonElement?>(null);
            }
            var context=ReadingWork.Current!.Identity;
            Check.That(Enabled && context.Operation==Operation && context.Owner==Owner &&
                credit.Current is { MaximumCents:27,ReadingLimitCents:80 } scope &&
                context.ReadingId==scope.ReadingId && scope.Operation==Operation,
                "A literary request escaped its reading or allowance.");
            Check.That(!json.GetRawText().Contains(Other) && !json.GetRawText().Contains("hidden safe") &&
                !json.GetRawText().Contains("stop0") && !json.GetRawText().Contains("ProfileEdits"),
                "A literary role saw unchosen outcomes, private records or future text.");
            if(json.TryGetProperty("literaryDirection",out var director))
            {
                Directors++;
                var cues=director.GetProperty("opportunities").EnumerateArray().ToArray();
                var cue=cues.FirstOrDefault(c=>c.GetProperty("technique").GetString()==(train?"anticipation":"return"));
                var found=cue.ValueKind==JsonValueKind.Object;
                return Answer(new {pace="linger",focus="detail",opportunity=found?cue.GetProperty("number").GetInt32():0,
                    sentence=found?(train?Hint:Return):""});
            }
            if(json.TryGetProperty("literaryCheck",out _))
            {
                Reviews++;
                return Answer(new {grounded=approve,sameMoment=true,voice=true,noPrediction=true,noDisclosure=true,
                    noNewAction=true,worthKeeping=true});
            }
            if(json.TryGetProperty("characterJournal",out _))
            {
                Journals++;
                return Answer(new {evidence="returned to the station",entry=Journal});
            }
            Check.That(json.TryGetProperty("journalCheck",out _),"Unknown agent request.");
            return Answer(new { firstPerson=true,faithful=true,@private=true,voice=approve,noNewFacts=true,noPrediction=true });
        }
    }

    private static async Task Exercise(bool train=false,bool skipped=false,bool accepted=true)
    {
        var catalog=Catalog(train);
        var book=catalog.Latest.Single();
        var store=new MemoryStore();
        var identity=await store.BookOwnerAsync(Owner,book.Book.Id);
        var access=new AiCreditAccess(new ReadingGenerationChecks.Meter());
        var model=new Model(access,train,accepted);
        var library=new ReaderLibrary(catalog,store,identity,new(model),new(model,access),access);
        var view=await library.StartAsync(book.Book.Id);
        Task<ReadingView> Pick(ReadingView v,string id)=>library.WithSnapshot(v).ChooseAsync(v.Id,v.Revision,id,v.SubmissionId);
        for(int i=0;i<7;i++)view=await Pick(view,i==0 && skipped?"other":"act");
        view=await library.WithSnapshot(view).SetGenerationAsync(view.Id,view.Revision,
            new(GenerationMode.FullyDynamic,27,80) { Model="fixture/literature",LiteraryDirector=true,CharacterJournal=true });
        model.Operation=view.SubmissionId;
        var arrived=await Pick(view,"act");
        var save=arrived.Snapshot!.Save;
        var current=save.Moments[^1];
        Check.That(model.Directors==1 && model.Reviews==(skipped?0:1) && model.Journals==0 &&
            current.Direction?.Actor==Actor && current.Direction.Revision==8 &&
            current.Text.Contains(train?Hint:Return)==(accepted&&!skipped) &&
            (current.Direction.EarlierTurn==1)==(!train&&accepted&&!skipped) &&
            save.State.Revision==8 && save.State.Minute==16 && book.Scene("stop8").Passage==(train?Train:Anchor),
            $"Director eligibility, history or disclosure changed. train={train}, skip={skipped}, accepted={accepted}, reviews={model.Reviews}");
        if (!train && accepted && !skipped)
            Check.That(arrived.History[^1].EarlierChoiceTurn==1,"Missing historical source for the late callback.");
        var reviewed=await library.ReviewArrivalAsync(arrived,default);
        var replay=await Pick(view,"act");
        await library.ReviewArrivalAsync(arrived,default);
        var read=await library.GetAsync(view.Id);
        Check.That(model.Directors==1 && model.Journals==1 && ReaderLibrary.Reflections(read).Count==(accepted?1:0) &&
            read.Choices.SequenceEqual(arrived.Choices) && read.History.Count==arrived.History.Count &&
            read.Paragraphs.SequenceEqual(replay.Paragraphs) && reviewed.Minute==arrived.Minute &&
            ReadingWork.Current==null && access.Current==null,"Journal review, replay or saved turn changed.");
        if(accepted)
        {
            Check.That(ReaderLibrary.Reflections(read).Single().Text==Journal &&
                ReaderLibrary.Reflections(await library.ForkAsync(read.Id,6)).Count==0,
                "A reflection crossed the fork or disappeared on reload.");
        }
        model.Operation=read.SubmissionId;
        await Pick(read,"walk");
        Check.That(model.Applied,"The saved direction never affected the next request.");
    }

    internal static async Task RunAsync()
    {
        await Exercise();
        await Exercise(skipped:true);
        await Exercise(accepted:false);
        await Exercise(train:true);
        Console.WriteLine("Passed literary direction, a delayed callback, foreshadowing, independent review, journal and fork isolation.");
    }
}
