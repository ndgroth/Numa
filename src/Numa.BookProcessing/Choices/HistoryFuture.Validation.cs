using Numa.Core;

namespace Numa.BookStudio;

internal static partial class AlternativeHistories
{
    internal const int FutureLimit = 8;
    internal const int SuffixLimit = 12;
    private sealed record FutureContext(ChapterPlan[] Chapters,ChapterPlan[] Tail,AdaptedScene[] Sites,
        StudioEvidence[] Lost,string Stamp);

    private static FutureContext? FutureSites(StudioDraft draft,ImportedBook source,AlternativeHistory path,CancellationToken token)
    {
        if (draft.Literary == null) return null;
        var route = draft.Scenes.Where(s => s.Viewpoint == path.Viewpoint).OrderBy(s => s.Order).ToArray();
        var origin = route.FirstOrDefault(s => s.Order == path.OriginOrder);
        if (origin == null || !KnownSite(origin) ||
            !route.Any(s=>s.Order>origin.Order && s.Chapter==path.LaterChapter)) return null;
        var sourceRows = CausalReading.Observations(draft).Where(o => o.Basis=="source" && o.Kind!="belief")
            .ToLookup(o => o.Evidence);
        var causes = UniqueCauses(VerifiedDevelopments(draft,sourceRows),sourceRows,path);
        // An editorial comparison, disclosure or competing explanation
        // does not give the engine permission to erase a later event.
        if (causes.Length == 0) return null;
        var lost = DescendantCauses(path.Later,causes).Keys.Prepend(path.Later).ToArray();
        var siteRows = route.Where(s => s.Chapter > path.LaterChapter).Take(SuffixLimit+1).ToArray();
        if (siteRows.Length == 0) return null;
        var byChapter = PlanChapters(draft,source,path,token).ToDictionary(p => p.Chapter);
        var chain = new List<ChapterPlan>();
        foreach (var scene in siteRows)
        {
            token.ThrowIfCancellationRequested();
            if (chain.Count == SuffixLimit || !byChapter.TryGetValue(scene.Chapter,out var chapter) ||
                chapter.Order != scene.Order || chapter.Treatment is not ("preserve" or "replace") ||
                chapter.Evidence == null || !SameSite(origin,scene) || chapter.Travel != null ||
                chapter.Treatment=="replace" && !lost.Contains(chapter.Evidence) ||
                chain.Count > 0 && chain[^1].Chapter >= scene.Chapter) break;
            chain.Add(chapter);
        }
        // Never skip an unknown encounter to reach a convenient later chapter.
        if (chain.Count == 0) return null;
        var sites = siteRows.Take(chain.Count).ToArray();
        int lastAffected = chain.FindLastIndex(c => c.Treatment=="replace");
        int boundary = Math.Max(1,lastAffected+1);
        // The next chapter can resume narration. A gap in coverage of the
        // remaining sections disqualifies this destination.
        bool complete=false;
        var lostText=lost.Select(e=>StudioSource.Key(e.Quote)).Where(s=>s.Length>=12).ToArray();
        while (chain.Count==siteRows.Length && boundary<chain.Count && boundary<=FutureLimit)
        {
            int resume=chain[boundary].Chapter;
            if (source.Chapters.Where(c=>c.Number>=resume).Select(c=>c.Number)
                    .SequenceEqual(chain.Skip(boundary).Select(c=>c.Chapter)) &&
                lost.All(e => sourceRows[e].All(o => o.Chapter < resume)) &&
                !path.Dependencies.Any(e => sourceRows[e].Any(o => o.Chapter >= resume)) &&
                sites.Skip(boundary).All(s => IsIndependentReturn(s) && !ReturnWords(s).Select(StudioSource.Key)
                    .Any(text=>lostText.Any(quote=>text.Contains(quote,StringComparison.Ordinal)))))
            {
                complete=true;
                if (boundary+1<chain.Count && boundary<FutureLimit) boundary++;
                break;
            }
            boundary++;
        }
        if (!complete) boundary = Math.Min(chain.Count,FutureLimit);
        var steps = chain.Take(boundary).ToArray();
        var tail = complete ? chain.Skip(boundary).ToArray() : [];
        var stamp = ManuscriptCast.Hash(new { source.Sha256,path.Fingerprint, continuation=path.Continuation?.Fingerprint,
            steps,tail,lost,sites=sites.Select(s => new { s.Order,s.Chapter,s.Location,s.PlaceId,s.Passage,
                s.Choices,s.Exploration,s.AdditionalExploration }) });
        return new(steps,tail,sites,lost,stamp);
    }

    private static IEnumerable<string> ReturnWords(AdaptedScene scene)
    {
        yield return scene.Title;
        yield return scene.Passage;
        foreach (var choice in scene.Choices)
        {
            yield return choice.Label;
            yield return choice.Outcome;
            yield return choice.Knowledge;
            yield return choice.CallbackLabel;
            yield return choice.CallbackOutcome;
        }
        foreach (var extra in new[]{scene.Exploration,scene.AdditionalExploration}.OfType<PreparedExploration>())
            foreach (var word in Words(extra.Opening).Concat(Words(extra.Followup))) yield return word;
    }

    private static bool IsIndependentReturn(AdaptedScene s) =>
        s.World == null && s.InterventionAfter == null && s.SourceContext != null &&
        s.Choices.Count is >0 and <=6 && s.Choices.All(c => c.TargetOrder==null && c.CallbackTarget==null &&
            c.Handoff==null && c.CallbackHandoff==null && c.Exchange==null &&
            c.Requires.Count==0 && c.Forbids.Count==0 && c.SituationRequires is not { Count:>0 } &&
            c.ArcRequires.Count==0 && c.Held==null && c.Object==null && c.KnowledgeRequires==null &&
            c.BeliefRequires==null && c.MessageRequires==null && c.TeamRequires==null &&
            c.EmotionalReaction==null && c.Account==null && c.Timing==null &&
            c.Team==null && c.Message==null && c.Document==null && c.DisclosureRequires==null &&
            c.Method==null && c.Inspection==null && c.Carrier==null && c.Discretion==null &&
            c.Episode==null && c.Forecast==null && c.RelationshipTo==null && c.AlternateEnding==null &&
            c.ArcChanges.Count==0 && c.SituationChanges is not { Count:>0 }) &&
        s.SituationEvidence is not { Count:>0 } && s.EncounterId==null &&
        s.SituationChanges is not { Count:>0 } && s.LocationClaims.Count==0 && s.Possessions.Count==0 &&
        s.Exploration is not { IsValid:false } && s.AdditionalExploration is not { IsValid:false };

    private static string FutureStamp(FutureContext context,HistoryFuture future)
    {
        var plan=new { context.Stamp,future.Version,future.Continue,future.Encounters,
            future.Ending,future.Return,future.Reaction };
        return future.Version==1 ? ManuscriptCast.Hash(plan) : ManuscriptCast.Hash(new { plan,future.PursuitEnding });
    }

    internal static bool KnownFuture(HistoryFuture future) => future is
        { Version:1,PursuitEnding:null } or { Version:2,PursuitEnding:not null };

    private static bool ValidFuture(StudioDraft draft,ImportedBook source,AlternativeHistory path,HistoryFuture future)
    {
        if (!KnownFuture(future) || !Turn(future.Continue) || !End(future.Ending) ||
            future.Encounters is not { Count:>0 and <=FutureLimit } ||
            FutureSites(draft,source,path,default) is not {} context ||
            context.Chapters.Length != future.Encounters.Count || future.Fingerprint != FutureStamp(context,future) ||
            future.Reaction != null && !HistoryReactions.Valid(draft,path,future.Reaction)) return false;
        try { CheckFuture(path,context,future); return true; }
        catch (InvalidDataException) { return false; }
    }

    private static void CheckFuture(AlternativeHistory path,FutureContext context,HistoryFuture future)
    {
        const string invalid="The changed history needs a coherent, verified continuation.";
        Require(Turn(future.Continue) && End(future.Ending) &&
            future.Encounters.Count == context.Chapters.Length,invalid);
        var story=path.Story;
        var endings = new[] { story.Close,story.Fulfil,story.Combine,path.Continuation?.Settle,path.Continuation?.Recall }
            .OfType<CitedEnding>().ToArray();
        var existing=endings.Select(e => e.Label).Concat(path.Continuation?.CarryOn is {} more
            ? more.Aliases.Append(more.Label) : []).Select(StoryEngine.MatchText).ToHashSet();
        Require(!future.Continue.Aliases.Append(future.Continue.Label).Any(a=>existing.Contains(StoryEngine.MatchText(a))) &&
            endings.All(e => StudioSource.Key(e.Passage)!=StudioSource.Key(future.Ending.Passage) &&
                StudioSource.Key(e.Outcome)!=StudioSource.Key(future.Ending.Outcome)),invalid);

        var forbidden=context.Lost.Select(e=>StudioSource.Key(e.Quote)).Append(StudioSource.Key(story.Dependency))
            .Concat(context.Chapters.Where(c=>c.Treatment=="replace").Select(c=>StudioSource.Key(c.Passage!)))
            .Where(s=>s.Length>=12).ToHashSet();
        var all = context.Chapters.Concat(context.Tail).ToArray();
        void Check(IEnumerable<string> words,int through)
        {
            var later=all.Where(c=>c.Chapter>through).Select(c=>StudioSource.Key(c.Evidence!.Quote))
                .Where(s=>s.Length>=12).ToArray();
            foreach (var text in words)
            {
                var value=StudioSource.Key(text);
                Require(!forbidden.Any(s=>value.Contains(s,StringComparison.Ordinal)) &&
                    !later.Any(s=>value.Contains(s,StringComparison.Ordinal)),invalid);
            }
        }
        Check(Words(future.Continue),path.LaterChapter);

        for (int i=0;i<future.Encounters.Count;i++)
        {
            var row=future.Encounters[i];
            var expected=context.Chapters[i];
            if (row==null || row.Order!=expected.Order || row.Chapter!=expected.Chapter ||
                row.Treatment!=expected.Treatment || row.Evidence!=expected.Evidence ||
                (i+1==future.Encounters.Count ? row.Forward!=null : !Turn(row.Forward)))
                throw new InvalidDataException(invalid);
            if (row.Treatment=="preserve")
                Require(row.Title==expected.Title && row.Passage==expected.Passage && row.PursuedPassage==null,invalid);
            else
            {
                Require(Short(row.Title,140) && Short(row.Passage,780) && Short(row.PursuedPassage,780) &&
                    StudioSource.Key(row.Passage)!=StudioSource.Key(row.PursuedPassage!) &&
                    StudioSource.Key(row.Passage)!=StudioSource.Key(expected.Passage!) &&
                    StudioSource.Key(row.PursuedPassage!)!=StudioSource.Key(expected.Passage!),invalid);
                Check([row.PursuedPassage!],row.Chapter);
            }
            Check([row.Title,row.Passage],row.Chapter);
            if (row.Forward!=null) Check(Words(row.Forward),row.Chapter);
        }
        int last=future.Encounters[^1].Chapter;
        var ending=future.Ending;
        Check([ending.Label,ending.Outcome,ending.Title,ending.Passage],last);
        if (future.PursuitEnding is {} earned)
        {
            Require(End(earned) && context.Chapters.Any(c=>c.Treatment=="replace") &&
                endings.Append(ending).All(e=>StoryEngine.MatchText(earned.Label)!=StoryEngine.MatchText(e.Label) &&
                    StudioSource.Key(earned.Outcome)!=StudioSource.Key(e.Outcome) &&
                    StudioSource.Key(earned.Passage)!=StudioSource.Key(e.Passage)),invalid);
            Check([earned.Label,earned.Outcome,earned.Title,earned.Passage],last);
        }
        if (future.Return is {} back)
        {
            Require(context.Tail.Length>0 && back.Order==context.Tail[0].Order &&
                back.Chapter==context.Tail[0].Chapter && back.Evidence==context.Tail[0].Evidence &&
                Turn(back.Action) && Short(back.Reason,300) &&
                !back.Action.Aliases.Append(back.Action.Label).Any(a => StoryEngine.MatchText(a)==StoryEngine.MatchText(ending.Label) ||
                    future.PursuitEnding is {} extra && StoryEngine.MatchText(a)==StoryEngine.MatchText(extra.Label)) &&
                StudioSource.Key(back.Action.Passage)!=StudioSource.Key(ending.Outcome),invalid);
            Check(Words(back.Action),last);
        }
    }
}
