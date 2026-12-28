using Numa.Core;
using Numa.Web.Services;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Numa.BookStudio;

// Private editorial notes. Nothing here is a fact, a line of dialogue or
// permission for a character to act. The compiled gate has its own receipt.
public sealed record EarnedDecision(string Viewpoint,int Order,int LaterOrder,string Choice,string Alternative,
    string Opportunity,string Motivation,string Cost,StudioEvidence Earlier,StudioEvidence Later,int Steps,bool Suggested)
{
    public string? EvidenceHash { get; init; }

    internal static string Fingerprint(AdaptedScene origin,AdaptedScene later) =>
        ManuscriptCast.Hash(new { origin.Viewpoint,origin.Order,origin.Passage,origin.Choices,
            destination=new { later.Order,later.Passage,later.Choices } });
}

public sealed record DecisionProbe(string Viewpoint,int Order,int LaterOrder,string Choice,string Alternative,
    string Before,string After);

public sealed record DecisionDevelopment(int Version,string SourceHash,int Tested,int Cosmetic,int Proposed,
    IReadOnlyList<EarnedDecision> Verified)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<DecisionProbe>? Probes { get; init; }

    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? Fingerprint { get; init; }

    // Include the common path as well as both endpoints. A different
    // intervening choice can invalidate what was reachable in a probe.
    internal string Stamp(StudioDraft draft)
    {
        var limits=Probes!.GroupBy(p=>p.Viewpoint)
            .ToDictionary(g=>g.Key,g=>g.Max(p=>p.LaterOrder),StringComparer.Ordinal);
        var routes=draft.Scenes.Where(s=>limits.TryGetValue(s.Viewpoint,out int end) && s.Order<=end)
            .Select(s=>new { s.Viewpoint,s.Order,s.Chapter,s.Passage,s.Choices,s.Evidence });
        var original=ManuscriptCast.Hash(new {Version,SourceHash,Tested,Cosmetic,Proposed,Verified,Probes,
            draft.Direction,wholeBook=draft.Literary?.WholeBook,routes});
        return draft.Specialists==null ? original : ManuscriptCast.Hash(new {original,draft.Specialists});
    }

    private bool CurrentProbes(StudioDraft draft)
    {
        static bool Status(string value) => value is "cosmetic" or "verified" or "observed" or "unreached" or
            "unavailable" or "rejected" or "separated" or "limited";
        if (Probes==null || Probes.Count!=Tested ||
            Probes.Any(p=>p==null || string.IsNullOrWhiteSpace(p.Viewpoint) || p.Order>=p.LaterOrder ||
                !StudioSource.Short(p.Choice,160) || !StudioSource.Short(p.Alternative,160) ||
                p.Choice==p.Alternative || !Status(p.Before) || p.After!="repaired" && !Status(p.After)) ||
            Probes.Count(p=>p.Before=="cosmetic")!=Cosmetic ||
            Probes.Count(p=>p.After=="repaired")!=Verified.Count ||
            Probes.DistinctBy(p=>(p.Viewpoint,p.Order,p.Choice,p.Alternative)).Count()!=Tested ||
            Verified.Any(r=>!Probes.Any(p=>p.Before=="cosmetic" && p.After=="repaired" &&
                p.Viewpoint==r.Viewpoint && p.Order==r.Order && p.LaterOrder==r.LaterOrder &&
                p.Choice==r.Choice && p.Alternative==r.Alternative))) return false;
        return Fingerprint==Stamp(draft);
    }

    public bool Matches(StudioDraft draft)
    {
        if (Version is not (1 or 2) || SourceHash != draft.Literary?.SourceHash || Tested is < 0 or > 6 ||
            Cosmetic < 0 || Cosmetic > Tested || Proposed is < 0 or > 3 || Proposed > Cosmetic ||
            Verified == null || Verified.Count > Proposed) return false;
        foreach (var row in Verified)
        {
            if (row == null || row.Steps is < 0 or > 16 || !StudioSource.Short(row.Motivation,240) ||
                !StudioSource.Short(row.Cost,240) ||
                draft.Scenes.Find(s => s.Viewpoint == row.Viewpoint && s.Order == row.Order) is not { } origin ||
                draft.Scenes.Find(s => s.Viewpoint == row.Viewpoint && s.Order == row.LaterOrder) is not { } target ||
                origin.Chapter >= target.Chapter || row.LaterOrder <= row.Order ||
                row.EvidenceHash != EarnedDecision.Fingerprint(origin,target) ||
                row.Earlier == null || row.Later == null || !origin.Evidence.Contains(row.Earlier) ||
                !target.Evidence.Any(e => e.ParagraphId == row.Later.ParagraphId &&
                    e.Quote.Contains(row.Later.Quote,StringComparison.Ordinal)) ||
                !origin.Choices.Any(c => c.Label == row.Choice && c.ChoiceEvidence == row.Earlier &&
                    c.CallbackLabel == row.Opportunity && c.CallbackTarget == new SceneCallbackTarget(row.LaterOrder,row.Later)) ||
                !origin.Choices.Any(c => c.Label == row.Alternative && c.Label != row.Choice)) return false;
        }
        return Version==1 ? Probes==null && Fingerprint==null : CurrentProbes(draft);
    }
}

internal static class ConsequenceEditing
{
    private const int ProbeLimit = 6;
    private const int RepairLimit = 3;
    private const int Reach = 8;
    private sealed record Site(int Index,int Position,AdaptedScene Scene)
    {
        internal string Id => EditionCompiler.RouteSceneId(Scene.Viewpoint,Position);
        internal string Action(int index) => EditionCompiler.RouteChoiceId(Id,index+1);
    }
    private sealed record Pair(Site Origin,Site Return,int First,int Second,int Priority,bool Directed);
    private sealed record Development(string Detail,string Quote,string Label,string Outcome,string Motivation,string Cost);
    private sealed record Proposal(Development? Opportunity);
    private sealed record Review(bool Grounded,bool Exclusive,bool InCharacter,bool RealTradeoff,bool ViewpointSafe,bool Compatible);
    private sealed record Change(Pair Pair,SceneChoice Choice,Development Development);

    private const string Write = """
        NUMA_EARNED_DECISION. Keep the two existing choices and their outcomes unchanged. Write only one optional
        action for the later scene that the performed choice would have earned. Both branches retain normal onward play.
        The earlier action must have done something specific that gives the actor a new way to act later.
        Consider comparing a record you personally made, correcting a specific assertion you made to a listener,
        or following through on a task you started. Try to name the earlier action that a reader who skipped it
        could not truthfully refer to. Only use such an option when supported by the text. A reminder,
        a renamed action, another thought or seeing the same object again cannot. The alternative and the ordinary
        passage cannot already provide the same opportunity. Use only what this viewpoint can see at the time.
        No new quoted dialogue, movement, transfer, agreement, access, hidden motive, history or change to established events.
        Do not decide for another character. An action can test an account without establishing whether it is true.
        Use the language and point of view of the story. Copy detail exactly from the performed outcome and quote
        exactly from the supplied later evidence, 6 to 80 characters each. Use both in the label or the outcome.
        Separately, for the editor only, explain the character's possible motivation and the concrete opportunity
        forgone by taking the alternative. Never use later knowledge to explain an earlier choice.
        Return {"opportunity":{"detail":"...","quote":"...","label":"...","outcome":"...","motivation":"...","cost":"..."}}.
        Limit label to 100 characters, outcome to one sentence of 300 characters, motivation and cost to 240 each.
        If the link is weak or only wording changes, return {"opportunity":null}.
        """;
    private const string Judge = """
        NUMA_EARNED_REVIEW. Challenge the proposed later action. Use the two earlier alternatives, the local passages
        and each outcome. Would an ordinary visit, taking the other choice or merely reading the later passage allow
        exactly the same activity? If so, exclusive is false. Matching words or writing a different reaction is insufficient.
        Check chronology, who acted, who witnessed it and the exact result that supplies a necessary prerequisite.
        Reject invented permissions, relationships, equipment, promises or knowledge. Motivation must fit the actor's
        earlier circumstances. Cost must name something genuinely lost or forgone. Leave the other person's choice open.
        The action must fit the original scene and language while leaving its unaltered continuation possible.
        Return {"grounded":true,"exclusive":true,"inCharacter":true,"realTradeoff":true,"viewpointSafe":true,"compatible":true}.
        Set any unsupported or uncertain field false.
        """;

    internal static async Task<StudioDraft> ImproveAsync(StudioDraft draft,ImportedBook source,IReadOnlyList<string> roles,
        IStoryProvider provider,string cache,IProgress<StudioProgress>? progress,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!draft.IncludesCompleteSource || draft.Literary is not {} literary || literary.SourceHash!=source.Sha256 ||
            draft.DecisionReview!=null) return draft;
        var whole=literary.WholeBook is { Version:2 } review && WholeBookAnalysis.Valid(review,source)
            ? review : null;
        var targets=LiteraryDirection.ApprovedTargets(draft,source)
            .Select(t=>(t.ActorId,t.EarlierOrder,t.Order)).ToHashSet();
        var challenged=LiteraryDirection.ChallengedScenes(draft,source);
        // A shared reading can nominate two scenes for comparison. The
        // prompt and the proof still use only the existing local choices.
        if (draft.Specialists is {} study && LiterarySpecialists.Valid(draft,source) &&
            LiteraryDirection.Valid(draft,source))
        {
            LiterarySpecialists.ProtectDisputes(study,challenged);
            targets.UnionWith(study.Findings.Where(f=>f.CanGuidePlay)
                .Select(f=>(f.Viewpoint,f.EarlierOrder,f.Order)));
        }
        if (whole==null && targets.Count==0) return draft;
        var selected=Candidates(draft,whole,targets,challenged,token);
        if (selected.Length==0 || TryCompile(draft,source,roles,token) is not {} baseline) return draft;
        var original=new AgencyPlaytest(baseline);
        var tested=selected.Select(pair=>(Pair:pair,Status:Probe(original,pair,token).Status)).ToArray();
        var weak=tested.Where(t=>t.Status=="cosmetic").Select(t=>t.Pair).ToArray();
        // Another alternative at the same origin is useful as a control.
        // Never send a declined encounter for another attempt.
        var candidates=weak.DistinctBy(p=>p.Origin.Index).Take(RepairLimit).ToArray();
        var changes=new List<Change>();
        foreach (var (position,pair) in candidates.Index())
        {
            progress?.Report(new("Checking later choices",position,candidates.Length,
                "Comparing what each earlier action makes possible on a later visit."));
            var actor=draft.Cast.First(c=>c.Id==pair.Origin.Scene.Viewpoint);
            var proposed=await DevelopAsync(draft,pair,actor,provider,cache,token);
            if (proposed!=null) changes.Add(proposed);
        }
        token.ThrowIfCancellationRequested();
        var scenes=draft.Scenes.ToArray();
        var retained=new List<Change>();
        var proofs=new List<AgencyTrial>();
        var final=original;
        // Verify each proposed addition alongside the earlier accepted
        // changes. A failed addition leaves the previous proofs intact.
        foreach (var change in changes)
        {
            var origin=change.Pair.Origin;
            var choices=origin.Scene.Choices.ToList();
            choices[change.Pair.First]=change.Choice;
            scenes[origin.Index]=origin.Scene with { Choices=choices };
            var candidate=TryCompile(draft with { Scenes=scenes.ToList() },source,roles,token);
            if (candidate!=null)
            {
                var current=new AgencyPlaytest(candidate);
                var checks=new List<AgencyTrial>();
                foreach (var item in retained.Append(change))
                {
                    var proof=Probe(current,item.Pair,token,exact:true);
                    if (proof is not { Verified:true,FirstEarned:true }) break;
                    checks.Add(proof);
                }
                if (checks.Count==retained.Count+1)
                {
                    final=current;
                    proofs=checks;
                    retained.Add(change);
                    continue;
                }
            }
            scenes[origin.Index]=origin.Scene;
        }
        var result=draft with { Scenes=scenes.ToList() };
        var verified=retained.Zip(proofs,(change,proof)=>
        {
            var pair=change.Pair;
            var origin=scenes[pair.Origin.Index];
            var later=scenes[pair.Return.Index];
            var item=change.Choice;
            return new EarnedDecision(origin.Viewpoint,origin.Order,later.Order,item.Label,
                origin.Choices[pair.Second].Label,item.CallbackLabel,change.Development.Motivation,
                change.Development.Cost,item.ChoiceEvidence!,item.CallbackTarget!.Evidence,proof.Steps,proof.Suggested)
                { EvidenceHash=EarnedDecision.Fingerprint(origin,later) };
        }).ToArray();
        var probes=tested.Select(test=>
        {
            var pair=test.Pair;
            var scene=pair.Origin.Scene;
            string after=retained.Any(c=>c.Pair==pair) ? "repaired" :
                final==original ? test.Status : Probe(final,pair,token).Status;
            return new DecisionProbe(scene.Viewpoint,scene.Order,pair.Return.Scene.Order,
                scene.Choices[pair.First].Label,scene.Choices[pair.Second].Label,test.Status,after);
        }).ToArray();
        var report=new DecisionDevelopment(2,source.Sha256,tested.Length,weak.Length,changes.Count,verified)
            { Probes=probes };
        report=report with { Fingerprint=report.Stamp(result) };
        return report.Matches(result) ? result with { DecisionReview=report } : draft;
    }

    private static AgencyTrial Probe(AgencyPlaytest test,Pair pair,CancellationToken token,bool exact=false)
    {
        var action=pair.Origin.Action(pair.First);
        return test.Probe(pair.Origin.Id,action,pair.Origin.Action(pair.Second),token,
            exact ? EditionCompiler.CallbackId(action) : null,pair.Return.Id);
    }

    internal static StoryPackage? TryCompile(StudioDraft draft,ImportedBook source,IReadOnlyList<string> roles,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (EditionCompiler.Check(draft,source,roles).Count != 0) return null;
        try { return EditionCompiler.Rehearse(draft,source,roles); }
        catch (Exception ex) when (ex is BookValidationException or InvalidDataException)
        {
            // Mandatory publication validation still checks the retained draft.
            return null;
        }
    }

    private static Pair[] Candidates(StudioDraft draft,WholeBookReview? review,
        IReadOnlySet<(string ActorId,int EarlierOrder,int Order)> directed,
        IReadOnlySet<(string ActorId,int Order)> challenged,CancellationToken token)
    {
        var actors=draft.Cast.ToDictionary(c=>c.Id);
        var supported=(review?.Findings ?? []).Where(f=>f.Decision=="supported")
            .Select(f=>(f.Earlier.ParagraphId,f.Later.ParagraphId)).ToHashSet();
        var nominated=directed.Select(t=>(t.ActorId,t.EarlierOrder)).ToHashSet();
        var committed=(draft.Histories?.Paths ?? []).Select(p=>(p.Viewpoint,p.OriginOrder)).ToHashSet();
        var pairs=new List<Pair>();
        foreach (var group in draft.Scenes.Index().Where(row=>row.Item.Viewpoint!=FullBookCompiler.BaselineId)
            .GroupBy(row=>row.Item.Viewpoint))
        {
            token.ThrowIfCancellationRequested();
            if (!actors.TryGetValue(group.Key,out var actor)) continue;
            var route=group.OrderBy(row=>row.Item.Order).Select((row,i)=>new Site(row.Index,i,row.Item)).ToArray();
            Pair? best=null;
            var subjects=new Dictionary<int,HashSet<string>>();
            foreach (var origin in route)
            {
                var scene=origin.Scene;
                bool targeted=nominated.Contains((group.Key,scene.Order));
                if (!targeted && review==null) continue;
                if (committed.Contains((group.Key,scene.Order)) || challenged.Contains((group.Key,scene.Order)) ||
                    scene.Evidence.Count==0 || scene.Passage.Length>2400 ||
                    scene.Choices.Any(c=>!string.IsNullOrWhiteSpace(c.CallbackLabel) || c.AlternateEnding!=null)) continue;
                var choices=scene.Choices.Index().Where(row=>Eligible(scene,row.Item)).Take(4).ToArray();
                if (choices.Length<2) continue;
                int motivation=CharacterStudies.AtFocus(actor,scene).Length;
                var common=Terms(scene.Passage+" "+actor.Name);
                var outcomes=choices.ToDictionary(c=>c.Index,c=>Terms(c.Item.Outcome));
                var contrasts=new Dictionary<(int,int),Pair>();
                // A reviewed connection can guide the choice of scenes, not
                // supply a consequence. Compare the other eligible actions
                // at this origin before proposing a change to any one of them.
                foreach (var first in choices)
                {
                    var ordinary=choices.First(c=>c.Index!=first.Index);
                    foreach (var second in choices)
                    {
                        if (second.Index==first.Index || first.Item.Label==second.Item.Label ||
                            first.Item.Outcome==second.Item.Outcome) continue;
                        bool fallback=review!=null && ordinary.Index==second.Index;
                        if (!fallback && !targeted) continue;
                        var unique=outcomes[first.Index].Except(common).Except(outcomes[second.Index]).Take(32).ToArray();
                        for (int j=origin.Position+1;j<route.Length && j<=origin.Position+Reach;j++)
                        {
                            var next=route[j];
                            bool prioritySite=targeted && directed.Contains((group.Key,scene.Order,next.Scene.Order));
                            if (!prioritySite && !fallback || challenged.Contains((group.Key,next.Scene.Order)) ||
                                next.Scene.Chapter<=scene.Chapter || next.Scene.Evidence.Count==0 ||
                                next.Scene.Passage.Length>2400 || next.Scene.Evidence[0].Quote.Length>900) continue;
                            if (!subjects.TryGetValue(j,out var concepts)) subjects.Add(j,concepts=Terms(next.Scene.Passage));
                            int priority=motivation + Math.Min(3,unique.Count(concepts.Contains))*4 +
                                Math.Min(3,unique.Length) + (supported.Contains((first.Item.ChoiceEvidence!.ParagraphId,
                                next.Scene.Evidence[0].ParagraphId)) ? 12 : 0) +
                                (!string.IsNullOrWhiteSpace(first.Item.Knowledge) || first.Item.RelationshipTo!=null ? 3 : 0) +
                                (scene.Present.Intersect(next.Scene.Present).Any() ? 2 : 0);
                            var pair=new Pair(origin,next,first.Index,second.Index,priority,prioritySite);
                            if (fallback && (best==null || priority>best.Priority)) best=pair;
                            if (!prioritySite) continue;
                            var key=(Math.Min(first.Index,second.Index),Math.Max(first.Index,second.Index));
                            if (!contrasts.TryGetValue(key,out var prior) || prior.Priority<priority) contrasts[key]=pair;
                        }
                    }
                }
                pairs.AddRange(contrasts.Values);
            }
            // Keep the original nomination rule on unreviewed routes.
            if (best!=null && !pairs.Any(p=>p.Origin.Index==best.Origin.Index)) pairs.Add(best);
        }
        // Give each origin a first comparison before spending more probes
        // on the same scene. At most four options and six probes in total.
        return pairs.GroupBy(p=>p.Origin.Index)
            .SelectMany(g=>g.OrderByDescending(p=>p.Priority).Select((pair,index)=>(pair,index)))
            .OrderBy(x=>x.index).ThenByDescending(x=>x.pair.Directed)
            .ThenByDescending(x=>x.pair.Priority).ThenBy(x=>x.pair.Origin.Index)
            .Take(ProbeLimit).Select(x=>x.pair).ToArray();

        static HashSet<string> Terms(string passage) => StudioSource.Key(passage)
            .Split(' ',StringSplitOptions.RemoveEmptyEntries).Where(t => t.Length is >=4 and <=56)
            .ToHashSet(StringComparer.Ordinal);
    }

    internal static bool Eligible(AdaptedScene scene,SceneChoice choice) =>
        (scene.RoleEnriched || choice.RecoveredFromReview) && choice.ChoiceEvidence != null &&
        choice.ChoiceEvidence.Quote.Length <= 900 && scene.Evidence.Contains(choice.ChoiceEvidence) &&
        !choice.Local && !choice.OptionalInteraction && !choice.Quiet && choice.TargetOrder == null &&
        choice.Timing == null && choice.Handoff == null && choice.CallbackHandoff == null &&
        choice.Exchange == null && choice.Method == null && choice.EmotionalReaction == null &&
        StudioSource.Short(choice.Label,160) && StudioSource.Short(choice.Outcome,600);

    private static async Task<Change?> DevelopAsync(StudioDraft draft,Pair pair,CastProfile actor,
        IStoryProvider provider,string cache,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var scene = pair.Origin.Scene;
        var chosen = scene.Choices[pair.First];
        var skipped = scene.Choices[pair.Second];
        var later = pair.Return.Scene;
        var citation = later.Evidence[0];
        var folder = Directory.CreateDirectory(Path.Combine(cache,"decision-review-v1")).FullName;
        var writer = new StudioModelCalls(LiteraryAnalysis.Extractor(provider),folder);
        var critic = new StudioModelCalls(LiteraryAnalysis.Critic(provider),folder);
        var input = new
        {
            actor=actor.Name,
            opening=scene.Passage,
            pressures=CharacterStudies.AtFocus(actor,scene).Select(f => new { f.Aspect,f.Quote }),
            performed=new { chosen.Label, chosen.Outcome },
            alternative=new { skipped.Label, skipped.Outcome },
            later=later.Passage, laterEvidence=citation.Quote
        };
        try
        {
            void Validate(Proposal p)
            {
                if (p.Opportunity is {} item && !Valid(item,draft.Setting,scene,chosen,later))
                    throw new InvalidDataException("A later choice needs a unique earlier result and exact, visible evidence.");
            }
            Proposal proposal;
            try
            {
                proposal = await writer.ReadAsync<Proposal>("earned decision",StoryTask.Prose,Write,input,Validate,
                    token,maxTokens:720,singleAttempt:true,structured:true);
            }
            catch (InvalidDataException ex) when (StudioModelCalls.IsInvalidReply(ex,true))
            {
                // Reread only malformed work. A deliberate empty reply or
                // the critic's refusal must never be resubmitted.
                var details = Phrases(chosen.Outcome,w => !Shared(w,scene,chosen,later));
                var quotes = Phrases(citation.Quote,w => later.Passage.Contains(w,StringComparison.Ordinal));
                if (details.Length == 0 || quotes.Length == 0) return null;
                var prompt = Write + "\nThe first response was invalid. Copy detail exactly from details and quote " +
                    "exactly from quotes. Include both strings verbatim in the new label or outcome. " +
                    "Supply null if they do not enable a specific new action.";
                proposal = await writer.ReadAsync<Proposal>("earned decision repair",StoryTask.Prose,prompt,
                    new { input,details,quotes },Validate,token,maxTokens:720,singleAttempt:true,structured:true);
            }
            if (proposal.Opportunity is not {} action) return null;
            var approval = await critic.ReadAsync<Review>("earned decision review",StoryTask.Reasoning,Judge,
                new { input,action },_ => { },token,maxTokens:350,singleAttempt:true,structured:true);
            if (approval is not { Grounded:true,Exclusive:true,InCharacter:true,RealTradeoff:true,ViewpointSafe:true,
                    Compatible:true }) return null;
            var updated = chosen with { CallbackLabel=action.Label,CallbackOutcome=action.Outcome,
                CallbackTarget=new(later.Order,new(citation.ParagraphId,action.Quote)) };
            return new(pair,updated,action);
        }
        catch (InvalidDataException ex) when (StudioModelCalls.IsInvalidReply(ex,true) ||
            writer.CacheOnlyMode || critic.CacheOnlyMode) { return null; }
    }

    private static readonly Regex Words = new(@"[\p{L}\p{M}\p{Nd}]+",RegexOptions.NonBacktracking);

    private static string[] Phrases(string text,Func<string,bool> allowed)
    {
        var words = Words.Matches(text).Take(120).ToArray();
        var candidates = new List<string>();
        for (var i=0;i<words.Length;i++)
        {
            for (var j=Math.Min(i+2,words.Length-1);j>=i;j--)
            {
                var phrase = text[words[i].Index..(words[j].Index+words[j].Length)];
                if (phrase.Length is <6 or >54 || phrase.Any(char.IsControl) ||
                    text.IndexOf(phrase,StringComparison.Ordinal) != text.LastIndexOf(phrase,StringComparison.Ordinal) ||
                    !allowed(phrase)) continue;
                candidates.Add(phrase);
                break;
            }
        }
        return StudioSource.Sample(candidates,12);
    }

    private static bool Shared(string detail,AdaptedScene scene,SceneChoice choice,AdaptedScene later)
    {
        bool Includes(string words) => words.Contains(detail,StringComparison.OrdinalIgnoreCase);
        return Includes(scene.Passage) || Includes(later.Passage) ||
            scene.Choices.Any(c => c != choice && (Includes(c.Label) || Includes(c.Outcome)));
    }

    private static bool Valid(Development item,SettingProfile setting,AdaptedScene scene,SceneChoice choice,AdaptedScene later)
    {
        static bool Text(string value,int length) => StudioSource.Short(value,length) && !value.Any(char.IsControl);
        static bool Phrase(string value,string passage) => value is { Length: >=6 and <=80 } &&
            value.Any(char.IsLetterOrDigit) && passage.IndexOf(value,StringComparison.Ordinal) is >=0 and var offset &&
            passage.LastIndexOf(value,StringComparison.Ordinal) == offset;
        if (!Text(item.Label,100) || !Text(item.Outcome,300) || !Text(item.Motivation,240) || !Text(item.Cost,240) ||
            !Phrase(item.Detail,choice.Outcome) || !Phrase(item.Quote,later.Evidence[0].Quote) ||
            !later.Passage.Contains(item.Quote,StringComparison.Ordinal) ||
            StudioSource.Key(item.Motivation) == StudioSource.Key(item.Cost) ||
            StudioSource.Key(item.Detail) == StudioSource.Key(item.Quote)) return false;
        var publicText = item.Label+" "+item.Outcome;
        bool Common(string words) => words.Contains(item.Detail,StringComparison.OrdinalIgnoreCase);
        return Common(publicText) && publicText.Contains(item.Quote,StringComparison.OrdinalIgnoreCase) &&
            !Shared(item.Detail,scene,choice,later) &&
            !later.Choices.Any(c => StudioSource.Key(c.Label) == StudioSource.Key(item.Label)) &&
            !publicText.Contains(item.Motivation,StringComparison.OrdinalIgnoreCase) &&
            !publicText.Contains(item.Cost,StringComparison.OrdinalIgnoreCase) &&
            !setting.ExcludedTerms.Any(t => publicText.Contains(t,StringComparison.OrdinalIgnoreCase));
    }
}
