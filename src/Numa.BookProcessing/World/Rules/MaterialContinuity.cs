using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.BookStudio;

public static class MaterialContinuity
{
    private sealed record Pair(AdaptedScene First,AdaptedScene Later,int Score);
    private sealed record Candidate(int Pair, string Subject, StudioEvidence FirstEvidence, StudioEvidence ReturnEvidence,
        string ReplaceFirst,string ReplaceReturn,List<VariationState> States,StudioEvidence? Intervention=null);
    private sealed record Report(Candidate? Variation);
    private sealed record Verdict(bool Accept,string Reason);

    public static List<string> Problems(StudioDraft draft,ImportedBook source)
    {
        if (draft.WorldVariations is null) return ["A draft needs a valid list of optional world variations."];
        if (draft.WorldVariations.Count==0) return [];
        var episodes=draft.Scenes.Where(s=>s!=null).ToLookup(s=>new EditionMoment(s.Viewpoint,s.Order));
        var paragraphs=source.Chapters.SelectMany(c=>c.Paragraphs.Select(p=>(p.Id,c.Number,p.Text))).ToDictionary(p=>p.Id);
        var ids=new HashSet<string>();
        var used=new HashSet<EditionMoment>();
        var issues=new List<string>();
        foreach (var plan in draft.WorldVariations)
        {
            if (plan is null || !Key(plan.Id) || !ids.Add(plan.Id) || string.IsNullOrWhiteSpace(plan.Subject) || plan.Subject.Length>120 ||
                plan.First is null || plan.Return is null || !used.Add(plan.First) || !used.Add(plan.Return) ||
                episodes[plan.First].FirstOrDefault() is not {} first || episodes[plan.Return].FirstOrDefault() is not {} later ||
                first.Viewpoint==FullBookCompiler.BaselineId || later.Viewpoint==FullBookCompiler.BaselineId ||
                first.Chapter>later.Chapter || first.Viewpoint==later.Viewpoint && first.Order>=later.Order ||
                !Cited(first,plan.FirstEvidence) || !Cited(later,plan.ReturnEvidence) ||
                !CanPatch(first.Passage,plan.ReplaceFirst) || !CanPatch(later.Passage,plan.ReplaceReturn) ||
                plan.States is not {Count:>=2 and <=4} || plan.States.Any(s=>s==null) ||
                plan.States.DistinctBy(s=>s.Key).Count()!=plan.States.Count ||
                plan.States.DistinctBy(s=>s.Description?.Trim(),StringComparer.OrdinalIgnoreCase).Count()!=plan.States.Count ||
                plan.States.DistinctBy(s=>s.AtReturn?.Trim(),StringComparer.OrdinalIgnoreCase).Count()!=plan.States.Count)
            {
                issues.Add("A world variation needs distinct, cited playable moments, compatible passages and two to four named alternatives.");
                continue;
            }
            bool custody=plan.States[0].Held is not null;
            if(plan.Intervention is {} cue && (!Cited(first,cue) || SourceInterventions.Boundary(
                source.Chapters.Single(c=>c.Number==first.Chapter),cue.ParagraphId,cue.Quote)==null))
                issues.Add($"The decision for {plan.Subject} needs a unique source position before the section ends.");
            var items=first.Possessions.Concat(later.Possessions).Select(i=>i.Id).ToHashSet();
            var aliases=first.Choices.Select(c=>StudioSource.Key(c.Label)).ToHashSet();
            var laterLabels=later.Choices.Select(c=>StudioSource.Key(c.Label)).ToHashSet();
            foreach (var s in plan.States)
            {
                bool compatible=custody ? s.Held is {} held && s.Change is null && items.Contains(held.ItemId) &&
                    (held.HolderId==later.Viewpoint || later.Present.Contains(held.HolderId)) &&
                    (string.IsNullOrEmpty(s.AtFirst) || held.HolderId==first.Viewpoint || first.Present.Contains(held.HolderId)) :
                    s.Held is null && PreparedExploration.Usable(s.Change) &&
                    s.Change!.Aliases.Append(s.Change.Label).Select(StudioSource.Key).Distinct().All(aliases.Add);
                if (!compatible || !Key(s.Key) || !Text(s.Description,260) ||
                    !Text(s.AtReturn,1100) || s.AtFirst is null || s.AtFirst.Length>1100 ||
                    !custody && !Text(s.AtFirst,1100) || s.Followup!=null && (!PreparedExploration.Usable(s.Followup) ||
                    s.Followup.Aliases.Append(s.Followup.Label).Select(StudioSource.Key).Any(laterLabels.Contains)) ||
                    s.WitnessSummary is not null && !Text(s.WitnessSummary,240) ||
                    s.FollowupState is {} target && (custody || s.Followup is null || target==s.Key || !plan.States.Any(v=>v.Key==target)))
                    issues.Add($"Check the condition, custody and observable responses for {plan.Subject}.");
                var prose=string.Join(' ',s.Description,s.AtFirst,s.AtReturn,s.Change?.Passage,s.Change?.Label,s.Followup?.Passage,s.Followup?.Label);
                if ((draft.Setting.ExcludedTerms ?? []).Any(t=>!string.IsNullOrWhiteSpace(t) && Regex.IsMatch(prose,
                    @"(?<![\p{L}\p{N}])"+Regex.Escape(t)+@"(?![\p{L}\p{N}])",RegexOptions.CultureInvariant|RegexOptions.IgnoreCase)))
                    issues.Add($"The variation for {plan.Subject} conflicts with its period.");
            }
            if (custody && (plan.States.DistinctBy(s=>s.Held).Count()!=plan.States.Count ||
                plan.States.Select(s=>s.Held?.ItemId).Distinct().Count()!=1))
                issues.Add($"The custody alternatives for {plan.Subject} overlap.");
        }
        return issues.Distinct().ToList();

        bool Cited(AdaptedScene s, StudioEvidence? e) => e!=null && Text(e.Quote,350) &&
            e.ParagraphId!=null && paragraphs.TryGetValue(e.ParagraphId,out var p) && p.Number==s.Chapter &&
            s.Evidence.Concat(s.Details.SelectMany(d=>d.Evidence)).Concat(s.Possessions.Select(item=>item.Evidence))
                .Any(q=>q.ParagraphId==e.ParagraphId && Excerpt(p.Text,q.Quote).Contains(e.Quote,StringComparison.Ordinal));
    }

    private static string Excerpt(string paragraph,string anchor)
    {
        int at=paragraph.IndexOf(anchor,StringComparison.Ordinal);
        if (at<0) return "";
        var end=at+anchor.Length;
        var begin=Math.Max(0,Math.Max(at-300,end-750));
        return paragraph[begin..end];
    }

    internal static StudioDraft WithInterventionAnchors(StudioDraft draft)
    {
        if(!draft.IncludesCompleteSource || !draft.WorldVariations.Any(v=>v.Intervention!=null)) return draft;
        var anchors=draft.WorldVariations.Where(v=>v.Intervention!=null).ToDictionary(v=>v.First,v=>v.Intervention!);
        return draft with { Scenes=draft.Scenes.Select(s=>s.InterventionAfter==null &&
            anchors.TryGetValue(new(s.Viewpoint,s.Order),out var cue)
            ? s with { InterventionAfter=cue.ParagraphId,InterventionQuote=cue.Quote } : s).ToList() };
    }

    private static bool Text(string? s,int max)=>!string.IsNullOrWhiteSpace(s) && s.Length<=max;
    private static bool Key(string? s)=>s is {Length:>0 and <=70} && Regex.IsMatch(s,@"^[a-z0-9][a-z0-9-]*$");
    private static bool CanPatch(string passage,string? part)=>part!=null && (part.Length==0 ||
        passage.IndexOf(part,StringComparison.Ordinal) is var i && i>=0 && passage.LastIndexOf(part,StringComparison.Ordinal)==i);

    // Sample pairs of encounters at the same described place, preferring consecutive
    // encounters on a role's route. Evidence and review must establish the same thing.
    private static IEnumerable<Pair[]> Windows(StudioDraft draft)
    {
        var scenes=draft.Scenes.Where(s=>s.Viewpoint!=FullBookCompiler.BaselineId && s.Evidence.Count>0 && s.Passage.Length<=3200)
            .OrderBy(s=>s.Chapter).ThenBy(s=>s.Order).ToArray();
        var candidates=new List<Pair>();
        foreach(var group in scenes.GroupBy(s=>s.PlaceId ?? s.Location))
        {
            var sequence=group.ToArray();
            for(int i=0;i<sequence.Length;i++)
            for(int j=i+1;j<Math.Min(i+9,sequence.Length);j++)
            {
                var a=sequence[i];var b=sequence[j];
                if(b.Chapter-a.Chapter>8)break;
                var sameRole=a.Viewpoint==b.Viewpoint;
                if(!sameRole && a.Chapter==b.Chapter && (a.EncounterId==null || a.EncounterId!=b.EncounterId))continue;
                if(a.Evidence[0]==b.Evidence[0])continue;
                var score=(sameRole?6:0)+(a.PlaceId!=null?6:0)+(a.Possessions.Any(p=>b.Possessions.Any(q=>q.Id==p.Id))?8:0)+
                    (a.Details.Any(d=>b.Details.Any(e=>e.Name==d.Name))?2:0)-(b.Chapter-a.Chapter);
                candidates.Add(new(a,b,score));
            }
        }
        return candidates.GroupBy(p=>(p.First.Chapter-1)/8).OrderBy(g=>g.Key).Select(g=>g.OrderByDescending(p=>p.Score).Take(4).ToArray());
    }

    public static async Task<StudioDraft> EnrichAsync(StudioDraft draft, ImportedBook source, IStoryProvider provider,string cache,
        IProgress<StudioProgress>? progress=null,CancellationToken token=default,int? maximumWindows=null,bool requireCompletedAnalysis=false)
    {
        var windows=Windows(draft).ToArray();
        if(maximumWindows==1) windows=windows.Take(1).ToArray();
        else if(maximumWindows is >1 && windows.Length>maximumWindows) windows=StudioSource.Sample(windows,maximumWindows.Value);
        var plans=new List<WorldVariation>(draft.WorldVariations);
        var calls=new StudioModelCalls(provider,Directory.CreateDirectory(cache).FullName);
        var byId=source.Chapters.SelectMany(c=>c.Paragraphs).ToDictionary(p=>p.Id);
        var reserved=plans.SelectMany(p=>new[]{p.First,p.Return}).ToHashSet();
        for(int i=0;i<windows.Length;i++)
        {
            token.ThrowIfCancellationRequested();
            var pairs=windows[i].Where(p=>!reserved.Contains(Moment(p.First)) && !reserved.Contains(Moment(p.Later))).ToArray();
            if(pairs.Length==0)continue;
            var options=pairs.Select((p,n)=>new { pair=n+1,first=Describe(p.First),later=Describe(p.Later) }).ToArray();
            while(options.Length>1 && System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(options).Length>60000)
                options=options[..^1];
            var input=new {draft.Setting.Period, draft.Setting.ExcludedTerms, draft.Voice, options};
            progress?.Report(new("Tracing physical consequences",i,windows.Length,"Checking recurring objects and places against the manuscript."));
            if(!provider.Enabled && !requireCompletedAnalysis && !calls.HasCheckpoint("physical continuity",StoryTask.Prose,Prompt,input))continue;
            try
            {
                object attemptInput=input;
                for(int attempt=0;attempt<2;attempt++)
                {
                    WorldVariation? proposed=null;
                    if(!provider.Enabled && !requireCompletedAnalysis && !calls.HasCheckpoint("physical continuity",StoryTask.Prose,Prompt,attemptInput))break;
                    await calls.ReadAsync<Report>("physical continuity",StoryTask.Prose,Prompt,attemptInput,report=>
                    {
                        if(report.Variation is not {} v) { proposed=null; return; }
                        if(v.Pair<1||v.Pair>options.Length)throw new InvalidDataException("Choose a supplied pair.");
                        var pair=pairs[v.Pair-1];
                        var key=Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{pair.First.Viewpoint}/{pair.First.Order}/{pair.Later.Viewpoint}/{pair.Later.Order}"))[..8]);
                        proposed=new(key,v.Subject,Moment(pair.First),Moment(pair.Later),v.FirstEvidence,v.ReturnEvidence,v.ReplaceFirst,v.ReplaceReturn,v.States)
                            { Intervention=v.Intervention };
                        var errors=Problems(draft with {WorldVariations=[proposed]},source);
                        if(errors.Count>0)throw new InvalidDataException(errors[0]);
                    },token,maxTokens:2300);
                    if(proposed is null)break;
                    var review=new {scenes=input,proposal=proposed};
                    if(!provider.Enabled && !requireCompletedAnalysis && !calls.HasCheckpoint("physical continuity review",StoryTask.Reasoning,Review,review))break;
                    var result=await calls.ReadAsync<Verdict>("physical continuity review",StoryTask.Reasoning,Review,review,_=>{},token,maxTokens:750);
                    if(result.Accept)
                    {
                        plans.Add(proposed);
                        reserved.Add(proposed.First);reserved.Add(proposed.Return);
                        break;
                    }
                    attemptInput=new {original=input,previous=proposed, correction=result.Reason};
                }
            }
            catch(Exception e) when (e is InvalidDataException or HttpRequestException or TimeoutException ||
                e is OperationCanceledException && !token.IsCancellationRequested)
            {
                if (requireCompletedAnalysis)
                    throw new InvalidDataException($"Physical continuity analysis for group {i+1} is incomplete. {e.Message}",e);
                progress?.Report(new("Tracing physical consequences",i+1,windows.Length,"No verified variation for this group of encounters."));
            }
        }
        return draft with {WorldVariations=plans};

        object Describe(AdaptedScene s)=>new { s.Viewpoint,s.Chapter,s.Title,s.Location,s.Passage,s.Present,
            choices=s.Choices.Select(c=>new {c.Label,c.Outcome,c.Exchange}),s.Possessions,
            evidence=s.Evidence.Concat(s.Details.SelectMany(d=>d.Evidence)).DistinctBy(e=>e.ParagraphId).Take(3).Select(e=>
            {
                var paragraph=byId[e.ParagraphId].Text;
                return new {e.ParagraphId,source=Excerpt(paragraph,e.Quote)};
            })};
    }

    private static EditionMoment Moment(AdaptedScene s)=>new(s.Viewpoint,s.Order);
    private const string Prompt="""
        NUMA_PHYSICAL_CONTINUITY. Choose at most ONE supplied encounter pair with a convincing persistent material detail.
        Confirm that the same particular fixture, such as a named door or signal, is physically present and reachable at both
        moments. A general room label is insufficient. OR use a supplied named possession whose holder may differ in the later scene.
        No suitable pair means {"variation":null}. Copy exact evidence from a supplied source paragraph at both endpoints.
        For a fixture, write two readily reversible, visually distinct RESULT states that the FIRST viewpoint could intentionally cause.
        Each state's change MUST PRODUCE THAT STATE: a "closed" entry contains the action to close it. The actor never
        needs to be in a particular previous state to take that action. The label, aliases, outcome, description,
        atFirst and atReturn all agree about the resulting condition. The openings show the result without repeating its cause.
        If the cue in the base passage already asserts a physical state that might now differ, replace the exact old phrase;
        appending a contradictory observation is insufficient. Neither the observation nor followup can assume who acted earlier.
        Each change has a distinct imperative label, 1–3 natural free-text aliases and immediate narrative passage. For custody,
        give two held {itemId,holderId} alternatives for an actual supplied possession and different present holders, no change.
        At each endpoint replace an exact substring of its current Passage that assumes one state. If there is no contradiction,
        replaceFirst or replaceReturn can be "" to append a short observable sentence to the scene.
        Supply atFirst and atReturn for each state. In a custody plan atFirst can be empty. Include a later optional actionable
        followup when meaningful. Speak in the local language and voice. Describe the physical result without naming a past actor.
        If the followup changes this same fixture again, supply followupState with its new state's key. Otherwise
        the followup must leave its condition unchanged. Never change condition, holder or location in prose alone.
        For a fixture state include witnessSummary, a short past-tense verb phrase describing the visible action, without the
        actor's name or private intentions. Only somebody actually watching can gain that memory.
        For a full book you may also supply intervention {paragraphId,quote}, the exact end of a setup clause at the first
        moment where a reader could step into the situation before the outcome. Include final punctuation. Do not select
        an ending, a repeated fragment, or a mid-word cut. Keep pronouns consistent with known source information.
        Preserve canonical action, access, chronology, material culture and each existing choice. Do not select physical outcomes
        that contradict existing choice prose, imply a new exchange, cause injury or require technical/violent instructions.
        Return {"variation":{"pair":1,"subject":"...","firstEvidence":{"paragraphId":"...","quote":"..."},"returnEvidence":
        {"paragraphId":"...","quote":"..."},"replaceFirst":"","replaceReturn":"","states":[{"key":"short-ascii-slug",
        "description":"observable physical state","atFirst":"...","atReturn":"...","change":{"label":"...","aliases":["..."],
        "passage":"..."},"followup":{"label":"...","aliases":["..."],"passage":"..."}}]}}. Include both states.
        """;
    private const string Review="""
        NUMA_PHYSICAL_REVIEW. Check the proposed interactive interpretation against BOTH source moments and existing choices.
        Is it the same reachable item/site, is each action feasible for that viewpoint, is the later state still plausible over
        the elapsed interval, and would the replaced or appended text read consistently with the original passage and choices?
        Compare each change label and outcome with its OWN state key/description/observations: reject inversions. Each actor
        must have physical access. Verify followupState matches any change the followup describes. Reject the proposal if
        a followup silently reverses state. Reject source contradictions, remote manipulation, exposition that tells a later observer who acted without witnessing,
        unsupported secrets, procedural directions for harm, and an item transfer invented in prose. Allow mundane local variations
        supported by the evidence that preserve onward travel. Return {"accept":true,"reason":""} or a concise negative reason.
        """;
}
