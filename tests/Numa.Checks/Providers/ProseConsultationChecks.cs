using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Intelligence;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ProseConsultationChecks
{
    private const string Owner = "prose-team";
    private const string Visible = "Nell draws her satchel closer.";
    private const string Remembered = "Lift the latch gently.";
    private const string Private = "The parcel contains a private letter.";
    private const string Draft = "The latch rose under my thumb.";
    private const string Revised = "Under my thumb, the latch rose.";

    private enum Review { Approve, Revise, Veto }

    private sealed class Writer(Review review, bool local = false) : IStoryProvider
    {
        public bool Enabled => true;
        public bool UsesLocalWriting => local;
        public string? LocalWritingModel => local ? "fixture" : null;
        public List<(StoryTask Task, string Instruction, JsonElement Input)> Calls { get; } = [];

        public Task<JsonElement?> AskAsync(StoryTask task, string instruction, object input, int maxTokens,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Calls.Add((task,instruction,JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web)));
            if (task == StoryTask.Prose)
                return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(
                    new { passage = Calls.Count == 1 ? Draft : Revised }));
            var answer = WritingQualityChecks.Literary;
            if (review == Review.Veto) answer = answer.Replace("\"disclosure\":true","\"disclosure\":false");
            else if (review == Review.Revise && Calls.Count == 2)
                answer = answer.Replace("\"emotion\":true","\"emotion\":false");
            return Task.FromResult<JsonElement?>(JsonSerializer.Deserialize<JsonElement>(answer));
        }
    }

    internal static async Task RunAsync()
    {
        var book = WritingQualityChecks.Edition(12);
        var scene = book.Scene("pier");
        scene.People.Add(new() { Id="nell", Name="Nell", LaterBehavior=Visible });
        var state = book.StartReading(null) with
        {
            CharacterMemories =
            [
                new(scene.ViewpointId,"nell","heard-from",Remembered,scene.Id,0,"Nell"),
                new("nell",scene.ViewpointId,"heard-from",Private,scene.Id,0,"Jo")
            ],
            CharacterBeliefs = [new("nell",scene.ViewpointId,"guard-belongings",1)]
        };
        var save = PreviewNavigation.Open(book,state);
        var action = scene.Actions.Single();
        var next = StoryEngine.Apply(book.Book,state,action.Id);
        var job = new ReadingJob(Owner,state.Id,17,book.Digest,Guid.NewGuid());
        var executor = new AiExecutor();
        var model = new Writer(Review.Revise);
        using (new ReadingWork(job,executor:executor))
        {
            var result = await ReaderActions.RenderAsync(book,save,action,next,null,() => new(model),fullyDynamic:true);
            Check.That(result.Source == "ai" && result.Text.StartsWith(Revised,StringComparison.Ordinal) &&
                state.Revision == 0 && next.Turns.Single().Passage == action.Passage,
                "The peer revision did not replace the draft or changed the resolved action.");
        }
        Check.That(model.Calls.Select(c => c.Task).SequenceEqual(
            [StoryTask.Prose,StoryTask.Reasoning,StoryTask.Prose,StoryTask.Reasoning]) &&
            model.Calls[2].Instruction.Contains("feeling") && !model.Calls[2].Instruction.Contains(Draft) &&
            model.Calls[0].Input.GetProperty("context").EnumerateArray().Any(line => line.GetString() == Visible) &&
            model.Calls[0].Input.GetProperty("memories").GetRawText().Contains(Remembered),
            "The writer lost observable social or memory evidence, used a rejected draft or exceeded its allowance.");
        var frozen = model.Calls[0].Input.GetRawText();
        foreach (var call in model.Calls)
        {
            var evidence = call.Task == StoryTask.Prose ? call.Input : call.Input.GetProperty("resolution");
            Check.That(evidence.GetRawText() == frozen && !call.Input.GetRawText().Contains(Private) &&
                !call.Input.GetRawText().Contains(book.Scene("channel").Passage),
                "A specialist saw a future scene, an unearned memory or different evidence on revision.");
        }
        CheckTrace(executor,job);

        var veto = new Writer(Review.Veto);
        var second = new AiExecutor();
        using (new ReadingWork(job with { Operation=Guid.NewGuid() },executor:second))
        {
            var result = await ReaderActions.RenderAsync(book,save,action,next,null,() => new(veto),fullyDynamic:true);
            Check.That(result.Source == "authored" && result.Text.StartsWith(action.Passage,StringComparison.Ordinal) &&
                veto.Calls.Count == 2 && !second.Activity.Snapshot(Owner,state.Id,book.Digest).Any(
                    x => x.Sender == AgentNames.Display(AgentRole.Reviewer)),
                "A disclosure veto must use the authored outcome without requesting a revision.");
        }
        using (new ReadingWork(job with { ReadingId=Guid.NewGuid() },executor:second))
        {
            var result = await ReaderActions.RenderAsync(book,save,action,next,null,() => new(veto),fullyDynamic:true);
            Check.That(result.Source == "authored" && veto.Calls.Count == 2,
                "The writer consulted peers for a different reading.");
        }

        using var stop = new CancellationTokenSource();
        using (new ReadingWork(job with { Operation=Guid.NewGuid() },executor:second))
        {
            var result = await ReaderActions.RenderAsync(book,save,action,next,null,
                () => new StoryWriter(veto).ForPreparation(new PreparedNarration(),stop.Token),fullyDynamic:true);
            Check.That(result.Source == "authored" && veto.Calls.Count == 2,
                "A prospective action initiated a hosted draft.");
        }
        var prepared = new PreparedNarration();
        var local = new Writer(Review.Approve,local:true);
        var writer = new StoryWriter(local);
        foreach (var token in new[] { stop.Token, CancellationToken.None })
        {
            using var work = new ReadingWork(job with { Operation=Guid.NewGuid() },executor:second);
            var result = await ReaderActions.RenderAsync(book,save,action,next,null,
                () => writer.ForPreparation(prepared,token),fullyDynamic:true);
            Check.That(prepared.Requested && result.Source == "ai" && local.Calls.Count == 2,
                "Rechecking prepared evidence sent another draft or verdict request.");
        }

        var plain = WritingQualityChecks.Edition(12);
        var opening = plain.StartReading(null);
        using var fresh = new ReadingWork(job with { ReadingId=opening.Id, Operation=Guid.NewGuid() },executor:second);
        var plainWriter = new StoryWriter(new Writer(Review.Approve));
        var text = await plainWriter.NarrateAsync(plain,opening,plain.Scene("pier").Actions.Single(),null,"");
        var trace = second.Activity.Snapshot(Owner,opening.Id,plain.Digest);
        Check.That(text == Draft && trace.Count > 0 && !trace.Any(x =>
            x.Recipient == AgentNames.Display(AgentRole.Memory) || x.Recipient == AgentNames.Display(AgentRole.Social)),
            "The writer requested nonexistent memories or social evidence for a solitary opening.");
    }

    private static void CheckTrace(AiExecutor executor, ReadingJob job)
    {
        var trace = executor.Activity.Snapshot(job.Owner,job.ReadingId,job.EditionDigest);
        AgentExchange[] From(AgentRole sender,AgentRole recipient) => trace.Where(x =>
            x.Sender == AgentNames.Display(sender) && x.Recipient == AgentNames.Display(recipient)).ToArray();
        var root = From(AgentRole.Orchestrator,AgentRole.Prose).Single();
        var cast = From(AgentRole.Prose,AgentRole.Characters).Single();
        var checks = From(AgentRole.Prose,AgentRole.Continuity);
        var reviews = From(AgentRole.Prose,AgentRole.Reviewer);
        var revision = From(AgentRole.Reviewer,AgentRole.Prose).Single();
        Check.That(root.ParentId == null && cast.ParentId == root.Id &&
            From(AgentRole.Characters,AgentRole.Social).Single().ParentId == cast.Id &&
            From(AgentRole.Prose,AgentRole.Memory).Single().ParentId == root.Id &&
            From(AgentRole.Prose,AgentRole.Director).Single().ParentId == root.Id &&
            checks.Length == 2 && checks.Any(x => x.Id == From(AgentRole.Continuity,AgentRole.World).Single().ParentId) &&
            reviews.Length == 2 && reviews.Any(x => x.Id == revision.ParentId) &&
            trace.All(x => x.Status == AgentExchangeStatus.Answered && x.Revision == job.Revision),
            "A nested consultation or reviewer-to-writer revision lacked a completed parent exchange.");
        var jobs = executor.Snapshot(job.Owner,job.ReadingId,job.EditionDigest);
        Check.That(jobs.Count == 4 && jobs.All(j => trace.Any(x => x.Id == j.ExchangeId && x.Recipient == j.Agent)) &&
            executor.Activity.Snapshot("someone-else",job.ReadingId,job.EditionDigest).Count == 0 &&
            !JsonSerializer.Serialize(trace).Contains("latch",StringComparison.OrdinalIgnoreCase),
            "A peer used an extra model call, exposed evidence or lost its exchange identity.");
    }
}
