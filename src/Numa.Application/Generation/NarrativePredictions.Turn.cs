using Numa.Core;

namespace Numa.Web.Services;

internal static partial class NarrativePredictions
{
    // A turn holds its own projections until the guarded save. No owner, character,
    // scene, thread key or passage accompanies the numeric training samples.
    internal sealed class PendingTurn(Action<SavedRun> finish)
    {
        private Action<SavedRun>? pending=finish;
        internal void AfterCommit(SavedRun saved) => Interlocked.Exchange(ref pending,null)?.Invoke(saved);
    }

    internal static PendingTurn? BeforeTurn(PublishedBook book,SavedRun save,PredictionEngine engine,
        string[]? displayed=null)
    {
        var state=save.State;
        var edition=book.Book;
        if (state.BookId!=edition.Id || state.Edition!=edition.Edition || save.EditionDigest!=book.Digest ||
            state.Revision!=state.Turns.Count || save.Moments.Count!=state.Revision+1 ||
            state.Branch!=null || ReadingWorld.Position(state)>=0 ||
            save.Moments[^1] is not { Detour:null,ReadThrough:null } current || current.SceneId!=state.SceneId ||
            edition.FindScene(state.SceneId) is not { Ending:false,Interventions.Count:0 } scene ||
            scene.ViewpointId=="source-narrator" || PovChoices.IsPicker(edition,scene) ||
            !AuthorialIntegrity.CanRewrite(edition,scene)) return null;

        var people=CharacterOutlook(edition,scene,state,engine);
        var threads=ThreadOutlook(edition,scene,state,engine,current,displayed);
        if (people==null && threads.Length==0) return null;
        return new(saved=>
        {
            if (saved.State.Id!=state.Id || saved.State.Revision!=state.Revision+1 ||
                ReadingIntelligence.Delivered(book,saved) is not { } step || step.Origin.Id!=scene.Id ||
                step.Before.Minute!=current.Minute || step.After.ReadThrough!=null ||
                step.Turn.Audit is { } audit && audit.Actor!=scene.ViewpointId ||
                edition.ProfileIdentities.At(scene.ViewpointId,null,scene.Chapter)!=
                    edition.ProfileIdentities.At(scene.ViewpointId,null,step.Destination.Chapter) ||
                !ReadingContext.IsDecision(edition,scene,step.Before,step.After,step.Turn)) return;
            people?.Invoke(saved.State,step);
            if (threads.Length==0) return;
            var later=NarrativeThreads.Snapshot(edition,step.Destination,saved.State);
            foreach (var t in threads) t.Complete(later,step);
        });
    }

    private static bool Motivated(SocialChange change) =>
        change.Strategy!=null || change.Promise!=null || change.Interpretations is {Count:>0} ||
        change.ProfileReaction is {Objective:not null} or {Strategy:not null};

    private static Action<Reading,RecordedTurn>? CharacterOutlook(BookEdition book,Scene scene,Reading state,
        PredictionEngine engine)
    {
        if (scene.People.Count==0 || !CreativePermission.Profiles(book,scene) ||
            !engine.Enabled(PredictionTask.CharacterMotivation) && !engine.Enabled(PredictionTask.EmotionalResponse) &&
            !engine.Enabled(PredictionTask.RelationshipChange)) return null;
        var actor=scene.ViewpointId;
        var cast=scene.At(state).People.Where(p=>!p.Masked && !AuthorialIntegrity.CharacterProtected(book,p.Id))
            .Take(16).Select(p=>p.Id).ToHashSet(StringComparer.Ordinal);
        if (cast.Count==0) return null;
        // A counterpart, rather than the speaker, owns an authored emotional
        // receipt. Only count its presence in this exchange, never its content.
        bool Pair(string a,string b,string site)
        {
            var other=a==actor ? b : b==actor ? a : null;
            return other!=null && cast.Contains(other) && SameScope(book,scene,site,other);
        }
        bool Relevant(SocialChange change) =>
            Pair(change.ActorId,change.SubjectId,change.SceneId);
        bool Emotional(CharacterMemory m) => m.Kind=="emotional-encounter" && m.Emotion!=null &&
            !m.Confidential && !m.ReportedSpeech && Pair(m.CharacterId,m.SubjectId,m.SceneId);
        var contacts=state.SocialHistory.TakeLast(96).Where(c=>c.Revision<=state.Revision &&
            c.Revision>state.Revision-24 && c.Minute<=state.Minute && Relevant(c)).ToArray();
        var feelings=state.CharacterMemories.TakeLast(96).Count(m=>m.Revision<=state.Revision &&
            m.Revision>state.Revision-24 && Emotional(m));
        var prior=contacts.Where(c=>c.Attitude!=null).GroupBy(c=>(c.ActorId,c.SubjectId))
            .ToDictionary(g=>g.Key,g=>g.Last().Attitude!);
        float[] features=[Scale(cast.Count,16),Scale(contacts.Length,24),Scale(contacts.Count(Motivated),8),
            Scale(feelings,8),Scale(prior.Count,8),Scale(contacts.Count(c=>c.Exchange!=null),8)];
        Forecast? Next(PredictionTask task,int count) => engine.Enabled(task)
            ? new(engine,task,features,Math.Min(1,count/24d)) : null;
        var motivation=Next(PredictionTask.CharacterMotivation,contacts.Count(Motivated));
        var emotion=Next(PredictionTask.EmotionalResponse,feelings);
        var relationship=Next(PredictionTask.RelationshipChange,contacts.Count(c=>c.Attitude!=null));
        return (after,step)=>
        {
            if (cast.Any(other=>!SameScope(book,scene,step.Destination.Id,other))) return;
            var changes=after.SocialHistory.TakeLast(96).Where(c=>c.Revision==after.Revision &&
                c.Minute<=after.Minute && Relevant(c)).ToArray();
            motivation?.Complete(changes.Any(Motivated));
            emotion?.Complete(after.CharacterMemories.TakeLast(96).Any(m=>m.Revision==after.Revision && Emotional(m)));
            relationship?.Complete(changes.Any(c=>c.Attitude is {} value &&
                    value!=(prior.GetValueOrDefault((c.ActorId,c.SubjectId)) ?? new SocialAttitude())) ||
                step.Turn.Audit?.Changes.Any(change=>change.Kind=="fact" && change.KnownTo.Contains(actor) &&
                    book.FactsById.GetValueOrDefault(change.Subject)?.Relationship is {} pair &&
                    pair.From==actor && cast.Contains(pair.To))==true);
        };
    }

    private sealed record ThreadForecast(NarrativeThread Thread,Forecast? Importance,Forecast? Interest,
        string[] Shown,string[] Related)
    {
        internal void Complete(IReadOnlyList<NarrativeThread> later,RecordedTurn step)
        {
            // Introductory turn and public kind alone can collide. Abstain on
            // ambiguous or missing matches, including an evicted projection.
            if (later.Where(t=>t.IntroducedAt==Thread.IntroducedAt && t.Kind==Thread.Kind &&
                t.Label==Thread.Label).ToArray() is [var visible])
                Importance?.Complete(visible.LastChangedAt==step.Number && visible.Developments>Thread.Developments);
            if (!step.Typed && step.Turn.Offered is {Count:>1} menu && Shown.All(menu.Contains) &&
                Shown.Contains(step.Turn.ActionId)) Interest?.Complete(Related.Contains(step.Turn.ActionId));
        }
    }

    private static ThreadForecast[] ThreadOutlook(BookEdition edition,Scene scene,Reading state,
        PredictionEngine engine,Moment current,string[]? displayed)
    {
        var importance=engine.Enabled(PredictionTask.ThreadImportance);
        var interest=engine.Enabled(PredictionTask.ThreadInterest) && displayed is {Length:>=2 and <=4};
        if (!importance && !interest || state.Progress.Count==0 && state.ExperienceHistory.Count==0 &&
            state.SocialHistory.Count==0) return [];
        var shown=interest && current.Menu is {Count:>=2 and <=4} menu
            ? menu.Where(m=>displayed!.Contains(m.Id)).ToArray() : [];
        if (shown.Length!=displayed?.Length || shown.DistinctBy(m=>m.Id).Count()!=shown.Length) shown=[];
        var open=NarrativeThreads.Snapshot(edition,scene,state).Where(t=>t.Open && !t.Missed && t.Kind!="intention")
            .GroupBy(t=>(t.Kind,t.IntroducedAt,t.Label)).Where(g=>g.Count()==1).Select(g=>g.Single()).Take(4);
        var results=new List<ThreadForecast>();
        foreach (var thread in open)
        {
            var terms=ContinuityHistory.Words(thread.Label).Concat(ContinuityHistory.Words(thread.Development??""))
                .ToHashSet(StringComparer.Ordinal);
            var related=shown.Where(m=>ContinuityHistory.Words(m.Label).Any(terms.Contains)).Select(m=>m.Id).ToArray();
            var features=ThreadInputs(thread,state.Revision,related.Length,shown.Length);
            // Choice alignment is only a behavioural proxy. No forced or typed
            // choice, hidden option or private intention can provide this label.
            var progress=importance ? new Forecast(engine,PredictionTask.ThreadImportance,features,
                thread.State==NarrativeThreadState.Dormant ? 0 : .25) : null;
            var selected=related.Length>0 && related.Length<shown.Length
                ? new Forecast(engine,PredictionTask.ThreadInterest,features,features[^1]) : null;
            if (progress!=null || selected!=null)
                results.Add(new(thread,progress,selected,shown.Select(m=>m.Id).ToArray(),related));
        }
        return results.ToArray();
    }
}
