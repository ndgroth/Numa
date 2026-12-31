using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Numa.BookStudio;
using Numa.Core;
using Numa.Intelligence;
using Numa.Web.Services;

namespace Numa.Checks;

// A new Studio workspace and a new reader store. Neither knows any scene, action
// or character identifier before importing the document.
internal static class ImportReadinessChecks
{
    private const string Manuscript="""
        # The last light

        ## The keeper

        Cora asked Theo about the brass lantern. Theo smiled.

        ## Low water

        Cora watched the tide. The bell rang.

        ## The headland

        Cora held the brass lantern. Theo nodded.
        """;

    private sealed class Offline : IStoryProvider
    {
        internal int Calls;
        public bool Enabled=>false;
        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,
            CancellationToken cancellationToken=default)
        {
            Interlocked.Increment(ref Calls);
            throw new InvalidOperationException("The import rehearsal cannot contact a provider.");
        }
    }

    // Only the writer and its reviewer receive a scripted local response.
    // The deliberately negative verdict must discard the draft on this turn.
    private sealed class LocalReview(AiCreditAccess credits) : IStoryProvider
    {
        internal const string Draft="Cora let the question stand. A further word might suggest the answer.";
        internal List<(StoryTask Task,AiCreditAccess.Authorization? Scope)> Calls { get; }=[];
        public bool Enabled=>true;
        public bool UsesLocalWriting=>true;
        public string LocalWritingModel=>"import-fixture";
        public Task<IReadOnlyList<ReadingModelOption>> ReadingModelsAsync(CancellationToken cancellationToken=default)=>
            Task.FromResult<IReadOnlyList<ReadingModelOption>>([new(ReadingModelOption.LocalId,"Local fixture",true)]);
        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,
            CancellationToken cancellationToken=default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Calls.Add((task,credits.Current));
            var evidence=JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
            Check.That(!evidence.GetRawText().Contains("Theo nodded",StringComparison.Ordinal) &&
                !evidence.GetRawText().Contains("watched the tide",StringComparison.Ordinal),
                "The writer or reviewer could read future text from the imported book.");
            return Task.FromResult<JsonElement?>(task switch
            {
                StoryTask.Prose=>JsonSerializer.SerializeToElement(new {passage=Draft}),
                StoryTask.Reasoning when evidence.GetProperty("candidatePassage").GetString()==Draft =>
                    JsonSerializer.Deserialize<JsonElement>(WritingQualityChecks.Literary.Replace(
                        "\"disclosure\":true","\"disclosure\":false",StringComparison.Ordinal)),
                _=>throw new InvalidOperationException("Unexpected dispatch in the scripted import rehearsal.")
            });
        }
    }

    internal static async Task RunAsync()
    {
        var root=Directory.CreateTempSubdirectory("numa-import-readiness-");
        var provider=new Offline();
        try
        {
            var builder=Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName=Environments.Production });
            builder.Configuration["Numa:Studio:Path"]=root.FullName;
            builder.Services.AddSingleton<IStoryProvider>(provider);
            builder.Services.AddSingleton<StudioWorkspace>();
            using var host=builder.Build();
            var studio=host.Services.GetRequiredService<StudioWorkspace>();
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(60));
            var token=timeout.Token;
            using var text=new MemoryStream(Encoding.UTF8.GetBytes(Manuscript));
            var project=await studio.ImportAsync(new FormFile(text,0,text.Length,"manuscript","last-light.md"),token);
            var source=studio.Source(project.Id);
            Check.That(source.Chapters.Count==3 && project.Draft==null && project.Build==null,
                "The uploaded manuscript must open as a fresh three-section project.");
            var request=new StudioRequest("The last light","Rehearsal","A coastal lantern station",["Cora","Theo"]);
            await studio.SaveSetupAsync(project.Id,request.Title,request.Author,project.BookId,project.Edition,
                request.PeriodGuidance,"Cora, Theo");
            var draft=studio.CreateCompleteDraft(studio.Project(project.Id),source,request,token:token);
            using var upload=new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(draft,StudioWorkspace.Json));
            await studio.UpdateDraftAsync(project.Id,new FormFile(upload,0,upload.Length,"file","draft.json"),null,token);
            var built=studio.Project(project.Id);
            var status=studio.Status(project.Id);
            Check.That(built.Build!=null && built.Review!=null && !status.Busy,
                $"Studio could not review the imported book. {status.Stage} · {status.Detail}");
            var folder=studio.BuildPath(built);
            upload.Position=0;
            await Check.ThrowsAsync<InvalidOperationException>(()=>studio.UpdateDraftAsync(project.Id,
                new FormFile(upload,0,upload.Length,"file","stale-draft.json"),null,token),
                "A stale draft upload replaced the reviewed build.");
            Check.That(studio.Project(project.Id).Build==built.Build,"A rejected import changed the build revision.");
            var receipt=PublicationReadiness.VerifyReviewedBuild(folder,built);
            var readiness=PublicationReadiness.Inspect(folder,receipt.Fingerprint);
            var report=studio.PlaytestReport(built);
            Check.That(readiness is {OpeningsChecked:>=3,ReviewClear:true} &&
                report is {RoutesCompleted:>=3,EarnedCallbacksPlayed:>0},
                "The import requires a matching review, a manuscript route, two roles and a tested callback.");
            Check.That(report!.Readiness is {Version:1,CharacterOpenings:>=2,SourceOpenings:1,
                    OpeningsWithChoices:>0,EligibleOpeningDecisions:>0} survey &&
                survey.CharacterOpenings+survey.SourceOpenings==readiness.OpeningsChecked &&
                survey.PrincipalRoles+survey.SupportingRoles+survey.CameoRoles==survey.CharacterOpenings,
                "The saved Studio survey must agree with the reviewed picker and report an eligible initial choice.");
            var catalog=new BookCatalog(folder);
            var edition=catalog.Current(project.BookId);
            var atlas=ManuscriptAtlas.For(edition.Book,token);
            Check.That(atlas.Connections.Count>0 && !atlas.Truncated &&
                source.Chapters.All(ch=>edition.Book.Scenes.Any(scene=>scene.ViewpointId==FullBookCompiler.BaselineId &&
                    scene.Chapter==ch.Number && scene.Passage==string.Join("\n\n",ch.Paragraphs.Select(p=>p.Text)))),
                "The reviewed edition lost source words or its editorial connections.");
            var reviewed=studio.Draft(built);
            var role=reviewed.Cast.Single(p=>p.Name=="Cora").Id;
            var decision=reviewed.Scenes.Where(s=>s.Viewpoint==role && s.Chapter==1)
                .SelectMany(s=>s.Choices).Single(c=>c.ChoiceEvidence!=null && c.CallbackTarget!=null);
            Console.WriteLine($"Studio import · {source.Chapters.Count} sections · {readiness.OpeningsChecked} viewpoints · " +
                $"{atlas.Connections.Count} editorial links · {report.EarnedCallbacksPlayed} callbacks playtested.");
            await ReadAsync(catalog,edition,decision,provider,token);
            Check.That(provider.Calls==0,"An offline import or turn attempted a model request.");
        }
        finally { root.Delete(recursive:true); }
        Check.That(!Directory.Exists(root.FullName),"The rehearsal workspace survived cleanup.");
        Console.WriteLine("Passed fresh Studio import, review, reader choices, media handoff, reload, isolation and cleanup.");
    }

    private static async Task ReadAsync(BookCatalog catalog,PublishedBook edition,SceneChoice decision,
        Offline provider,CancellationToken token)
    {
        const string owner="import-reader";
        var store=new MemoryStore();
        var identity=await store.BookOwnerAsync(owner,edition.Book.Id);
        var credits=new AiCreditAccess(new ReadingGenerationChecks.Meter());
        ReaderLibrary Reader()=>new(catalog,store,identity,new(provider),new(provider),credits);
        var reader=Reader();
        async Task<ReadingView> Start()
        {
            var opening=await reader.StartAsync(edition.Book.Id);
            var lead=opening.Personas.Single(p=>p.Name=="Cora");
            return await reader.WithSnapshot(opening).ChoosePersonaAsync(opening.Id,opening.Revision,lead.ActionId,opening.SubmissionId);
        }
        async Task<ReadingView> Choose(ReadingView view,ChoiceCard choice)
        {
            Check.That(view.Choices.Count<=StoryEngine.MaximumSuggestions,"The reader offered too many suggestions.");
            var next=await reader.WithSnapshot(view).ChooseAsync(view.Id,view.Revision,choice.Id,view.SubmissionId);
            Check.That(next.Id==view.Id && next.Revision==view.Revision+1,"One displayed choice must commit one turn.");
            return next;
        }
        try
        {
            var picker=await reader.StartAsync(edition.Book.Id);
            var original=picker.Personas.Single(p=>p.IsManuscript);
            var source=await reader.WithSnapshot(picker).ChoosePersonaAsync(picker.Id,picker.Revision,original.ActionId,picker.SubmissionId);
            var manuscript=source.Snapshot!.Save;
            Check.That(edition.Scene(manuscript.State.SceneId).ViewpointId==FullBookCompiler.BaselineId,
                "The complete-book opening led to a character path.");
            var shown=SourceReading.Window(edition,manuscript,0)!.Value;
            var openingPage=new MediaWindow(0,0,ChoiceWindow.WordCount(manuscript.Moments[^1].Text.AsSpan(0,shown.End)));
            await reader.EstimateMediaAsync(source,openingPage,token);
            var first=await reader.AiActivityAsync(source,token,openingPage);
            var health=IntegrationAudit.Inspect(edition,manuscript,first,false,false,false,null,null);
            CapabilityHealth Gate(AgentRole role)=>health.Single(g=>g.Name==AgentNames.Display(role));
            Check.That(first.Media is {Photos:not null,Sound:not null} && first.Jobs.Count==0 &&
                new[]{AgentRole.Media,AgentRole.SoundEstimator,AgentRole.PhotoEstimator}.All(role=>
                    Gate(role) is {Status:"Ready",Observed:>0}) && !Gate(AgentRole.Prose).ReaderEnabled,
                "The complete-book page must report observed media agents with automatic prose disabled.");
            var left=await Start();
            var right=await Start();
            Check.That(left.Id!=right.Id && left.Chapter==1 && right.Chapter==1,
                "Two starts must produce distinct reading identities.");
            var asked=await Choose(left,left.Choices.Single(c=>c.Label==decision.Label));
            var bypassed=await Choose(right,right.ContinueReading!);
            Check.That(asked.Chapter==2 && bypassed.Chapter==2 && asked.Choices.All(c=>c.Label!=decision.CallbackLabel),
                "The eventual reply must stay unavailable at the intervening passage.");
            var save=asked.Snapshot!.Save;
            var page=new MediaWindow(0,0,ChoiceWindow.WordCount(save.Moments[^1].Text));
            await reader.EstimateMediaAsync(asked,page,token);
            var activity=await reader.AiActivityAsync(asked,token,page);
            var other=await reader.AiActivityAsync(bypassed,token,page);
            Check.That(activity.Media is {Sound:not null,Photos:not null} && other.Media==null &&
                new[]{AgentRole.SoundEstimator,AgentRole.PhotoEstimator}.All(role=>activity.Exchanges.Any(item=>
                    item.Sender==AgentNames.Display(AgentRole.Media) && item.Recipient==AgentNames.Display(role) &&
                    item.Status==AgentExchangeStatus.Answered && item.Revision==asked.Revision)),
                "The imported passage did not reach both media specialists in the correct reading.");
            var saved=await Reader().GetAsync(asked.Id);
            var firstChoice=save.State.Revision;
            bool HandedOff(SavedRun state)=>AgentContinuity.From(edition,state).Any(h=>h.Turn==firstChoice &&
                h.From==AgentNames.Display(AgentRole.World) && h.To==AgentNames.Display(AgentRole.Causality));
            Check.That(saved.Revision==asked.Revision && saved.History[^1].Text==asked.History[^1].Text,
                "Media assessment or reload changed the story.");
            Check.That(HandedOff(saved.Snapshot!.Save),
                "The first character decision after the picker must reach the chapter-two continuity check.");
            var yes=await Choose(saved,saved.ContinueReading!);
            var no=await Choose(bypassed,bypassed.ContinueReading!);
            var response=yes.Choices.Single(c=>c.Label==decision.CallbackLabel);
            Check.That(yes.Chapter==3 && no.Chapter==3 && no.Choices.All(c=>c.Id!=response.Id),
                "The bypassing reader learned an unearned callback.");
            await Check.ThrowsAsync<InvalidOperationException>(()=>reader.ChooseAsync(no.Id,no.Revision,response.Id,no.SubmissionId),
                "A copied action must fail the current reading's eligibility check.");
            var answered=await Choose(yes,response);
            var replay=await Reader().GetAsync(answered.Id);
            var trace=reader.ReviewDecisions(replay).Trace(replay.Snapshot!.Save.State.Revision);
            Check.That(trace.Steps.Any(step=>step.Title==decision.Label) &&
                trace.Steps.Any(step=>step.Title==response.Label && step.FromTurn==firstChoice),
                "The journal lost the connection from the imported decision to its earned reply after reload.");
            // Corrupt local copies only. No fabricated evidence is persisted.
            var row=replay.Snapshot!;
            var history=row.Save;
            var firstTurn=history.State.Turns[0];
            var foreign=picker.Personas.Single(p=>p.Name=="Theo");
            void Reject(Turn entry,Moment before,string reason)
            {
                var invalid=history with
                {
                    State=history.State with {Turns=[entry,..history.State.Turns.Skip(1)]},
                    Moments=[history.Moments[0],before,..history.Moments.Skip(2)]
                };
                var changed=replay with {Snapshot=row with {Save=invalid}};
                Check.That(!HandedOff(invalid) && !reader.ReviewDecisions(changed).Trace(trace.SelectedTurn).Steps
                    .Any(step=>step.Turn==firstChoice || step.FromTurn==firstChoice),reason);
            }
            Reject(firstTurn with {Audit=null},history.Moments[1],"An absent opening receipt authorized a link.");
            Reject(firstTurn with {ActionId=foreign.ActionId},history.Moments[1],
                "A different opening role authorized a private decision.");
            Reject(firstTurn with {Passage="A different opening."},history.Moments[1],
                "A substituted picker response authorized a decision.");
            Reject(firstTurn,history.Moments[1] with {ViewpointId=FullBookCompiler.BaselineId},
                "A different viewpoint supplied the evidence for the early decision.");
            Check.That(replay.History[^1].Text==answered.History[^1].Text && replay.Choices.All(c=>c.Id!=response.Id) &&
                (await Reader().GetAsync(no.Id)).Revision==no.Revision,"The callback was replayable twice or affected a sibling reading.");

            var role=await Start();
            var script=new LocalReview(credits);
            var dynamicReader=new ReaderLibrary(catalog,store,identity,new(script),new(provider),credits);
            var enabled=await dynamicReader.WithSnapshot(role).SetGenerationAsync(role.Id,role.Revision,
                new(GenerationMode.FullyDynamic,1,1){Model=ReadingModelOption.LocalId});
            await Check.ThrowsAsync<InvalidOperationException>(()=>dynamicReader.WithSnapshot(enabled)
                .ChooseAsync(enabled.Id,enabled.Revision,response.Id,Guid.NewGuid()),
                "The response must be ineligible before the imported decision.");
            Check.That(script.Calls.Count==0 && (await reader.GetAsync(enabled.Id)).Revision==enabled.Revision,
                "An unavailable action triggered writing or advanced the reading.");
            var selected=enabled.Choices.Single(c=>c.Label==decision.Label);
            Task<ReadingView> Commit()=>dynamicReader.WithSnapshot(enabled)
                .ChooseAsync(enabled.Id,enabled.Revision,selected.Id,enabled.SubmissionId);
            var played=await Commit();
            var retry=await Commit();
            var observed=await dynamicReader.AiActivityAsync(played,token);
            Check.That(script.Calls.Select(c=>c.Task).SequenceEqual([StoryTask.Prose,StoryTask.Reasoning]) &&
                script.Calls.All(c=>c.Scope is {Model:ReadingModelOption.LocalId} auth && auth.Owner==owner &&
                    auth.ReadingId==enabled.Id && auth.Operation==enabled.SubmissionId) &&
                observed.Jobs.Count==2 && observed.Jobs.All(j=>j.CostCents==0 && j.Status==AiJobStatus.Completed) &&
                credits.Current==null,"The imported turn used an unexpected route, exceeded two local calls or lost authorization.");
            AgentExchange Exchange(AgentRole from,AgentRole to)=>observed.Exchanges.Single(e=>
                e.Sender==AgentNames.Display(from) && e.Recipient==AgentNames.Display(to) &&
                e.Status==AgentExchangeStatus.Answered && e.Revision==enabled.Revision);
            var writer=Exchange(AgentRole.Orchestrator,AgentRole.Prose);
            var continuity=Exchange(AgentRole.Prose,AgentRole.Continuity);
            Check.That(continuity.ParentId==writer.Id && Exchange(AgentRole.Continuity,AgentRole.World).ParentId==continuity.Id &&
                new[]{AgentRole.Director,AgentRole.Reviewer,AgentRole.Memory,AgentRole.Characters}
                    .All(agent=>Exchange(AgentRole.Prose,agent).ParentId==writer.Id) &&
                observed.Jobs.All(j=>observed.Exchanges.Any(e=>e.Id==j.ExchangeId && e.Recipient==j.Agent)),
                "The imported writer lost its specialists, parent exchange or inference job.");
            Check.That(played.GenerationNotice==null && played.Revision==enabled.Revision+1 &&
                played.Snapshot!.Save.Moments[^1].Source=="authored" && played.History[^1].Text==asked.History[^1].Text &&
                retry.Revision==played.Revision && (await Reader().GetAsync(played.Id)).History[^1].Text==asked.History[^1].Text &&
                (await reader.GetAsync(no.Id)).Revision==no.Revision,
                "A reviewer veto leaked rejected prose or changed a sibling reading, or replay committed a duplicate.");
            Console.WriteLine("Passed scripted local prose, director, character, memory, world, continuity and review handoffs, disclosure veto and exact retry.");
        }
        finally
        {
            foreach (var run in await store.ListAsync(owner)) await reader.DeleteAsync(run.Id);
            Check.That((await store.ListAsync(owner)).Count==0,"A disposable import reading survived cleanup.");
        }
    }
}
