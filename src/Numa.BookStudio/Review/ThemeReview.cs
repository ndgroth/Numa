using Numa.Core;
using Numa.BookStudio.Pages;

namespace Numa.BookStudio;

// Editorial projections only. A matching trait, approval, compiled rule and
// witnessed turn each require a different source of evidence.
internal sealed class ThemeReview
{
    internal sealed record Period(int Index,CastRelationship Record,ApprovedResponse[] Approvals);
    private readonly CastRelationshipReport? relationships;
    private readonly StudioDraft? draft;
    private readonly BookEdition? book;
    private readonly Dictionary<string,ResponseTrial> trials;
    private readonly Dictionary<string,CharacterResponse> rules;
    internal SpecialistStudy? Study { get; }
    internal int Authored => relationships?.Records.Count ?? 0;
    internal int Imported => relationships?.Psychology?.Count ?? 0;
    internal int? Approved => draft?.ApprovedResponses.Count;
    internal int? Compiled => book==null ? null : rules.Count;
    internal int Tested => trials.Count;
    internal int Observed => trials.Values.Count(t=>t.Status=="observed");
    internal int Opportunities => trials.Values.Count(t=>t.Opportunity);
    internal int Recalls => rules.Values.Count(r=>r.Recall!=null);
    internal int PlayedRecalls => trials.Values.Count(t=>t.RecallPlayed);
    internal int Wearables { get; }
    internal IReadOnlyList<WardrobeReference> WardrobeNotes { get; init; }=[];
    internal IEnumerable<string> MaterialConflicts(CancellationToken token) =>
        book==null ? [] : MaterialRegister.Conflicts(book,WardrobeNotes,token);
    internal int Participation { get; }
    internal IReadOnlyList<ExpansionSite> Expansions { get; }
    internal ThematicSite[] Index { get; }
    internal CharacterAttitude[] Attitudes { get; }
    internal IReadOnlyList<ThemeAnnotation> Annotations { get; init; }=[];
    internal ThematicWalk? Walk { get; set; }
    internal int? SelectedChapter { get; set; }
    internal int? ChapterOf(WardrobeReference note) => book?.FindScene(note.SceneId)?.Chapter;
    internal ILookup<CastRelationship,Scene> Sites { get; }
    internal string? Member { get; }
    internal string[] Members { get; }
    internal Period[] Periods { get; }
    internal string[] Traits { get; }
    internal TraitComparison? Comparison { get; private set; }
    internal void Compare(string? first,string? second,string? row,string? column)
    {
        if (first!=null && second!=null && first!=second && Traits.Contains(first) && Traits.Contains(second))
            Comparison=new(Periods,first,second,row,column);
    }
    internal IReadOnlyList<string> Findings => relationships?.Findings ?? [];
    internal int Missing => Periods.Count(p=>p.Approvals.Length==0 && p.Record.ActorId!=p.Record.SubjectId);
    internal ThemeReview(CastRelationshipReport? relationships,StudioDraft? draft,ImportedBook? source,
        BookEdition? book,ResponseCoverage? coverage,string? member,CastIdentityReview? identities=null,
        CancellationToken token=default)
    {
        this.relationships=relationships;
        this.book=book;
        Index=book==null ? [] : ThematicSite.Index(book,token);
        Expansions=book==null ? [] : ExpansionAssessment.Inspect(book,draft,token);
        this.draft=draft;
        var cast=identities ?? draft?.CastIdentities;
        Attitudes=CharacterAttitude.Read(relationships,cast,Index,token);
        Sites=(book!=null && relationships!=null && cast is {Version:1}
            ? RelationshipOpportunity.Find(book,cast,relationships,token) : [])
            .ToLookup(s=>s.Period,s=>s.Scene);
        rules=(book?.Responses ?? []).ToDictionary(r=>r.Id);
        trials=coverage is {Version:1} && coverage.Compiled==rules.Count
            ? coverage.Trials.Where(t=>rules.ContainsKey(t.Id)).ToDictionary(t=>t.Id) : [];
        if (draft?.ThemeStudy!=null && source!=null && LiterarySpecialists.ThemesValid(draft,source))
            Study=draft.ThemeStudy;
        var records=relationships?.Records ?? [];
        Members=records.SelectMany(r=>new[]{r.Actor,r.Subject}).Concat(relationships?.Psychology?.Keys ?? [])
            .Concat(Attitudes.Select(a=>a.To))
            .Distinct().Order().ToArray();
        Member=member!=null && Members.Contains(member) ? member : null;
        var approved=(draft?.ApprovedResponses ?? []).ToLookup(r=>(r.ActorId,r.SubjectId,r.Period,r.SourceSha256));
        Periods=records.Select((r,i)=>new Period(i,r,r.SubjectId==null ? [] :
            approved[(r.ActorId,r.SubjectId,r.Period,r.SourceSha256)].ToArray()))
            .Where(p=>Member==null || p.Record.Actor==Member || p.Record.Subject==Member)
            .OrderBy(p=>p.Record.Actor).ThenBy(p=>p.Record.Subject)
            .ThenBy(p=>p.Record.FromChapter ?? p.Record.CitedChapters.FirstOrDefault()).ToArray();
        Traits=Periods.SelectMany(p=>p.Record.Levels.Keys).Distinct(StringComparer.Ordinal)
            .OrderBy(t=>t,StringComparer.Ordinal).Take(128).ToArray();
        Wearables=(book?.Scenes ?? []).SelectMany(s=>s.World?.Body?.Wardrobe ?? []).DistinctBy(w=>w.Key).Count();
        Participation=(book?.Scenes ?? []).Sum(s=>s.Actions.Count(a=>a.Participation!=null || a.ParticipationRequires!=null));
    }

    private static string Label(string key) => RelationshipsModel.TraitName(key);
    internal string Result(ApprovedResponse a)
    {
        if (!rules.TryGetValue(a.Id,out var rule) || rule.Passage!=a.Passage || rule.ActorId!=a.Effect.ActorRole ||
            rule.SubjectId!=a.Effect.SubjectRole) return "Approved · no matching build";
        if (!trials.TryGetValue(a.Id,out var trial)) return "Compiled · untested";
        if (trial.RecallPlayed) return "Reply and later recollection played and reloaded";
        return trial.Status=="observed" ? trial.Opportunity ? "Reply and follow-up played" : "Reply played and reloaded" :
            "Compiled · "+trial.Status;
    }

    internal IEnumerable<ReviewEntry> Entries(CancellationToken token)
    {
        if (Comparison==null && Member==null)
        foreach(var site in Expansions.Where(s=>s.Status!=ExpansionStatus.Unmarked))
        {
            token.ThrowIfCancellationRequested();
            yield return new(site.Action?.Label ?? site.Scene.Title,"Expansion review · "+site.Status,Summary:site.Reason)
            {
                Chapters=[site.Scene.Chapter], CompareEncounter=site.Scene,
                Edit=site.DraftIndex is int index ? new("scene",index) : null,
                Fields=[new("Viewpoint",site.Scene.ViewpointName),new("Chapter",site.Scene.Chapter.ToString()),
                    new("Approved cue",site.Action==null ? site.Scene.Expansion?.Cue : site.Action.Expansion?.Cue)]
            };
        }
        if (Comparison==null && Member==null && draft!=null)
        foreach (var scene in draft.Scenes.Where(s=>s.Direction!=null))
        {
            token.ThrowIfCancellationRequested();
            var direction=scene.Direction!;
            yield return new(scene.Title,"Scene direction · Private editorial brief",Summary:direction.Style.Cue)
            {
                Fields=[..direction.Notes.Select(p=>new ReviewField(p.Key,p.Value)),
                    ..direction.Style.Techniques.Select(p=>new ReviewField("Public technique · "+p.Key,p.Value))],
                Evidence=[new("Source",direction.Evidence.Quote,direction.Evidence.ParagraphId)]
            };
        }
        if (Comparison==null && Member==null && book!=null)
        foreach (var note in WardrobeNotes.Where(n=>n.Echo!=null).OrderBy(ChapterOf))
        {
            token.ThrowIfCancellationRequested();
            var link=note.Echo!;
            var before=book.FindScene(link.EarlierScene)!;
            var after=book.FindScene(note.SceneId)!;
            yield return new($"Ch. {before.Chapter} → {after.Chapter} · {note.Article.Name}",
                "Material comparison · "+link.Relation,Summary:link.Reading)
            {
                Chapters=[before.Chapter,after.Chapter],
                Fields=[new("Competing interpretation",link.Alternative),new("Later use",note.Use),
                    new("Editorial proposal","No gameplay or character knowledge granted.")],
                Evidence=[new("Earlier · "+before.ViewpointName,link.EarlierEvidence,Chapter:before.Chapter),
                    new("Later · "+after.ViewpointName,note.Article.Evidence,Chapter:after.Chapter)]
            };
        }
        if (Comparison==null && Member==null && book!=null)
        foreach (var article in WardrobeNotes.GroupBy(n=>n.Article.Key))
        {
            token.ThrowIfCancellationRequested();
            var first=article.First().Article;
            var moments=article.Select(n=>(Note:n,Scene:book.FindScene(n.SceneId)!)).OrderBy(t=>t.Scene.Chapter)
                .ThenBy(t=>t.Scene.Passage.IndexOf(t.Note.Article.Evidence,StringComparison.Ordinal)).ToArray();
            yield return new(first.Name,article.First().Unlinked ? "Unlinked material observation" :
                article.First().ByClass ? "Article class · "+first.Category+" · "+moments.Length+" observations" :
                "Proposed wardrobe reference · "+moments.Length+" observations",
                Summary:string.Join(" · ",moments.Select(m=>$"Ch. {m.Scene.Chapter} {m.Note.Use}")))
            {
                Chapters=moments.Select(m=>m.Scene.Chapter),
                Fields=[new("Material",first.Material),new("Heel height",Measure(first.HeelMm)),
                    new("Platform",Measure(first.PlatformMm)),new("Effective rise",Measure(first.EffectiveRiseMm)),
                    ..(first.Traits ?? new Dictionary<string,string>()).Select(t=>new ReviewField(t.Key,t.Value)),
                    ..moments.Where(m=>m.Note.Signal!=null).Select(m=>new ReviewField(
                        $"Ch. {m.Scene.Chapter} · {m.Note.Signal!.Sense} cue",m.Note.Signal.Cue)),
                    ..moments.Select(m=>new ReviewField($"Ch. {m.Scene.Chapter} · {m.Scene.ViewpointName} · {m.Note.Use}",m.Note.Context))],
                Evidence=moments.Select(m=>new ReviewCitation(m.Note.Basis,m.Note.Article.Evidence,Chapter:m.Scene.Chapter))
            };
        }
        if (Comparison==null && relationships?.Psychology is {} notes)
        foreach (var (name,aspects) in notes.Where(pair=>pair.Key==Member))
            yield return new(name,"Author’s private psychology profile")
            {
                Fields=aspects.Select(a=>new ReviewField(Label(a.Name)+(a.Target==null ? "" : " · "+a.Target),a.Text)).ToArray()
            };
        if (Comparison==null)
        foreach (var link in Attitudes.Where(a=>Member==null || Member==a.From || Member==a.To))
        {
            token.ThrowIfCancellationRequested();
            yield return new($"{link.From} → {link.To}","Directed attitude · Private authoring profile",Summary:link.Text)
            {
                Chapters=link.ParallelChapters.Concat(link.Encounters.Select(s=>s.Chapter)).Distinct(),
                Fields=[new("Other direction",link.Reverse ?? "No corresponding entry"),
                    new("Recognition in the original story",link.Disclosure?.RecognitionChapter?.ToString()),
                    new("Acknowledgement in the original story",link.Disclosure?.AcknowledgementChapter?.ToString()),
                    new("Chapters with choices on both routes",string.Join(", ",link.ParallelChapters.Take(32))),
                    new("Present together on the receiving character’s route",
                        string.Join(", ",link.Encounters.Select(s=>s.Chapter).Distinct().Take(32)))],
                CompareEncounter=link.Encounters.FirstOrDefault()
            };
        }
        if (Comparison==null && Member==null && book!=null)
        foreach (var row in Annotations)
        {
            var at=book.FindScene(row.Site.SceneId)!;
            yield return new($"Ch. {row.Chapter} · {row.Focus}","Chapter interpretation · Editorial proposal",Summary:row.Reading)
            {
                Chapters=[row.Chapter],CompareEncounter=at,
                Fields=[new("Viewpoint",at.ViewpointName),new("Decision",at.Actions.Single(a=>a.Id==row.Site.ActionId).Label),
                    new("Competing explanation",row.Alternative),new("Check in play",row.Question)],
                Evidence=[new("Passage",row.Site.Quote,Chapter:row.Chapter),new("Authored outcome",row.OutcomeCue)]
            };
        }
        var review=relationships!=null && draft?.CastIdentities!=null ? new ResponseReview(relationships) : null;
        var inspected=0;
        foreach (var period in Periods)
        {
            token.ThrowIfCancellationRequested();
            var r=period.Record;
            if (Comparison?.Includes(r)==false) continue;
            var usable=r.ActorId!=r.SubjectId && r.SubjectId!=null && r.ConflictingRegisterEntry==null &&
                r.CitedChapters.Count>0 && r.Levels.Values.Any(level=>ResponseReview.Strength(level)>0);
            string? sites=null;
            if (Sites.Contains(r))
                sites="Co-present in chapters "+string.Join(", ",Sites[r].Select(s=>s.Chapter).Distinct().Take(12))+
                    ". Verify the choice and sightlines in play.";
            else if (usable && review!=null && Member==r.Actor && period.Approvals.Length==0 && inspected++<8)
            {
                var possible=review.Sites(draft!,r).Where(s=>s.InPeriod).Select(s=>s.Chapter).Distinct().Take(10).ToArray();
                sites=possible.Length==0 ? "No matching authored choice" :
                    "Review chapters "+string.Join(", ",possible)+". Presence and observation still need verification.";
            }
            yield return new($"{r.Actor} → {r.Subject}","Author profile · "+r.Period,Summary:r.MotiveAndLimits)
            {
                Relationship=usable ? period.Index : null,
                CompareEncounter=Sites[r].FirstOrDefault(),
                Chapters=r.CitedChapters,
                Fields=[new("Source",r.SourcePath+"#"+r.Section), new("Author’s suggestion",r.Response),
                    new("Review",sites ?? (r.ConflictingRegisterEntry!=null ? "Conflicting register" : null)),
                    ..r.Levels.Select(pair=>new ReviewField(Label(pair.Key),pair.Value))],
                Evidence=r.CitedChapters.Take(12).Select(n=>new ReviewCitation("Profile citation",Chapter:n)),
                PlannedPaths=period.Approvals.Take(8).Select(a=>new ReviewedPath(a.EffectLabel,[
                    new("Observed action",a.CauseLabel),new("Trait",Label(a.Trait)),new("Reply",a.Passage),
                    new("Later choice",a.Opportunity?.Label),new("Correction",a.Repair?.Label),
                    new("Later cue",a.Recall?.Cue),new("Recollection",a.Recall?.Label)],Result(a))).ToArray()
            };
        }
        if (Member!=null || Comparison!=null) yield break;
        if (Study!=null)
        foreach (var f in Study.Findings)
        {
            var assignment=Study.Assignments?.FirstOrDefault(a=>a.Area==f.Area && a.EarlierChapter==f.EarlierChapter && a.Chapter==f.Chapter);
            yield return new(LiterarySpecialists.ThemeAreas.First(t=>t.Id==f.Area).Label,
                "Private AI interpretation · "+f.Decision,Summary:f.Interpretation)
            {
                Chapters=[f.EarlierChapter,f.Chapter],
                Fields=[new("Question",LiterarySpecialists.ThemeQuestion(f.Area)),
                    new("First reading",f.Assessment is {} a ? $"{a.Proposal.Subject} · {a.Proposal.Position} · {a.Proposal.Cue}" : null),
                    new("Independent reading",f.Assessment is {} b ? $"{b.Review.Subject} · {b.Review.Position} · {b.Review.Cue}" : null),
                    new("Alternative",f.Alternative),new("Review",f.Reason),
                    new("Earlier observer",assignment?.Pair?.EarlierObserver),new("Later observer",assignment?.Pair?.LaterObserver)],
                Evidence=[new("Earlier",f.Earlier.Quote,f.Earlier.ParagraphId,f.EarlierChapter),
                    new("Later",f.Later.Quote,f.Later.ParagraphId,f.Chapter)]
            };
        }
        foreach (var scene in book?.Scenes ?? [])
        {
            token.ThrowIfCancellationRequested();
            if (scene.ContentNotice is {} advisory)
                yield return new(scene.Title,"Public content notice",Summary:advisory.Text)
                {
                    Chapters=[scene.Chapter], Fields=[new("Intensity",advisory.Intensity.ToString()),
                        new("Language",advisory.Language.ToString()),new("Explicit detail",advisory.Detail.ToString())]
                };
            if (scene.World?.Body is {Wardrobe:{} articles} body)
                foreach (var w in articles)
                    yield return new(w.Name,"Wearable · "+scene.ViewpointName,Summary:w.Evidence)
                    {
                        Chapters=[scene.Chapter],Fields=[new("Material",w.Material),
                            new("Appearance and movement",WearableReview.Describe(w,body.Demands,
                                id=>scene.Actions.FirstOrDefault(a=>a.Id==id)?.Label ?? id)),
                            new("Observer’s association",w.Association?.Text),new("Sound",w.Sound?.Text)]
                    };
            foreach (var a in scene.Actions)
            {
                if ((a.Participation?.Scope ?? a.ParticipationRequires?.Scope) is not {} scope) continue;
                yield return new(a.Label,"Participation · "+scene.ViewpointName,Summary:scope.Activity)
                {
                    Chapters=[scene.Chapter],Fields=[new("Other participant",scene.People.FirstOrDefault(p=>p.Id==scope.PartnerId)?.Name),
                        new("Circumstances",scope.Circumstances),new("Decision",a.Participation?.Kind),
                        new("Agreed stages",a.Participation?.Stages is { } steps ? string.Join(" → ",steps) : null),
                        new("Current stage",a.Participation?.Stage),
                        new("Stage lead",a.Participation?.Leads),
                        new("Voluntary roles",a.Participation?.Roles is { } pair ?
                            $"{pair.ViewpointRole} · {pair.PartnerRole}" : null),
                        new("Limit",a.Participation?.Roles?.Limit),new("Stop phrase",a.Participation?.Roles?.StopSignal),
                        new("Agreed audience",a.Participation?.Stages != null ?
                            a.Participation.Witnesses is {Count:>0} observers ? string.Join(", ",
                                scene.People.Where(p=>observers.Contains(p.Id)).Select(p=>p.Name)) : "Private" : null),
                        new("Requires",a.ParticipationRequires?.Kind),new("Evidence",a.Participation?.Evidence),
                        new("Other participant’s words",a.Participation?.PartnerEvidence)]
                };
            }
        }
        foreach (var response in rules.Values)
            yield return new(response.Passage,"Compiled response",Summary:trials.GetValueOrDefault(response.Id)?.Status ?? "Untested")
            {
                Chapters=[book!.FindScene(response.Cause.SceneId)!.Chapter,book.FindScene(response.Effect.SceneId)!.Chapter,
                    ..response.Recall==null ? Array.Empty<int>() : new[]{book.FindScene(response.Recall.SceneId)!.Chapter}],
                Fields=[new("Cause",Action(response.Cause)),new("Reply to",Action(response.Effect)),
                    new("Opportunity",response.Opportunity is {} offer ? Action(offer) : null),
                    new("Later encounter",response.DevelopmentPlan?.Cue),
                    new("Possible initiative",response.DevelopmentPlan?.Pursue.Action),
                    new("Possible restraint",response.DevelopmentPlan?.Reconsider.Action),
                    new("Mixed response",response.DevelopmentPlan?.Compromise?.Action),
                    new("Desire cue",response.DevelopmentPlan?.Context?.Desire?.Cue),
                    new("Inhibition cue",response.DevelopmentPlan?.Context?.Inhibition?.Cue),
                    new("Source of authority",response.DevelopmentPlan?.Context?.Power?.Source),
                    new("Authority cue",response.DevelopmentPlan?.Context?.Power?.Cue),
                    new("Decision after initiative",response.DevelopmentPlan?.Pursue.Recall.Label),
                    new("Decision after restraint",response.DevelopmentPlan?.Reconsider.Recall.Label),
                    new("Later cue",response.Recall?.Cue),new("Recollection",response.Recall?.Label)]
            };
        string Action(StoryTrigger key) => book!.FindScene(key.SceneId)!.Actions.First(a=>a.Id==key.ActionId).Label;
        static string? Measure(decimal? n)=>n==null ? null : $"{n} mm";
    }
}
