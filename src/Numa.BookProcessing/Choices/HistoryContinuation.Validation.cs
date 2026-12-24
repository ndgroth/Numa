using Numa.Core;

namespace Numa.BookStudio;

internal static partial class AlternativeHistories
{
    private static void Require(bool valid,string message)
    {
        if (!valid) throw new InvalidDataException(message);
    }

    private static bool Short(string? text,int max) => StudioSource.Short(text,max) &&
        text!.Any(char.IsLetterOrDigit) && !text!.Any(char.IsControl);
    private static bool Turn(PreparedTurn? a) => PreparedExploration.Usable(a) && Short(a!.Label,150) &&
        a.Aliases.All(s=>Short(s,150)) && Short(a.Passage,400);
    private static bool End(CitedEnding? end) => end!=null && Short(end.Label,150) && Short(end.Title,140) &&
        Short(end.Outcome,400) && Short(end.Passage,800);
    private static IEnumerable<string> Words(PreparedTurn turn) => turn.Aliases.Append(turn.Label).Append(turn.Passage);

    private static HistoryContinuation BindContinuation(AlternativeHistory path,Opportunity[] options,Outline trail,
        IReadOnlyList<DraftStep>? reconstruction=null)
    {
        bool longRoute=reconstruction!=null;
        if (trail.Stages is not { Count: >=1 } || trail.Stages.Count>(longRoute ? ChapterLimit : EncounterLimit))
            throw new InvalidDataException("Choose a bounded sequence of supported encounters.");
        var stages = new List<HistoryEncounter>();
        int last=0;
        var excluded = options.Where(o=>o.Treatment=="replace").Select(o=>o.Evidence.Quote).Append(path.Later.Quote)
            .Select(StudioSource.Key).Where(q=>q.Length>=15).ToArray();
        var quotes = options.Select(o=>(o.Episode.Chapter,Text:StudioSource.Key(o.Evidence.Quote)))
            .Where(q=>q.Text.Length>=15).ToArray();
        void CheckText(IEnumerable<string> wording,int through)
        {
            var later = quotes.Where(o=>o.Chapter>through).Select(o=>o.Text);
            var forbidden = excluded.Concat(later).ToArray();
            foreach (var text in wording)
            {
                var normalized = StudioSource.Key(text);
                Require(!forbidden.Any(q=>normalized.Contains(q,StringComparison.Ordinal)),
                    "Keep prevented events and later observations out of the new text.");
            }
        }
        if (reconstruction!=null)
        {
            foreach (var proposed in reconstruction)
            {
                if (proposed.Decision is {} decision) CheckText(Words(decision),proposed.Chapter);
                if (proposed.Payoff is {} payoff) CheckText(Words(payoff.Followup).Append(payoff.Consequence),proposed.Chapter);
            }
        }
        foreach (var step in trail.Stages)
        {
            if (step==null || step.Position<=last || step.Position>options.Length || !Turn(step.Forward) ||
                step.Minutes is <0 or >1440)
                throw new InvalidDataException("Use each numbered opportunity at most once in order, with a complete forward action.");
            last=step.Position;
            var option = options[step.Position-1];
            var episode = option.Episode;
            var keep = option.Treatment=="preserve";
            Require(keep ? step.Title==null && step.Passage==null : Short(step.Title,140) && Short(step.Passage,780),
                "Preserved encounters use the original words. Replacements need a new title and passage.");
            var title = keep ? episode.Title : step.Title!;
            var passage = keep ? episode.Passage : step.Passage!;
            Require(keep || StudioSource.Key(passage)!=StudioSource.Key(episode.Passage),
                "A replacement cannot repeat an invalidated scene.");
            CheckText(Words(step.Forward).Append(title).Append(passage),episode.Chapter);
            if (step.Investigate is {} act)
            {
                Require(Turn(act) && new PreparedExploration(act,step.Forward).IsValid &&
                    StudioSource.Key(act.Passage)!=StudioSource.Key(step.Forward.Passage),
                    "The investigation needs a distinct command and result.");
                CheckText(Words(act),episode.Chapter);
            }
            stages.Add(new(episode.Chapter,episode.Order,option.Evidence,option.Treatment,title,passage,
                step.Forward,step.Investigate,step.Minutes));
        }
        var investigations=stages.Count(e=>e.Investigate!=null);
        var laterStages=stages.Where(e=>e.Chapter>path.LaterChapter).ToArray();
        var story=path.Story;
        Require(stages.Where(e=>e.Chapter<path.LaterChapter).Sum(e=>e.Minutes)<=Math.Min(story.PursueMinutes,story.RelentMinutes)
            && (longRoute || laterStages.Sum(e=>e.Minutes)<=1440),"The new scenes must respect the time available on both paths.");
        if (laterStages.Length==0)
            Require(investigations==0 && trail.CarryOn==null && trail.Settle==null && trail.Recall==null && trail.Closing==null,
                "Only a route continuing past the original consequence can add a final choice.");
        else
        {
            Require(Turn(trail.CarryOn) && Short(trail.Closing,780) && End(trail.Settle) &&
                investigations<=1 && (investigations==1 ? End(trail.Recall) : trail.Recall==null),
                "A continued route needs a closing passage and ending. A single investigation also earns a distinct ending.");
            var original = new[]{story.Close.Label,story.Fulfil.Label,story.Combine.Label}.Select(StoryEngine.MatchText)
                .ToHashSet(StringComparer.Ordinal);
            Require(!trail.CarryOn!.Aliases.Append(trail.CarryOn.Label).Any(s=>original.Contains(StoryEngine.MatchText(s))),
                "Use a continuation command distinct from all existing closing options.");
            CheckText(Words(trail.CarryOn),path.LaterChapter);
            CheckText([trail.Closing!,trail.Settle!.Label,trail.Settle.Outcome,trail.Settle.Passage,trail.Settle.Title],int.MaxValue);
            if (trail.Recall is {} recall)
            {
                Require(StoryEngine.MatchText(recall.Label)!=StoryEngine.MatchText(trail.Settle.Label) &&
                    StudioSource.Key(recall.Passage)!=StudioSource.Key(trail.Settle.Passage) &&
                    StudioSource.Key(recall.Outcome)!=StudioSource.Key(trail.Settle.Outcome),
                    "The earned and unearned conclusions must differ.");
                CheckText([recall.Label,recall.Outcome,recall.Passage,recall.Title],int.MaxValue);
            }
            var endings = new[]{story.Close,story.Fulfil,story.Combine,trail.Settle,trail.Recall}.OfType<CitedEnding>();
            Require(endings.DistinctBy(e=>StudioSource.Key(e.Passage)).Count()==4+investigations,
                "Later endings must add a different outcome.");
        }
        var contexts = trail.Stages.Select(s=>options[s.Position-1].Episode)
            .Select(s=>new { s.Title,s.Passage,s.PlaceId,s.Location });
        var fingerprint=ManuscriptCast.Hash(new { ContinuationVersion,path.Fingerprint,contexts,stages,
            trail.CarryOn,trail.Closing,trail.Settle,trail.Recall });
        return new(stages,trail.CarryOn,trail.Settle,trail.Recall,fingerprint,trail.Closing);
    }

    private static bool ValidContinuation(StudioDraft draft,AlternativeHistory path,HistoryContinuation continuation)
    {
        if (continuation.Encounters is not { Count: >=1 and <=EncounterLimit }) return false;
        var options=Opportunities(draft,path);
        var stages=new List<Stage>();
        foreach (var e in continuation.Encounters)
        {
            if (e==null) return false;
            var index=Array.FindIndex(options,c=>c.Episode.Order==e.Order && c.Episode.Chapter==e.Chapter &&
                c.Evidence==e.Evidence && c.Treatment==e.Treatment);
            if (index<0) return false;
            var preserve=e.Treatment=="preserve";
            if (preserve && (e.Title!=options[index].Episode.Title || e.Passage!=options[index].Episode.Passage)) return false;
            stages.Add(new(index+1,e.Forward,preserve?null:e.Title,preserve?null:e.Passage,e.Investigate,e.Minutes));
        }
        try
        {
            return BindContinuation(path,options,new(stages,continuation.CarryOn,continuation.Closing,continuation.Settle,
                continuation.Recall)).Fingerprint==continuation.Fingerprint;
        }
        catch (InvalidDataException) { return false; }
    }
}
