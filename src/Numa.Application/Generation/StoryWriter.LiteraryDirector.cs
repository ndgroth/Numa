using System.Text;
using System.Text.Json;
using Numa.Core;

namespace Numa.Web.Services;

public sealed partial class StoryWriter
{
    private DirectionReceipt? Direction { get; init; }

    internal StoryWriter ForReading(PublishedBook book,SavedRun save)
    {
        if (save.Generation is not {LiteraryDirector:true,Mode:GenerationMode.FullyDynamic,Model:not null} settings ||
            !settings.Valid() || save.Moments[^1].Detour!=null ||
            ReaderIntentions.Freedom(save.State)==NarrativeFreedom.Faithful) return this;
        var scene=book.Scene(save.State.SceneId);
        if (scene.Direction!=null || scene.Interventions.Count!=0 || KeepAuthored(scene)) return this;
        // An editorial direction has a short life and cannot migrate to another viewpoint.
        for (int i=save.Moments.Count-1, age=0; i>=0 && age<4; i--,age++)
        {
            var m=save.Moments[i];
            if (m.ViewpointId!=scene.ViewpointId || m.Detour!=null ||
                book.Book.FindScene(m.SceneId)?.HistoryScope!=scene.HistoryScope) break;
            if (m.Direction is not {Version:1} cue) continue;
            if (cue.Actor!=scene.ViewpointId || cue.Scene!=m.SceneId || cue.Revision!=save.State.Revision-age ||
                cue.Model!=settings.Model || !LiteraryDirector.Paces.Contains(cue.Pace) ||
                !LiteraryDirector.Focuses.Contains(cue.Focus)) return this;
            var urgent=NarrativeRhythm.For(book.Book,scene,save.State).Pace=="urgent";
            return new StoryWriter(provider,progress,diagnostics,memoryRanker)
                {Direction=urgent ? cue with {Pace="urgent",Focus="action"} : cue};
        }
        return this;
    }

    internal Task<JsonElement?> AgentAsync(StoryTask task,string instruction,object input,int tokens)
    {
        var payload=JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
        if (Preparation!=null || !Enabled || Encoding.UTF8.GetByteCount(instruction)+
            Encoding.UTF8.GetByteCount(payload.GetRawText())>15500) return Task.FromResult<JsonElement?>(null);
        return AskWritingAsync(task,instruction,payload,tokens);
    }

    private static string VoiceFor(PublishedBook book,SavedRun save,Scene scene) =>
        Phrasing(ProfileTimeline.NarrativeCadence(book.Book,scene,save.State))+
        ViewpointPhrasing(ProfileTimeline.WritingView(book.Book,scene,save.State));

    private sealed record Opportunity(DirectorOpportunity Public,int Offset,int? EarlierTurn,int[]? SupportingTurns);

    private static async ValueTask<Opportunity[]> OpportunitiesAsync(PublishedBook book,SavedRun save,Scene scene,
        string[] threads,AgentContext director)
    {
        if (PassageRepairs.EditableRange(book,save) is not { } editable ||
            save.Moments[^1].Connections is { Count:>0 }) return [];
        var prior=save.Moments.SkipLast(1).TakeLast(64).Select(m=>m.Direction)
            .OfType<DirectionReceipt>().Where(c=>c.Actor==scene.ViewpointId).ToArray();
        if (prior.Any(c=>c.Technique!="none" && save.State.Revision-c.Revision<6)) return [];

        var candidates=new List<Opportunity>();
        var subjects=ContinuityHistory.Words(scene.ViewpointName ?? "").ToHashSet(StringComparer.Ordinal);
        // Only a distinctive recurrence in a visible, editable line can earn a
        // callback. Neither skipped options nor the text of future scenes qualify.
        var sentences=ReasoningQuestions.Sentences(scene.Passage).Take(256)
            .Select(s=>(s.Start,s.Words,Terms:ContinuityHistory.Words(s.Words).Except(subjects).ToHashSet(StringComparer.Ordinal)))
            .Where(s=>s.Terms.Count>=1).ToArray();
        if (sentences.Length==0) return [];
        void Offer(string technique,string evidence,int? earlier,NarrativeProposal? proof=null)
        {
            if (candidates.Count==6 || evidence.Length is <8 or >480) return;
            var words=ContinuityHistory.Words(evidence).Distinct().ToArray();
            var hit=sentences.Select(s=>(s.Start,s.Words,Score:words.Count(s.Terms.Contains)+
                    (proof?.Anchors.Contains(s.Start)==true ? 100 : 0)))
                .Where(s=>s.Score>=2).OrderByDescending(s=>s.Score)
                .FirstOrDefault(s=>s.Words!=evidence && !candidates.Any(c=>c.Offset==s.Start) &&
                    editable(s.Start,s.Words.Length));
            if (hit.Words!=null)
                candidates.Add(new(new(candidates.Count+1,technique,hit.Words,evidence),hit.Start,earlier,proof?.SupportingTurns));
        }
        foreach (var thread in threads.Take(2)) Offer("anticipation",thread,null);
        foreach (var item in await director.AskAsync(new NarrativeOpportunities.Find()))
            Offer(item.Technique,item.Evidence,item.EarlierTurn,item);
        return candidates.ToArray();
    }

    private async Task<SavedRun> DirectAsync(PublishedBook book,SavedRun save,RecordedTurn step,AgentContext director)
    {
        if (Preparation!=null || !Enabled || save.Generation is not {LiteraryDirector:true,Model:not null} settings ||
            step.After.Direction!=null || step.After.Repair!=null || step.Destination.Direction!=null ||
            step.Destination.ViewpointName is not {Length:>0 and <=120} name ||
            !PassageRepairs.Eligible(book,save) || step.Number<2) return save;

        var scene=step.Destination;
        var last=save.Moments.SkipLast(1).TakeLast(8).LastOrDefault(m=>
            m.Direction!=null && m.ViewpointId==scene.ViewpointId)?.Direction;
        if (last!=null && step.Number-last.Revision<3) return save;
        var threads=await director.AskAsync(new VisibleThreads());
        var signals=LiteraryDirector.Measure(book.Book,scene,save.State,threads.Length);
        var quality=await director.AskAsync(new ReadingQuality.EvaluatePassages());
        var trajectory=NarrativeAssessment.Assess(book,save,quality);
        if (trajectory.Preserve) return save;
        var inScope=NarrativePredictions.SameHistory(book.Book,scene,save.State);
        if (inScope && threads.Length>2 && ReadingWork.Current is {} work)
            threads=NarrativePredictions.PrioritizeThreads(threads,NarrativeThreads.Snapshot(book.Book,scene,save.State),
                save.State.Revision,work.Predictions);
        var opportunities=quality.Any(q=>q.Name=="Frequent callbacks") ? [] :
            await OpportunitiesAsync(book,save,scene,threads,director);
        if (step.Origin.Chapter==scene.Chapter && opportunities.Length==0 && !signals.AfterPressure &&
            (signals.RecentTurns<5 || last!=null && step.Number-last.Revision<6)) return save;

        progress?.Invoke(ReadingStage.Directing);
        var pace=inScope ? NarrativePredictions.Pace(signals) : null;
        var timings=opportunities.Select(o=>inScope && o.EarlierTurn is int earlier
            ? NarrativePredictions.Callback(signals,step.Number-earlier,o.SupportingTurns?.Length??1,o.Public)
            : null).ToArray();
        var order=NarrativePredictions.CallbackOrder(timings);
        // The provider sees consecutive local slots only. Keep the original
        // anchors, reviewed source turns and features bound to those slots.
        var presented=order.Select((index,i)=>opportunities[index].Public with {Number=i+1}).ToArray();
        var guidance=inScope ? trajectory.Forecast.Advice(trajectory.Advice,pace) : trajectory.Advice;
        var note=await LiteraryDirector.DecideAsync(AgentAsync,name,signals,
            presented,await director.AskAsync(new CharacterVoice())+
                ReadingQuality.Guidance(quality)+(signals.Pace=="urgent" ? "" : "\n"+guidance));
        if (note==null) return save;
        pace?.Complete(note.Pace is "linger" or "aftermath");
        var receipt=new DirectionReceipt(1,step.Number,scene.Id,scene.ViewpointId,settings.Model,
            note.Pace,note.Focus,"none",null);
        if (note.Opportunity>0)
        {
            var selected=opportunities[order[note.Opportunity-1]];
            var cue=presented[note.Opportunity-1];
            var text=note.Sentence;
            var echo=ContinuityHistory.Words(text).ToHashSet(StringComparer.Ordinal);
            if (text.Length>=12 && ReadingIntelligence.Plain(text) && !scene.Passage.Contains(text,StringComparison.Ordinal) &&
                ContinuityHistory.Words(cue.Anchor).Any(echo.Contains) &&
                ContinuityHistory.Words(cue.Evidence).Any(echo.Contains) &&
                LiteraryReview.CopyReason(text,cue.Evidence)==null &&
                CharacterConsistency.Prose(text,cue.Anchor)==null &&
                PassageRepairs.Apply(book,save,[new(selected.Offset,cue.Anchor.Length,cue.Anchor+" "+text)]) is { } updated &&
                await director.AskAsync(new CheckBeat(cue,text)))
            {
                save=updated;
                receipt=receipt with {Technique=cue.Technique,EarlierTurn=selected.EarlierTurn,
                    SupportingTurns=selected.SupportingTurns};
            }
        }
        if (note.Opportunity==0 || receipt.Technique!="none")
            for (int i=0;i<timings.Length;i++)
                timings[i]?.Complete(note.Opportunity>0 && order[note.Opportunity-1]==i);
        return save with {Moments=[..save.Moments.SkipLast(1),save.Moments[^1] with {Direction=receipt}]};
    }
}
