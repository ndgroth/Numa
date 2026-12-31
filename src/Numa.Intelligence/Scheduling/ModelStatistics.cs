namespace Numa.Intelligence;

internal enum DraftOutcome { Unknown, Approved, Rejected, Discarded, Reused }
internal readonly record struct DraftUse(int Reused,int Discarded)
{
    internal bool LowReturn => Reused+Discarded>=8 && Discarded>=4*Reused;
    internal int Limit => LowReturn ? 1 : Reused+Discarded>=8 && Discarded>=2*Reused ? 2 : 4;
}

internal sealed partial class AiExecutor
{
    private readonly Dictionary<Guid,DraftOutcome> outcomes=[];
    private readonly Dictionary<Guid,bool?> assessments=[];
    private readonly Dictionary<Guid,bool> revisions=[];

    // A validated task outcome belongs to one inference receipt, even if a
    // confirmation is delivered twice. Expiry and deletion end that authority.
    internal void Assess(Guid id,bool positive)
    {
        (RequestEstimate Estimate,PredictionEngine Engine) pending;
        lock (gate)
        {
            Prune(clock.GetUtcNow());
            if (!assessments.ContainsKey(id) || !pendingVerdicts.Remove(id,out pending)) return;
            assessments[id]=positive;
            JudgeRoute(pending.Estimate,positive,false);
        }
        Learn(pending.Estimate,pending.Engine,PredictionTask.ModelQuality,positive?1:0);
    }

    internal void Report(Guid id,DraftOutcome result,bool revision=false)
    {
        (RequestEstimate Estimate,PredictionEngine Engine) pending;
        lock (gate)
        {
            if (!outcomes.ContainsKey(id)) return;
            outcomes[id]=result;
            if (result is not (DraftOutcome.Approved or DraftOutcome.Rejected) ||
                !pendingVerdicts.Remove(id,out pending)) return;
            assessments[id]=result==DraftOutcome.Approved;
            revisions[id]=revision;
            JudgeRoute(pending.Estimate,result==DraftOutcome.Approved,revision);
        }
        // A later click or discard is not a second editorial judgement.
        Learn(pending.Estimate,pending.Engine,PredictionTask.ModelQuality,result==DraftOutcome.Approved?1:0);
        Learn(pending.Estimate,pending.Engine,PredictionTask.DraftRevision,revision?1:0);
    }

    internal DraftUse RecentUse(string owner,Guid reading,string digest,string? model)
    {
        var audience=new Audience(owner,reading,digest);
        var label=ReadingWork.LocalLabel(model);
        lock (gate)
        {
            Prune(clock.GetUtcNow());
            // Count a finished preparation only after an exact replay or a
            // discard. An approval alone does not mean the reader used it.
            var sample=history.Reverse().Where(h=>h.Audience==audience &&
                h.Snapshot is {WasPrepared:true,Agent:"Prose writer"} && h.Snapshot.Model==label)
                .Select(h=>outcomes.GetValueOrDefault(h.Snapshot.Id))
                .Where(o=>o is DraftOutcome.Reused or DraftOutcome.Discarded).Take(16).ToArray();
            return new(sample.Count(o=>o==DraftOutcome.Reused),sample.Count(o=>o==DraftOutcome.Discarded));
        }
    }

    internal IReadOnlyList<ModelPerformance> Performance(IReadOnlyList<AiJobSnapshot> snapshot)
    {
        static int? P95(IEnumerable<TimeSpan> values)
        {
            var ordered=values.Select(t=>t.TotalMilliseconds).Order().ToArray();
            return ordered.Length==0 ? null : (int)Math.Clamp(Math.Round(ordered[(int)Math.Ceiling(ordered.Length*.95)-1]),0,int.MaxValue);
        }
        static int? Cost(AiJobSnapshot[] rows)=>rows.Length>0 && rows.All(j=>j.CostCents!=null)
            ? (int)Math.Min(int.MaxValue,rows.Sum(j=>(long)j.CostCents!.Value)) : null;
        static long? Tokens(AiJobSnapshot[] rows)=>rows.Any(j=>j.InputTokens!=null || j.OutputTokens!=null)
            ? rows.Sum(j=>(long)(j.InputTokens ?? 0)+(j.OutputTokens ?? 0)) : null;
        Dictionary<Guid,DraftOutcome> decisions;
        Dictionary<Guid,bool?> evidence;
        Dictionary<Guid,bool> reviewed;
        lock (gate)
        {
            decisions=snapshot.DistinctBy(j=>j.Id).ToDictionary(j=>j.Id,j=>outcomes.GetValueOrDefault(j.Id));
            evidence=decisions.Keys.ToDictionary(id=>id,id=>assessments.GetValueOrDefault(id));
            reviewed=decisions.Keys.Where(revisions.ContainsKey).ToDictionary(id=>id,id=>revisions[id]);
        }
        TaskPerformance Assess(IGrouping<(string Agent,string Task),AiJobSnapshot> jobs)
        {
            var completed=jobs.Where(j=>j.FinishedAt!=null).ToArray();
            var predictions=completed.Where(j=>j.QualityScore!=null && evidence[j.Id]!=null).ToArray();
            var compared=completed.Where(j=>j.ChangedRoute!=null).ToArray();
            var edited=completed.Where(j=>reviewed.ContainsKey(j.Id)).ToArray();
            return new(jobs.Key.Agent,jobs.Key.Task,jobs.Count(),
                completed.Count(j=>j.Status==AiJobStatus.Completed && !j.ProviderFailed),
                completed.Count(j=>j.Status==AiJobStatus.Failed || j.Status==AiJobStatus.Completed && j.ProviderFailed),
                P95(jobs.Where(j=>j.StartedAt!=null).Select(j=>j.StartedAt!.Value-j.QueuedAt)),
                P95(completed.Where(j=>j.StartedAt!=null).Select(j=>j.FinishedAt!.Value-j.StartedAt!.Value)),
                Cost(completed),Tokens(completed),
                completed.Count(j=>evidence[j.Id] ??
                    (decisions[j.Id] is DraftOutcome.Approved or DraftOutcome.Reused or DraftOutcome.Discarded)),
                completed.Count(j=>evidence[j.Id]==false || evidence[j.Id]==null && decisions[j.Id]==DraftOutcome.Rejected),false)
            {
                ComparedRoutes=compared.Length,ChangedRoutes=compared.Count(j=>j.ChangedRoute==true),
                EstimatedAvoidedUsd=compared.Any(j=>j.AvoidedUsd!=null) ? compared.Sum(j=>j.AvoidedUsd) : null,
                EstimatedSavingsCents=compared.Any(j=>j.ReservationReduction!=null)
                    ? (int)Math.Min(int.MaxValue,compared.Sum(j=>(long)(j.ReservationReduction??0))) : null,
                QualityAccuracy=predictions.Length==0 ? null :
                    predictions.Count(j=>(j.QualityScore>=.5)==evidence[j.Id])/(double)predictions.Length,
                Revisions=edited.Length==0 ? null : edited.Count(j=>reviewed[j.Id]),
                LocalConcurrency=completed.Max(j=>j.LocalConcurrency),
                KeepWarmSeconds=completed.Where(j=>j.KeepWarmSeconds!=null).MaxBy(j=>j.FinishedAt)?.KeepWarmSeconds,
                VramPressure=completed.Average(j=>j.VramPressure)
            };
        }
        var result=new List<ModelPerformance>();
        foreach (var group in snapshot.GroupBy(j=>j.Model).Take(12))
        {
            var requests=group.ToArray();
            var timed=requests.Where(j=>j.Status==AiJobStatus.Completed && j.OutputTokens>0 &&
                j.StartedAt<j.FinishedAt).ToArray();
            double elapsed=timed.Sum(j=>(j.FinishedAt!.Value-j.StartedAt!.Value).TotalSeconds);
            var verdicts=requests.Select(j=>decisions[j.Id]).ToArray();
            var finished=requests.Where(j=>j.FinishedAt!=null).ToArray();
            result.Add(new(group.Key,requests.Length,requests.Count(j=>j.Status==AiJobStatus.Completed && !j.ProviderFailed),
                requests.Count(j=>j.Status==AiJobStatus.Cancelled),requests.Count(j=>j.Status==AiJobStatus.Failed ||
                    j.Status==AiJobStatus.Completed && j.ProviderFailed),
                P95(requests.Where(j=>j.StartedAt!=null).Select(j=>j.StartedAt!.Value-j.QueuedAt)),
                P95(finished.Where(j=>j.StartedAt!=null).Select(j=>j.FinishedAt!.Value-j.StartedAt!.Value)),
                elapsed>0 ? timed.Sum(j=>(long)j.OutputTokens!.Value)/elapsed : null,
                Tokens(finished),Cost(finished),
                verdicts.Count(v=>v is DraftOutcome.Approved or DraftOutcome.Reused),verdicts.Count(v=>v==DraftOutcome.Rejected),
                verdicts.Count(v=>v==DraftOutcome.Discarded))
                { Tasks=requests.GroupBy(j=>(j.Agent,j.Task)).Take(12).Select(Assess).ToArray() });
        }
        // Only compare like-for-like work observed in this reading. A fast
        // response must never outweigh missing quality or charge information.
        var winners=result.SelectMany(model=>model.Tasks.Select(task=>(model.Model,Task:task)))
            .Where(item=>item.Task is { RunP95Ms:not null, CostCents:not null } t && t.Approved+t.Rejected>=4)
            .GroupBy(item=>(item.Task.Agent,item.Task.Task)).Where(g=>g.Count()>1)
            .ToDictionary(g=>g.Key,g=>g.OrderByDescending(item=>item.Task.Approved/
                    (double)(item.Task.Approved+item.Task.Rejected))
                .ThenBy(item=>item.Task.Failed/(double)Math.Max(1,item.Task.Completed+item.Task.Failed))
                .ThenBy(item=>item.Task.CostCents/(double)Math.Max(1,item.Task.Completed))
                .ThenBy(item=>item.Task.RunP95Ms).First().Model);
        return result.Select(model=>model with
        {
            Tasks=model.Tasks.Select(t=>t with
                {Recommended=winners.GetValueOrDefault((t.Agent,t.Task))==model.Model}).ToArray()
        }).ToArray();
    }
}
