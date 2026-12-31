using System.Text.Json;
using Numa.Core;
using Numa.Intelligence;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ChapterAgentChecks
{
    private const string Owner = "lockkeeper";
    private const string Digest = "river-fixture";
    private const string Original = "The canal gate stands open.";
    private const string Changed = "The canal gate is closed.";

    internal static PublishedBook Edition(int sceneCount=ChapterPlan.MaximumScenes,bool longRoute=false)
    {
        var book = new BookEdition
        {
            Id="towpath", Title="The long river", Author="Fixture", Description="A morning on the water.",
            FormatVersion=BookEdition.DeliberationFormat, Edition="1.0", Cover="cover.png", StartScene="lock",
            NarrativeStyle=new() { Tense="Present", Perspective="Third", Tone="Quiet" }, IncidentalPolicy=new(),
            Situations=[new("opening","protagonist","Gate opening") { Minimum=0, Maximum=1, InitialValue=1 }],
            Scenes=[new()
            {
                Id="lock", Chapter=1, Title="At the lock", Location="Wharf", ViewpointName="Ivo",
                Passage="A wheel creaks in the wind.",
                Actions=[
                    new() { Id="lower", Label="Close the canal gate", Passage="Ivo closes the canal gate.",
                        SituationChanges=[new("opening") { Set=0 }] },
                    new() { Id="raise", Label="Open the canal gate", Passage="Ivo opens the canal gate.",
                        SituationChanges=[new("opening") { Set=1 }] },
                    new() { Id="leave", Label="Take the towpath", Passage="Ivo starts walking.", To="bend-0" }
                ]
            }]
        };
        for (int i=0; i<sceneCount; i++)
        {
            var last = i+1 == sceneCount;
            book.Scenes.Add(new()
            {
                Id=$"bend-{i}", Chapter=longRoute ? i+2 : i<24 ? 6 : 7, Title=$"The bend at marker {i}",
                Location="Bridge", ViewpointName="Ivo", Passage=Original, Ending=last,
                SituationClaims=[new("opening",1,0,Original,Changed)],
                Actions=last ? [] : [new() { Id="walk", Label="Walk on", Passage="Ivo walks on.", To=$"bend-{i+1}" }]
            });
        }
        book.Validate();
        return new(book,new(),Digest,new Dictionary<string,string>());
    }

    internal static async Task RunAsync()
    {
        var edition = Edition();
        var book = edition.Book;
        var engine = new ReaderTurn(() => null,(b,s,_) => Task.FromResult(MenuComposer.Local(b,s)),(_,_,_) => null);
        var start = edition.StartReading(null);
        var initial = ReaderTurn.Open(edition,start,MenuComposer.Local(edition,start));
        Task<SavedRun> Move(SavedRun from,string id) =>
            engine.AdvanceAsync(edition,from,new(Guid.NewGuid(),from.State.Revision,id,false,null,null),null);
        var lowered = await Move(initial,"lower");
        var raised = await Move(lowered,"raise");
        var settings = new GenerationSettings(GenerationMode.FullyDynamic,20,50)
            { Model="hosted/fixture", ReconcilePassages=true };
        var store = new ChapterPlanningChecks.Plans(start.Id,Owner,Digest);
        var credits = new AiCreditAccess(new ReadingGenerationChecks.Meter());
        var activity = credits.Executor.Activity;
        ReadingJob Job(int revision) => new(Owner,start.Id,revision,Digest,Guid.NewGuid());
        AgentExchange[] Trace(int revision) => activity.Snapshot(Owner,start.Id,Digest)
            .Where(item => item.Revision==revision).ToArray();

        async Task<ChapterPlan> Pass(ChapterPlanning planner,SavedRun save,int revision,ChapterPlan? prior)
        {
            store.Head = revision;
            var row = new StoredRun(save with { Generation=settings },revision,DateTimeOffset.UtcNow);
            planner.Schedule(Owner,edition,row);
            await planner.WhenIdleAsync(Owner,start.Id,Digest).WaitAsync(TimeSpan.FromSeconds(8));
            var ready = planner.Current(Job(revision),book,row.Save);
            var dependencies=BookDependencies.Trace(book,save.State,edition.Scene(save.State.SceneId));
            var targets = ChapterPlan.Targets(book,edition.Scene(save.State.SceneId),prior,dependencies);
            var focus = ChapterEvidence.Build(book,save,targets,prior?.Focus ?? [],default);
            var direct = ChapterPlan.Revise(Job(revision),save.State,targets,prior,focus,default)
                with { Dependencies=dependencies };
            Check.That(ready?.Revision==revision && store.Saved?.Revision==revision &&
                store.Saved.Data.SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(direct,JsonSerializerOptions.Web)) &&
                store.Saved.Data.SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(ready,JsonSerializerOptions.Web)),
                "The collaboration changed the private plan, priority order or persisted recipe.");
            return ready!;
        }

        ChapterPlan first;
        await using (var worker = new ChapterPlanning(store,credits:credits))
        {
            first = await Pass(worker,lowered,1,null);
            Check.That(first.Scenes.Count==ChapterPlan.MaximumScenes && first.Focus.Count==ChapterPlan.MaximumScenes &&
                first.Scenes.All(s => s.WorkingText==Changed) &&
                first.Focus.All(f => f.Sentences is [{ Revisions:[1] }]),
                "The full horizon must reflect the confirmed decision in both evidence and openings.");
            VerifyTrace(Trace(1),first.Dependencies.Count);
            Check.That(activity.Snapshot("other",start.Id,Digest).Count==0 &&
                activity.Snapshot(Owner,Guid.NewGuid(),Digest).Count==0 &&
                activity.Snapshot(Owner,start.Id,"elsewhere").Count==0 &&
                worker.Current(Job(1) with { Owner="other" },book,lowered with { Generation=settings })==null,
                "A chapter or a consultation crossed an owner, reading or publication boundary.");

            var second = await Pass(worker,lowered,2,first);
            Check.That(Trace(2).All(e => e.Recipient!=AgentNames.Display(AgentRole.Reviewer)) &&
                ReferenceEquals(first.Scenes[0].Patches[0],second.Scenes[0].Patches[0]) &&
                ReferenceEquals(first.Focus[0],second.Focus[0]),
                "An unchanged head regenerated or reported a material change to earlier work.");
            first = second;
        }

        await using var resumed = new ChapterPlanning(store,credits:credits);
        var reversed = await Pass(resumed,raised,3,first);
        VerifyTrace(Trace(3),reversed.Dependencies.Count);
        Check.That(reversed.Scenes.Count==0 && reversed.Focus.Count==ChapterPlan.MaximumScenes &&
            reversed.Focus.All(f => f.Sentences is [{ Revisions:[2,1] }]) && edition.Scene("bend-0").Passage==Original &&
            credits.Executor.Snapshot(Owner,start.Id,Digest).Count==0,
            "Recovery retained a reversed opening, lost the earlier event, changed the edition or invoked a model.");

        // A rejecting store must never produce a readiness notification.
        resumed.Schedule(Owner,edition,new(lowered with { Generation=settings },4,DateTimeOffset.UtcNow));
        await resumed.WhenIdleAsync(Owner,start.Id,Digest).WaitAsync(TimeSpan.FromSeconds(8));
        Check.That(store.Rejected==1 && store.Saved?.Revision==3 && Trace(4).Length>0 &&
            Trace(4).All(e => e.Recipient!=AgentNames.Display(AgentRole.Orchestrator)),
            "An uncommitted chapter version was announced to the orchestrator.");
        Console.WriteLine("Passed bounded chapter consultations, plan parity, rollback, recovery and reading isolation.");
    }

    private static void VerifyTrace(AgentExchange[] trace,int dependencies)
    {
        static string Name(AgentRole role) => AgentNames.Display(role);
        var notice = trace.Single(item => item.Sender==Name(AgentRole.Orchestrator));
        var ready = trace.Single(item => item.Recipient==Name(AgentRole.Orchestrator));
        var ranking=trace.SingleOrDefault(item=>item.Recipient==Name(AgentRole.Divergence));
        var coverage=trace.Single(item=>item.Recipient==Name(AgentRole.PersonalEdition));
        var replies = trace.Where(item => item.Kind==AgentExchangeKind.Question && item!=ranking && item!=coverage).ToArray();
        Check.That(notice.Recipient==Name(AgentRole.Continuity) && ready.Sender==Name(AgentRole.Continuity) &&
            notice.Kind==AgentExchangeKind.Notification && ready.Kind==AgentExchangeKind.Notification &&
            notice.Status==AgentExchangeStatus.Delivered && ready.Status==AgentExchangeStatus.Delivered &&
            trace.Length==(dependencies>1 ? 9 : 8) && replies.Length==5 &&
            coverage.Status==AgentExchangeStatus.Answered && coverage.Sender==Name(AgentRole.Director) &&
            coverage.ParentId==replies.Single(q=>q.Recipient==Name(AgentRole.Director)).Id &&
            (dependencies>1 ? ranking is {Status:AgentExchangeStatus.Answered} &&
                ranking.Sender==Name(AgentRole.Director) &&
                ranking.ParentId==replies.Single(q=>q.Recipient==Name(AgentRole.Director)).Id : ranking==null) &&
            replies.All(q => q.ParentId==notice.Id && q.Sender==Name(AgentRole.Continuity) &&
                q.Status==AgentExchangeStatus.Answered) &&
            new[] { AgentRole.Director,AgentRole.Memory,AgentRole.World }
                .All(role => replies.Count(q => q.Recipient==Name(role))==1) &&
            replies.Where(q => q.Recipient==Name(AgentRole.Reviewer)).Select(q => q.Chapter).Order().SequenceEqual([6,7]) &&
            trace.All(item => !new[] { "canal","bend","Ivo","towpath",Owner,Digest }.Any(
                secret => item.Topic.Contains(secret,StringComparison.OrdinalIgnoreCase))),
            "Expected one private question per specialist and one check per affected chapter, without story data.");
    }
}
