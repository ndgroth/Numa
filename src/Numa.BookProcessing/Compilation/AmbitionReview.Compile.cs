using Numa.Core;

namespace Numa.BookStudio;

internal static partial class AmbitionReview
{
    internal static string Competition(AmbitionPlan plan) => "ambition."+ManuscriptCast.Hash(plan)[..24];

    internal static void Compile(BookEdition book,StudioDraft draft)
    {
        if (draft.Ambitions is not { Plans.Count:>0 } review) return;
        var scenes=book.Scenes.ToDictionary(s=>s.Id);
        foreach (var study in Segments(review))
        foreach (var plan in study.Plans)
        {
            var route=draft.Scenes.Where(s=>s.Viewpoint==plan.Viewpoint).OrderBy(s=>s.Order).ToArray();
            Scene Site(int order) => scenes[EditionCompiler.RouteSceneId(plan.Viewpoint,Array.FindIndex(route,s=>s.Order==order))];
            var opening=Site(plan.Order);
            var later=Site(plan.LaterOrder);
            var id=Competition(plan);
            var previous=study.Development!=null && plan==study.Plans[1] ? Competition(study.Plans[0]) : null;
            var signal=id+".signalled";
            var followed=id+".followed";
            foreach (var flag in new[]{signal,followed})
                book.Facts.Add(new() { Id=flag,Kind="event",Label=plan.Resource,ReaderVisible=false,KnownTo=[plan.Viewpoint] });

            BindSide(plan.First,plan.Second,"first",plan.Delay);
            BindSide(plan.Second,plan.First,"second",plan.Delay+1);
            if (study.Circle is {} circle && plan==study.Plans[1])
            {
                var prior=study.Plans[0];
                book.EventRules.Add(new(id+".report",null,circle.WitnessId,opening.Id,prior.Resource)
                {
                    Delay=1,Permanent=true,OnEntry=[opening.Id],Topic=prior.Resource,Evidence=circle.Report.Quote,
                    Initiative=new(10)
                    {
                        Relay=new(circle.ListenerId) { Circle=new(Competition(prior),id) }
                    }
                });
            }
            void BindSide(AmbitionSide side,AmbitionSide other,string key,int delay)
            {
                var group=id+"."+key;
                var encourage=new StoryTrigger(opening.Id,group+".encourage");
                var follow=new StoryTrigger(later.Id,group+".follow");
                opening.Actions.Add(Move(side.Encourage,encourage,signal,side.Encourage.Passage));
                later.Actions.Add(Move(side.Followup,follow,followed,null));
                Add("claim",side.Claim,10,true);
                Add("help",side.Assist,8,false);
                Add("withdraw",side.Withdraw,5,false);

                void Add(string method,string visible,int weight,bool wins)
                {
                    List<EventDiscovery> observations=[new(opening.Id,visible) { Sense="sight" }];
                    if (wins) observations.Add(new(later.Id,side.Trace) { Sense="sight" });
                    book.EventRules.Add(new(group+"."+method,null,side.ActorId,opening.Id,plan.Resource)
                    {
                        PlanId=group,Topic=plan.Resource,Evidence=side.Evidence.Quote,
                        Delay=delay,Permanent=true,OnEntry=[opening.Id],Witnesses=[other.ActorId],
                        Discoveries=observations,
                        Initiative=new(weight)
                        {
                            Ambition=new(id,other.ActorId,method,encourage,wins?follow:null)
                                { PreviousCompetition=previous }
                        }
                    });
                }
            }

            StoryAction Move(PreparedTurn turn,StoryTrigger trigger,string marker,string? witness) => new()
            {
                Id=trigger.ActionId,Label=turn.Label,Aliases=turn.Aliases,Passage=turn.Passage,
                Topic=plan.Resource,WitnessSummary=witness,Add=[marker],Forbids=[marker]
            };
        }
    }

    // Test the actual compiled rules before making these optional interactions
    // part of the book. Each plan can be rejected without losing another plan.
    internal static StudioDraft Rehearse(StudioDraft draft,ImportedBook source,IReadOnlyList<string> roles,
        CancellationToken token)
    {
        var proposed=draft.Ambitions!;
        if (Works(proposed)) return draft;
        var retained=new List<AmbitionStudy>();
        var parts=Segments(proposed);
        foreach (var part in parts)
        {
            if (parts.Count>1 && Works(Combine(source,[..retained,part])))
            {
                retained.Add(part);
                continue;
            }
            if (part.Plans.Count<2) continue;
            var first=Bind(source,[part.Plans[0]]);
            if (Works(Combine(source,[..retained,first]))) retained.Add(first);
            else if (part.Version==Version)
            {
                var other=Bind(source,[part.Plans[1]]);
                if (Works(Combine(source,[..retained,other]))) retained.Add(other);
            }
        }
        return draft with { Ambitions=retained.Count==0 ? null : Combine(source,retained) };

        bool Works(AmbitionStudy study)
        {
            token.ThrowIfCancellationRequested();
            var trial=draft with { Ambitions=study };
            return ConsequenceEditing.TryCompile(trial,source,roles,token) is {} package &&
                Measure(package,trial,token) is {} report && Verified(study,report);
        }
    }

    private static bool Verified(AmbitionStudy study,AmbitionCoverage report) =>
        report.Verified==study.Plans.Count &&
        (study.Development==null || report.Development?.Verified==true) &&
        (study.Circle==null || report.Circle?.Verified==true) &&
        (study.Segments==null || report.Network?.Verified==true &&
            study.Segments.Zip(report.Segments!).All(p=>Verified(p.First,p.Second)));
}
