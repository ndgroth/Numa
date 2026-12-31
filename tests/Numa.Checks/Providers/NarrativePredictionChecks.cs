using System.Text.Json;
using Numa.Core;
using Numa.Intelligence;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class NarrativePredictionChecks
{
    private sealed class Provider(params object?[] responses) : IStoryProvider
    {
        public bool Enabled => true;
        internal List<JsonElement> Inputs { get; }=[];

        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,
            CancellationToken token=default)
        {
            token.ThrowIfCancellationRequested();
            var answer=responses[Inputs.Count];
            Inputs.Add(JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web));
            return Task.FromResult<JsonElement?>(answer==null ? null : JsonSerializer.SerializeToElement(answer));
        }
    }

    private static PredictionModel Constant(PredictionTask task,float bias) =>
        new(task,new float[PredictionSchema.Dimensions(task)],bias,40,.1,.2)
            {Assessment=new(40,38,.1,.25,.1,PredictionSchema.Ranking(task) ? .95 : null)};

    private static ReadingWork Scope(PredictionEngine engine,Reading state,PublishedBook book) =>
        new(new("fixture",state.Id,state.Revision,book.Digest,Guid.NewGuid()),executor:new(predictions:engine));

    internal static async Task RunAsync()
    {
        var samples=new List<PredictionBatch>();
        var engine=new PredictionEngine([
            Constant(PredictionTask.MemoryRelevance,0) with {Weights=[0,0,0,0,1,0]},
            Constant(PredictionTask.DraftRejection,1),
            Constant(PredictionTask.CharacterResponse,0),
            Constant(PredictionTask.ContinuityRisk,1),
            Constant(PredictionTask.CallbackTiming,0) with {Weights=[1,0,0,0,0,0]},
            Constant(PredictionTask.Pacing,0),Constant(PredictionTask.VoiceConsistency,0),
            Constant(PredictionTask.DialogueRepetition,1),Constant(PredictionTask.ProseRepetition,1)
        ],samples.Add);
        await MemoriesAsync(engine,samples);
        await DraftsAsync(engine);
        await RepliesAsync(engine);
        await CharacterForecastsAsync();
        await CorrectionsAsync(engine);
        await DirectorAsync(engine);
        await OutcomesAsync(engine,false);
        await OutcomesAsync(engine,true);
        double[] Outcomes(PredictionTask task) =>
            samples.SelectMany(b=>b.Rows).Where(r=>r.Task==task).Select(r=>r.Label).ToArray();
        Check.That(samples.All(PredictionSchema.Valid) &&
            Outcomes(PredictionTask.DraftRejection).SequenceEqual([0d,1d]) &&
            Outcomes(PredictionTask.VoiceConsistency).SequenceEqual([1d,1d]) &&
            Outcomes(PredictionTask.Pacing).SequenceEqual([1d,1d]) &&
            Outcomes(PredictionTask.CallbackTiming).SequenceEqual([0d,1d]) &&
            Outcomes(PredictionTask.ProseRepetition).Contains(0d) &&
            Outcomes(PredictionTask.DialogueRepetition).Contains(1d) &&
            Outcomes(PredictionTask.CharacterResponse).SequenceEqual([1d,0d]) &&
            Outcomes(PredictionTask.ContinuityRisk).SequenceEqual([0d,1d]),
            "An abstention, malformed proposal, unverified reply or failed review produced a training label.");
        foreach (var task in new[]{PredictionTask.CharacterMotivation,PredictionTask.EmotionalResponse,
            PredictionTask.RelationshipChange,PredictionTask.ThreadImportance,PredictionTask.ThreadInterest})
            Check.That(Outcomes(task).SequenceEqual([1d,0d,1d,0d]),$"Unexpected {task} labels or duplicate observations.");
        Console.WriteLine("Passed memory and callback ordering, verified narrative forecasts and bilingual thread decisions.");
    }

    private sealed record Recall : IAgentQuestion<MemoryMatch?>;

    private static async Task MemoriesAsync(PredictionEngine engine,List<PredictionBatch> samples)
    {
        const string passage="At sunset the captain returned the compass.";
        MemoryCandidate[] entries=[new(4183,"glassworks","The west furnace would be cold by morning.",null),
            new(7793,"compass","The captain promised to bring it back.",null)];
        var book=WritingQualityChecks.Edition(12);
        var state=book.StartReading(null);
        foreach (var (predictor,reorder,accept) in new (PredictionEngine,bool,bool)[]
        {
            (engine,true,true),(engine,true,false),(new([],samples.Add),false,true),
            (new([Constant(PredictionTask.MemoryRelevance,.5f)]),false,true),
            (PredictionEngine.Disabled,false,true)
        })
        {
            using var work=Scope(predictor,state,book);
            using var bus=work.OpenAgents(default);
            var provider=new Provider(new {candidate=reorder ? 1 : 2,relation="promise-kept",quote=passage},
                new {approved=accept});
            bus.Handle<Recall,MemoryMatch?>(AgentDirectory.RecallInteraction,
                (_,_,_)=>new(new StoryWriter(provider).ReviewConnectionAsync(passage,entries)));
            bus.AllowInference<Recall>(2);
            var match=await bus.AskAsync(AgentRole.Journal,new Recall());
            var choices=provider.Inputs[0].GetProperty("candidates");
            Check.That(choices.GetArrayLength()==2 && choices.EnumerateArray().All(c=>c.EnumerateObject().Count()==4),
                "The memory selector changed the eligible set or disclosed a score.");
            Check.That(choices[0].GetProperty("cue").GetString()==entries[reorder ? 1 : 0].Cue,
                $"The memory selector lost the expected ordering (reordered={reorder}).");
            Check.That(match?.Revision==(accept ? entries[1].Revision : (int?)null) &&
                provider.Inputs.Count==2 && provider.Inputs[1].GetProperty("candidate").GetProperty("cue").GetString()==entries[1].Cue,
                $"The memory selector mapped the wrong source (approved={accept}, revision={match?.Revision}, calls={provider.Inputs.Count}).");
        }
        using (Scope(engine,state,book))
        {
            var direct=new Provider(new {candidate=2,relation="promise-kept",quote=passage},new {approved=true});
            var match=await new StoryWriter(direct).ReviewConnectionAsync(passage,entries);
            Check.That(match?.Revision==entries[1].Revision &&
                direct.Inputs[0].GetProperty("candidates")[0].GetProperty("cue").GetString()==entries[0].Cue,
                "A direct action request inherited the confirmed memory agent’s ordering.");
        }
        var groups=samples.Where(b=>b.Rows[0].Task==PredictionTask.MemoryRelevance).ToArray();
        Check.That(groups.Length==2 && groups.All(b=>b.Rows is
            [{Task:PredictionTask.MemoryRelevance,Label:0,Baseline:1},{Task:PredictionTask.MemoryRelevance,Label:1,Baseline:0}]),
            "An unreviewed ranking was learned or the original order was lost.");
    }

    private static async Task DraftsAsync(PredictionEngine engine)
    {
        const string passage="The latch rose under my thumb.";
        var book=WritingQualityChecks.Edition(12);
        var state=book.StartReading(null);
        var veto=JsonSerializer.Deserialize<JsonElement>(WritingQualityChecks.Literary.Replace("\"disclosure\":true","\"disclosure\":false"));
        foreach (var (verdict,accepted) in new (object?,bool)[]
            {(WritingQualityChecks.Approval,true),(veto,false),(null,false),(new {invalid=true},false)})
        {
            using var work=Scope(engine,state,book);
            var provider=new Provider(new {passage},verdict);
            var draft=await new StoryWriter(provider).NarrateAsync(book,state,book.Scene("pier").Actions.Single(),null,"");
            Check.That(draft==(accepted ? passage : null) && provider.Inputs.Count==2,
                "A rejection prediction changed a draft decision or the review budget.");
        }
    }

    private static async Task RepliesAsync(PredictionEngine engine)
    {
        const string words="I lose my place every time I read a proof. What would you ask me first?";
        const string reply="Where do you lose your place?";
        var source=CommunicationChecks.Book();
        var scene=source.Scenes[0];
        scene.People.RemoveAll(p=>p.Id!="echo");
        var book=new PublishedBook(source,new(),"communication",new Dictionary<string,string>());
        var state=CharacterDialogue.Speak(source,StoryEngine.Start(source),"echo",words,null).State;
        foreach (var (speech,approve) in new[]{ (true,true),(false,true),(false,false) })
        {
            using var work=Scope(engine,state,book);
            var provider=new Provider(speech ? new {reply} : new {silent=true},new {approved=approve});
            var result=await new StoryWriter(provider).ReactionAsync(book,state,scene.People.Single(),words);
            Check.That((result!=null)==approve && result?.Words==(speech ? reply : null) && provider.Inputs.Count==2,
                "A response prediction overrode the listener or disclosed a rejected answer.");
        }
        var previous=CharacterDialogue.Speak(source,StoryEngine.Start(source),"echo","What would you say?",reply).State;
        var second=CharacterDialogue.Speak(source,previous,"echo",words,null).State;
        using (Scope(engine,second,book))
        {
            var duplicate=new Provider(new {reply});
            Check.That(await new StoryWriter(duplicate).ReplyAsync(book,second,scene.People.Single(),words)==null &&
                duplicate.Inputs.Count==1,"A prediction bypassed the repeated reply check.");
        }
    }

    private static async Task CharacterForecastsAsync()
    {
        const string privateText="Private editorial note about the clock.";
        var mind=new CharacterConsciousness("one","two",9,91,25,78,"cautious",[],[],[],[],[])
        {
            Interpretations=[new(7,70,"Pressure",privateText,"pause","reinforced",74,null)],
            Emotions=[new("apprehension",80,7,70,false),new("warmth",61,9,91,false)],
            Expectation=new("pressure","reinforced",70,3,3,9,null)
        };
        var pair=new CharacterInspection("A","B",mind)
            {Journey=new("support after a breach",3,9,1,1,[3,7,9],privateText)};
        var warning=CharacterForecast.For(pair);
        Check.That(warning.Continuity.Contains("breach") && warning.Emotion.Contains("coexist") &&
            warning.Relationship.Contains("deepen") && !JsonSerializer.Serialize(warning).Contains(privateText),
            "The local forecast lost conflicting evidence or exposed an account.");
        var repaired=CharacterForecast.For(pair with
        {
            Journey=new("repaired",3,9,0,1,[3,7,9],null),
            Mind=mind with {Interpretations=[],Expectation=null,
                Emotions=[mind.Emotions[0],new("relief",61,9,91,false)]}
        });
        Check.That(repaired.Emotion.Contains("ease") && repaired.Relationship.Contains("repair"),
            "A verified repair did not distinguish relief from unearned forgiveness.");
        var unknown=CharacterForecast.For(pair with {Journey=null,Mind=mind with {Interpretations=[]}});
        Check.That(CharacterForecast.For(pair with {Mind=mind with {Revision=2}})==unknown &&
            CharacterForecast.For(pair with {Mind=mind with {TargetId=null}})==unknown &&
            CharacterForecast.For(pair with {Mind=mind with {Emotions=[mind.Emotions[0] with {Suppressed=true}]}}).Emotion==
                unknown.Emotion,
            "An absent relationship, future turn or suppressed feeling produced an unsupported warning.");

        const string prompt="Can you hear the bell?";
        var (source,state)=ProfileVoiceChecks.Crossing("Which path?", "How far?", "Why now?");
        var pending=CharacterDialogue.Speak(source,state,"liv",prompt,null).State with
            { ProfileEdits=[new("liv",null,"attention",2,0,50,true,privateText)] };
        var book=new PublishedBook(source,new(),"voice-study",new Dictionary<string,string>());
        var scene=book.Scene(pending.SceneId);
        var view=ProfileTimeline.WritingView(source,scene,pending,"liv");
        const string denial="I never ask questions.";
        string? Compare(string line,ProfileWritingView style,string? approved=null)=>
            CharacterConsistency.Dialogue(source,scene,pending,"liv",prompt,line,style,approved);
        Check.That(Compare(denial,view)=="personality-conflict" &&
            Compare("Je ne pose jamais de questions.",view)=="personality-conflict" &&
            Compare(denial,view,denial)==null && Compare(denial,view with {ChangedSituation=true})==null &&
            Compare(denial,view with {RestrainedDisplay=true})==null &&
            Compare(denial,view with {Speech=view.Speech with {Samples=2}})==null &&
            Compare("I never ask questions?",view)==null,
            "A voice conflict needs a strong attributed pattern and must preserve authorized exceptions.");
        var provider=new Provider(new {reply=denial},new {approved=true});
        var trace=new List<WritingDiagnostic>();
        var draft=await new StoryWriter(provider,diagnostics:trace.Add).ReplyAsync(book,pending,scene.People.Single(),prompt);
        Check.That(draft==null && trace is [{Reason:"personality-conflict",Final:true}] &&
            provider.Inputs.Count==1 && !provider.Inputs[0].GetRawText().Contains(privateText) &&
            pending.CharacterMemories.All(m=>m.Item!=denial),
            "A generated denial bypassed the local consistency check or supplied private evidence to a writer.");
    }

    private static async Task DirectorAsync(PredictionEngine engine)
    {
        var book=LiteraryDirectorChecks.Catalog(false).Latest.Single();
        var origin=book.StartReading(null);
        var save=ReaderTurn.Open(book,origin,MenuComposer.Local(book,origin));
        var reader=new ReaderTurn(()=>null,(b,s,_)=>Task.FromResult(MenuComposer.Local(b,s)),(_,_,_)=>null);
        for (int i=0;i<8;i++)
            save=await reader.AdvanceAsync(book,save,new(Guid.NewGuid(),i,"act",false,null,null),null);
        var current=book.Scene(save.State.SceneId);
        BookEdition ChangedOwner(string role)=>book.Book.WithProfileIdentities(
            new Dictionary<string,IReadOnlyDictionary<int,string>>
            {
                [role]=new Dictionary<int,string> { [1]="earlier",[current.Chapter]="later" }
            });
        Check.That(NarrativePredictions.SameHistory(book.Book,current,save.State) &&
            !NarrativePredictions.SameHistory(ChangedOwner(current.ViewpointId),current,save.State) &&
            !NarrativePredictions.SameScope(ChangedOwner("guide"),current,"stop0","guide") &&
            !NarrativePredictions.SameScope(book.Book,new Scene { ViewpointId=current.ViewpointId,
                Chapter=current.Chapter,HistoryScope="elsewhere" },"stop0"),
            "A replacement speaker, partner or separate history inherited a narrative comparison.");
        var settings=new GenerationSettings(GenerationMode.FullyDynamic,20,80) {Model="fixture",LiteraryDirector=true};
        save=save with {Generation=settings};
        var arrival=ReadingIntelligence.Delivered(book,save)!.Value;
        foreach (bool select in new[]{false,true})
        {
            using var work=Scope(engine,save.State,book);
            using var bus=work.OpenAgents(default);
            var provider=new Provider(new {pace="linger",focus="detail",opportunity=select?1:0,
                    sentence=select ? "I recognised the crease in the blue ticket." : ""},
                new {grounded=true,sameMoment=true,voice=true,noPrediction=true,noDisclosure=true,
                    noNewAction=true,worthKeeping=true});
            new StoryWriter(provider).RegisterArrival(bus,book,save,settings);
            var result=await bus.AskAsync(AgentRole.Orchestrator,new StoryWriter.DirectArrival(arrival));
            Check.That((result.Moments[^1].Direction?.EarlierTurn==1)==select && provider.Inputs.Count==(select?2:1),
                "The callback ranking lost the earlier evidence or bypassed independent review.");
            var signals=LiteraryDirector.Measure(book.Book,arrival.Destination,save.State,1);
            var cue=new DirectorOpportunity(1,"return","blue ticket","creased blue ticket");
            Check.That(NarrativePredictions.Pace(signals with {Pace="urgent"})==null &&
                NarrativePredictions.CallbackOrder([NarrativePredictions.Callback(signals,6,1,cue),null,
                    NarrativePredictions.Callback(signals,24,1,cue)]).SequenceEqual([2,1,0]),
                "A forecast displaced a fixed opportunity or overrode urgency.");
        }
    }

    private static async Task OutcomesAsync(PredictionEngine engine,bool french)
    {
        var source=french ? "Le portail ferme à midi." : "The gate closes at noon.";
        var promise=french ? "Je promets de livrer le paquet." : "I promise to deliver the parcel.";
        var delivery=french ? "Livrer le paquet" : "Deliver the parcel";
        var edition=new BookEdition
        {
            Id="dispatch",Edition="1.0",Title="Riverside",Author="Fixture",FormatVersion=17,
            Description="An errand.",StartScene="dock",Cover="cover.png",IncidentalPolicy=new(),
            NarrativeStyle=new() { Tense="Present",Perspective="First person",Tone="Quiet" },
            Characters=[new(){Id="protagonist",Name="Jo"},new(){Id="lin",Name="Lin"}],
            Facts=[new(){Id="friend",Kind="relationship",Label="I trust Lin.",ReaderVisible=true,
                Relationship=new("protagonist","lin","trust")}],
            Scenes=[
                new(){Id="dock",Chapter=1,Title="Dock",Location="Wharf",ViewpointName="Jo",Passage=source,
                    People=[new(){Id="lin",Name="Lin",SubjectName="Jo",ObservesActions=true}],
                    World=new(){Narrative=[new("goal","one","seed",source,promise),
                        new("goal","two","resolve",source,"I kept my word.")]},
                    Actions=[
                        new(){Id="one",Label="Make a promise",Passage=promise},
                        new(){Id="two",Label=delivery,Passage=delivery+".",WitnessSummary=delivery,Add=["friend"],
                            EmotionalEffect=new("lin","Relief","The package arrived.","Lin breathed easily."),
                            Motives=[new("lin","errand",delivery,[new("help",2),new("distance",-1)])]},
                        new(){Id="three",Label=french ? "Attendre" : "Wait here",Passage="I wait."},
                        new(){Id="four",Label="Leave",Passage="I walk home.",To="home"}]},
                new(){Id="home",Chapter=2,Title="Home",Location="Home",Passage="I rest.",Ending=true}
            ]
        };
        var book=new PublishedBook(edition,new(),"dispatch",new Dictionary<string,string>());
        var state=book.StartReading(null);
        var reader=new ReaderTurn(()=>null,(b,s,_)=>Task.FromResult(MenuComposer.Local(b,s)),(_,_,_)=>null);
        Task<SavedRun> Select(SavedRun from,string id)=>reader.AdvanceAsync(book,from,
            new(Guid.NewGuid(),from.State.Revision,id,false,null,null),null);
        var before=await Select(ReaderTurn.Open(book,state,MenuComposer.Local(book,state)),"one");
        foreach (var id in new[]{"two","three"})
        {
            var forecast=NarrativePredictions.BeforeTurn(book,before,engine,["two","three"])!;
            var saved=await Select(before,id);
            var wrong=saved with { State=saved.State with {Id=Guid.NewGuid()} };
            NarrativePredictions.BeforeTurn(book,before,engine,["two","three"])!.AfterCommit(wrong);
            forecast.AfterCommit(saved);
            forecast.AfterCommit(saved);
        }
    }

    private static async Task CorrectionsAsync(PredictionEngine engine)
    {
        var edition=CommunicationChecks.Book();
        edition.Scenes[0].Actions[1]=new() {Id="bring",Label="Bring the brass compass",
            Passage="Ari brought the brass compass aboard.",To="crossing"};
        edition.Scenes[2]=new() { Id="crossing",Title="The crossing",Location="Ferry",ViewpointName="Ari",
            Passage="The brass compass was ashore.",Ending=true };
        var book=new PublishedBook(edition,new(),"crossing",new Dictionary<string,string>());
        var state=book.StartReading(null);
        var start=ReaderTurn.Open(book,state,MenuComposer.Local(book,state));
        var reader=new ReaderTurn(()=>null,(b,s,_)=>Task.FromResult(MenuComposer.Local(b,s)),(_,_,_)=>null);
        var arrival=await reader.AdvanceAsync(book,start,new(Guid.NewGuid(),0,"bring",false,null,null),null);
        var settings=new GenerationSettings(GenerationMode.FullyDynamic,20,80) {Model="fixture",ReconcilePassages=true};
        var save=arrival with { Generation=settings };
        var change=new {edits=new[]{new {line=1,kind="conflict",events=new[]{1},text="The brass compass was aboard."}}};
        var vote=PassageReconciliation.Tests.ToDictionary(key=>key,_=>true);
        foreach (var (proposal,review,approved) in new (object,object?,bool)[]
        {
            (new {edits=Array.Empty<object>()},null,false),(new {invalid=true},null,false),
            (change,new {necessary=true},false),(change,vote,true)
        })
        {
            using var work=Scope(engine,arrival.State,book);
            using var bus=work.OpenAgents(default);
            var provider=new Provider(proposal,review);
            new StoryWriter(provider).RegisterArrival(bus,book,save,settings);
            var result=await bus.AskAsync(AgentRole.Orchestrator,new StoryWriter.CorrectArrival());
            Check.That((result.Moments[^1].Repair!=null)==approved && result.State==save.State &&
                provider.Inputs.Count==(review==null ? 1 : 2),"A continuity forecast changed a guarded correction.");
        }
    }
}
