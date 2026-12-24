using Numa.Core;

namespace Numa.BookStudio;

internal static partial class AlternativeHistories
{
    private static void CheckBatch(Batch response,ChapterPlan[] group,List<DraftStep> pending,
        bool canInvestigate,int budget, AlternativeHistory path)
    {
        if (response.Steps==null || response.Steps.Count>group.Length)
            throw new InvalidDataException("Use each supplied section at most once.");
        var unspent=pending.Select(s=>s.Chapter).ToHashSet();
        int last=0;
        foreach (var s in response.Steps)
        {
            if (s==null || s.Chapter<=last || group.SingleOrDefault(p=>p.Chapter==s.Chapter) is not {} anchor)
                throw new InvalidDataException("Use supplied section numbers in story order.");
            last=s.Chapter;
            Require(s.Minutes is >=0 and <=1440 && (s.Chapter>path.LaterChapter || (budget-=s.Minutes)>=0),
                "Respect the remaining time on both routes.");
            Require(anchor.Treatment=="preserve" ? s.Title==null && s.Passage==null :
                Short(s.Title,140) && Short(s.Passage,780) && StudioSource.Key(s.Passage!)!=StudioSource.Key(anchor.Passage!),
                "Preserved prose stays unchanged. Supply a new title and passage only for replacements.");
            CheckCommands(s);
            if (s.Investigate!=null)
            {
                Require(canInvestigate,"Only one observation may supply the last ending.");
                canInvestigate=false;
            }
            if (s.Payoff!=null)
                Require(unspent.Remove(s.Payoff.FromChapter),"Use a different earlier decision that is still pending.");
            if (s.Decision!=null) unspent.Add(s.Chapter);
        }
    }

    private static void CheckCommands(DraftStep step)
    {
        var occupied=new HashSet<string>(StringComparer.Ordinal);
        var results=new HashSet<string>(StringComparer.Ordinal);
        Require(step.Forward!=null,"Supply an onward move.");
        foreach (var act in new[]{step.Forward,step.Investigate,step.Decision,step.Payoff?.Followup}.OfType<PreparedTurn>())
        {
            Require(Turn(act) && results.Add(StudioSource.Key(act.Passage)),
                "Use a different short outcome for each complete command.");
            var names=act.Aliases.Append(act.Label).Select(StoryEngine.MatchText).Distinct().ToArray();
            Require(names.All(n=>n.Length>0 && occupied.Add(n)),"Avoid overlapping labels and aliases.");
        }
        if (step.Payoff is {} payoff)
            Require(Short(payoff.Consequence,400) && payoff.Followup!=null && payoff.FromChapter<step.Chapter,
                "A later consequence needs an earlier decision, a short visible change and a response.");
    }

    private static HistoryContinuation Assemble(AlternativeHistory path,IReadOnlyList<ChapterPlan> plan,
        IReadOnlyDictionary<int,AdaptedScene> route,List<DraftStep> steps,FinalDecision ending,int verified,int failed,int limit)
    {
        Require(limit is >EncounterLimit and <=ChapterLimit,"Invalid reconstruction section budget.");
        var selected=SelectedChapters(plan,path.LaterChapter,limit);
        Require(verified>=1 && failed>=0 && verified+failed==(selected.Length+BatchLimit-1)/BatchLimit,
            "Check the number of reviewed chapter groups.");
        var positions=selected.Index().ToDictionary(p=>p.Item.Chapter,p=>p.Index);
        var choices=new Dictionary<int,HistoryChoice>();
        var indexed=new Dictionary<int,DraftStep>();
        var stages=new List<Stage>();
        ChapterPlan? prior=null;
        foreach (var s in steps)
        {
            if (s==null || !positions.TryGetValue(s.Chapter,out var index) ||
                !indexed.TryAdd(s.Chapter,s) || prior?.Chapter>=s.Chapter)
                throw new InvalidDataException("The selected source encounters changed.");
            var current=selected[index];
            Require(Accessible(path,current,prior,route),"Do not cross an unverified journey.");
            CheckCommands(s);
            if (s.Payoff is {} p)
            {
                if (!indexed.TryGetValue(p.FromChapter,out var start) || start.Decision==null ||
                    !choices.TryAdd(p.FromChapter,new(start.Decision,s.Chapter,p.Consequence,p.Followup)))
                    throw new InvalidDataException("This response needs a distinct, reviewed earlier action.");
            }
            if (current.Travel is {} move)
            {
                if (stages.Count==0 || stages[^1].Minutes>1440-move.Minutes)
                    throw new InvalidDataException("The journey exceeds a single turn.");
                stages[^1]=stages[^1] with {Minutes=stages[^1].Minutes+move.Minutes};
            }
            Require(s.Minutes is >=0 and <=1440,"Use a valid local duration.");
            stages.Add(new(index+1,s.Forward,s.Title,s.Passage,s.Investigate,s.Minutes));
            prior=current;
        }
        Require(prior!=null && prior.Chapter>path.LaterChapter,"A long history needs a reviewed conclusion after the turning point.");
        var options=selected.Select(c=>new Opportunity(route[c.Order!.Value],c.Evidence!,c.Treatment,1)).ToArray();
        var continuation=BindContinuation(path,options,new(stages,ending.CarryOn,ending.Closing,ending.Settle,ending.Recall),steps);
        var encounters=continuation.Encounters.Select(e=>e with { Choice=choices.GetValueOrDefault(e.Chapter) }).ToArray();
        var reconstruction=new ReconstructionPlan(PlanVersion,plan,verified,failed) {SectionLimit=limit};
        var stamp=ManuscriptCast.Hash(new { ReconstructionVersion, continuation.Fingerprint, encounters,reconstruction });
        return continuation with { Encounters=encounters, Reconstruction=reconstruction,Fingerprint=stamp };
    }

    private static bool ValidReconstruction(StudioDraft draft,ImportedBook source,AlternativeHistory path,HistoryContinuation trail)
    {
        if (trail.Reconstruction is not { Version: PlanVersion, Chapters: not null } saved ||
            trail.Encounters is not { Count:>0 and <=ChapterLimit } || trail.Closing==null ||
            trail.CarryOn==null || trail.Settle==null || trail.Encounters.Any(e=>e==null)) return false;
        var plan=PlanChapters(draft,source,path);
        if (plan.Count!=saved.Chapters.Count || ManuscriptCast.Hash(plan)!=ManuscriptCast.Hash(saved.Chapters)) return false;
        var byChapter=plan.ToDictionary(c=>c.Chapter);
        var route=draft.Scenes.Where(s=>s.Viewpoint==path.Viewpoint).ToDictionary(s=>s.Order);
        var arrivals=new Dictionary<int,Payoff>();
        var travel=new Dictionary<int,int>();
        foreach (var c in trail.Encounters)
        {
            if (!byChapter.TryGetValue(c.Chapter,out var anchor) || c.Order!=anchor.Order ||
                c.Evidence!=anchor.Evidence || c.Treatment!=anchor.Treatment ||
                c.Treatment=="preserve" && (anchor.Passage!=c.Passage || anchor.Title!=c.Title)) return false;
            if (anchor.Travel is {} journey && !travel.TryAdd(journey.FromOrder,journey.Minutes)) return false;
            if (c.Choice is {} choice && (choice.Decision==null || choice.Followup==null ||
                !arrivals.TryAdd(choice.ConsequenceChapter,new(c.Chapter,choice.Consequence,choice.Followup)))) return false;
        }
        var steps=trail.Encounters.Select(e=>new DraftStep(e.Chapter,e.Forward,e.Minutes-travel.GetValueOrDefault(e.Order),
            e.Treatment=="preserve"?null:e.Title,e.Treatment=="preserve"?null:e.Passage,
            e.Investigate,e.Choice?.Decision,arrivals.GetValueOrDefault(e.Chapter))).ToList();
        if (arrivals.Keys.Except(steps.Select(s=>s.Chapter)).Any()) return false;
        try
        {
            var checkedTrail=Assemble(path,plan,route,steps,new(trail.CarryOn,trail.Closing,trail.Settle,trail.Recall),
                saved.ReviewedBatches,saved.UnverifiedBatches,saved.SectionLimit);
            return checkedTrail.Fingerprint==trail.Fingerprint;
        }
        catch (InvalidDataException) { return false; }
    }
}
