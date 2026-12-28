using Numa.Core;

namespace Numa.BookStudio.Pages;

// Keep the order of the other approvals stable. The compiler binds each
// later choice to the position of its rule within this one scene.
internal static class ExchangeEdit
{
    internal static bool Affects(StudioDraft draft,AdaptedScene scene) =>
        draft.Exchanges?.Any(x=>x.Viewpoint==scene.Viewpoint &&
            (x.Order==scene.Order || x.LaterOrder==scene.Order ||
             x.FollowThrough?.DestinationOrder==scene.Order || x.FollowThrough?.SummonOrder==scene.Order ||
             x.FollowThrough?.Steps?.Any(s=>s.Order==scene.Order)==true))==true;

    internal static IEnumerable<CastProfile> Partners(StudioDraft draft,AdaptedScene scene) =>
        draft.Cast.Where(c=>c.Id!=scene.Viewpoint && scene.Present.Contains(c.Id) &&
            scene.Participants.Any(p=>p.PersonId==c.Id && p.CanConverse && p.Evidence.Count>0));

    internal static IEnumerable<AdaptedScene> Later(StudioDraft draft,AdaptedScene scene) =>
        draft.Scenes.Where(s=>s.Viewpoint==scene.Viewpoint && s.Order>scene.Order &&
            s.Chapter>scene.Chapter && s.Evidence.Count>0);

    internal static StudioDraft Apply(StudioDraft draft,int index,IFormCollection form)
    {
        string Field(string key)=>form["exchange."+key].ToString().Trim();
        string? Optional(string key)=>Field(key) is {Length:>0} value ? value : null;
        int Number(string key)=>int.TryParse(Field(key),out var n) ? n :
            throw new InvalidDataException("Check the numbers in the spoken exchange.");
        var mode=Field("mode");
        if (mode=="") return draft;
        var scene=draft.Scenes[index];
        var all=draft.Exchanges?.ToList() ?? [];
        var rows=all.Where(x=>x.Viewpoint==scene.Viewpoint && x.Order==scene.Order).ToArray();
        int slot=Number("slot");
        if (slot<0 || slot>rows.Length || slot==0 && mode=="withdraw")
            throw new InvalidDataException("Open a saved reply in this scene to change or withdraw it.");
        var previous=slot==0 ? null : rows[slot-1];
        if (mode=="withdraw")
        {
            all.Remove(previous!);
            return draft with {Exchanges=all.Count==0 ? null : all};
        }
        if (mode!="approve" || Field("reviewed")!="yes" ||
            Optional("gesture")!=null && Field("gestureReviewed")!="yes")
            throw new InvalidDataException("Check the listener, both wordings, the decision and any visible gesture before approving.");
        string target=Field("target");
        if (scene.Viewpoint==FullBookCompiler.BaselineId || scene.Evidence.Count==0 ||
            !Partners(draft,scene).Any(c=>c.Id==target) || previous!=null && previous.Rule.TargetId!=target)
            throw new InvalidDataException("Choose a cited conversation partner. Start a new reply for a different listener.");
        var cue=Field("cue");
        if (cue.Length is <6 or >240 || cue.Any(char.IsControl) || !scene.Passage.Contains(cue,StringComparison.Ordinal))
            throw new InvalidDataException("Copy 6–240 consecutive characters from a single line of this scene.");
        var rule=new ExchangeRule(target,cue,Field("act"),Field("topic"),Field("reply"),Field("second"),
            Optional("gesture"),Field("insist"),Field("apology"),Field("withdraw"),Field("explain"),Field("publicReply"))
        {
            Expression=Optional("expression"),Decision=Field("decision"),TrustCost=Number("trust"),
            AllowWording=Field("allowWording")=="yes"
        };
        if ((rule.Topic=="intimacy" || rule.Act is "threat" or "insult") && rule.Decision!="decline")
            throw new InvalidDataException("An intimate approach, threat or insult requires a refusal.");
        if ((rule.Topic=="expression") != (rule.Expression!=null) || rule.Expression!=null &&
            SpeechAppraisal.Interpret(rule.Expression) is {Topic:"intimacy"} or {Act:"threat"} or {Stage:not "opening"})
            throw new InvalidDataException("Use an exact expression only for a book-specific opening. Keep intimate approaches, threats and follow-ups separate.");
        if (rows.Any(x=>x!=previous && x.Rule.TargetId==target && x.Rule.Act==rule.Act &&
            x.Rule.Topic==rule.Topic && x.Rule.Expression==rule.Expression))
            throw new InvalidDataException("Open the existing reply for this listener and wording to replace it.");
        var item=new ReviewedExchange(scene.Viewpoint,scene.Order,rule);
        if (Optional("laterOrder")!=null || Optional("laterChoice")!=null || Optional("stage")!=null)
        {
            int order=Number("laterOrder"), choice=Number("laterChoice");
            if (Later(draft,scene).SingleOrDefault(s=>s.Order==order) is not {} later ||
                choice<1 || choice>later.Choices.Count || later.Choices[choice-1] is {Participation:not null} or
                {ParticipationRequires:not null} || Optional("stage")==null)
                throw new InvalidDataException("Choose an ordinary decision in a later chapter on this route and the required exchange stage.");
            item=item with {LaterOrder=order,LaterChoice=choice,Stage=Field("stage")};
        }
        bool follow=Field("follow.approve")=="yes",clear=Field("follow.clear")=="yes";
        if (follow && clear || previous?.FollowThrough!=null && !follow && !clear)
            throw new InvalidDataException("Review the existing summons again or explicitly remove it.");
        if (follow)
        {
            int route=Optional("follow.route")==null ? 0 : Number("follow.route");
            int resist=Optional("follow.resist")==null ? 0 : Number("follow.resist");
            if (Optional("follow.item")==null || (route==0) != (resist==0))
                throw new InvalidDataException("Name an existing item. Select both immediate choices or leave both off for a later summons only.");
            int destination=Number("follow.destination");
            if (destination<=scene.Order)
                throw new InvalidDataException("Choose a destination after the current scene on this route.");
            var steps=new List<ConfrontationStepDraft>();
            for (int i=0;i<ConfrontationPlan.MaximumSteps;i++)
            {
                string key=$"follow.step{i}.";
                if (Optional(key+"order")==null && Optional(key+"route")==null && Optional(key+"resist")==null)
                    continue;
                steps.Add(new(Number(key+"order"),Number(key+"route"),Number(key+"resist")));
            }
            if (previous?.FollowThrough?.Steps!=null && steps.Count==0 && Field("follow.clearSteps")!="yes")
                throw new InvalidDataException("Review the existing route steps or explicitly remove them.");
            item=item with
            {
                FollowThrough=new ConfrontationDraft(Field("follow.trigger"),destination,
                    Field("follow.item"),route,resist,Field("follow.attempt"),Number("follow.order"),
                    Number("follow.answer"),Field("follow.summons"),Number("follow.delay"),Number("follow.expires"),
                    Field("follow.private")=="yes"){Steps=steps.Count==0 ? null : steps}
            };
        }
        var appraisal=ReadAppraisal(scene,item,previous,form);
        if (appraisal?.Laugh!=null && Field("gestureReviewed")!="yes")
            throw new InvalidDataException("Check that the listener’s gesture of amusement can be seen here.");
        int? physical=previous?.PhysicalChoice;
        if (Field("appraisal.mode")=="clear" ||
            Field("appraisal.mode")=="approve" && Field("appraisal.capability")=="clear") physical=null;
        else if (Field("appraisal.mode")=="approve" && form.ContainsKey("exchange.appraisal.physical"))
            physical=Optional("appraisal.physical")==null ? null : Number("appraisal.physical");
        if (physical is int number)
        {
            if (appraisal?.Capability==null || number<1 || number>scene.Choices.Count ||
                !PhysicalCandidate(scene.Choices[number-1]))
                throw new InvalidDataException("Link a cited ability to an ordinary physical choice without speech or participation.");
            var gated=all.Where(r=>r.Viewpoint==scene.Viewpoint && r!=previous).Append(item)
                .SelectMany(r=>new[]{r.Order==scene.Order ? r.PhysicalChoice : null,
                    r.LaterOrder==scene.Order ? r.LaterChoice : null,
                    r.Order==scene.Order ? r.FollowThrough?.RouteChoice : null,
                    r.Order==scene.Order ? r.FollowThrough?.ResistChoice : null,
                    r.FollowThrough?.SummonOrder==scene.Order ? r.FollowThrough.AnswerChoice : null})
                .Append(number).ToHashSet();
            if (!scene.Choices.Index().Any(p=>!gated.Contains(p.Index+1) && p.Item is
                {Local:false,OptionalInteraction:false,Participation:null,ParticipationRequires:null,
                 Requires.Count:0,Forbids.Count:0,Object:null,Held:null,KnowledgeRequires:null}))
                throw new InvalidDataException("Leave an independent choice to continue if this act is physically impossible.");
        }
        var address=Field("address.mode") switch
        {
            "" or "keep"=>previous?.Rule.Address,
            "clear"=>null,
            "approve"=>new DiscreetAddress(Field("address.public"),
                Field("address.withheld").Split('\n',StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
                Optional("address.recognition"),Optional("address.disclosure"),Optional("address.private"))
                {CompanyCue=Optional("address.company")},
            _=>throw new InvalidDataException("Choose whether to keep, approve or remove the form of address.")
        };
        if (address!=null && (address.PublicName.Length==0 || address.Withheld.Count is <1 or >12 ||
            address.PrivateReply!=null && address.DisclosureFact==null))
            throw new InvalidDataException("Provide a safe address and 1–12 phrases to withhold. A private reply needs a shared disclosure fact.");
        item=(item with {Rule=rule with {Appraisal=appraisal,Address=address},PhysicalChoice=physical}).Bind(draft);
        if (previous==null) all.Add(item);
        else all[all.IndexOf(previous)]=item;
        return draft with {Exchanges=all};
    }

    internal static bool PhysicalCandidate(SceneChoice choice)=>choice is
        {Participation:null,ParticipationRequires:null,Hearing:null,Message:null,Account:null} &&
        !SpeechAttribution.QuotationRanges(choice.Outcome).Any();

    internal static bool LocalLimits(ClaimCapability? capability) =>
        capability==null || capability.Limits.Count<=2 && capability.Limits.All(l=>
            l.SourceScene==null && l.BodyAction==null && l.Situation==null && !l.RequiresVisit &&
            l.Disclosure==null && l.Fact!=null && !l.Evidence.Any(char.IsControl));

    private static SpeechJudgment? ReadAppraisal(AdaptedScene scene,ReviewedExchange item,
        ReviewedExchange? previous,IFormCollection form)
    {
        string? Read(string key,string? prior=null)
        {
            if (!form.TryGetValue("exchange.appraisal."+key,out var value)) return prior;
            return value.ToString().Trim() is {Length:>0} text ? text : null;
        }
        var old=previous?.Rule.Appraisal;
        var rule=item.Rule;
        var mode=Read("mode");
        if (mode=="clear") return null;
        if (mode is null or "keep")
        {
            if (old!=null && previous?.Rule is {} saved &&
                (saved.Act!=rule.Act || saved.Topic!=rule.Topic || saved.Expression!=rule.Expression ||
                 saved.Cue!=rule.Cue || saved.Decision!=rule.Decision))
                throw new InvalidDataException("Review or remove the appraisal when changing the opening or the decision.");
            return old;
        }
        if (mode!="approve" || Read("reviewed")!="yes" || rule.Decision!="decline")
            throw new InvalidDataException("Review the mood evidence and both refusals for a declined exchange.");
        var good=Read("good",old?.GoodMood);
        var bad=Read("bad",old?.BadMood);
        var moods=scene.World?.Reality?.Rule.Dispositions ?? [];
        bool Local(string? key)=>key==null || moods.Any(d=>d.ActorId==rule.TargetId && d.Key==key && d.Kind=="emotion");
        if (good!=null && good==bad || !Local(good) || !Local(bad))
            throw new InvalidDataException("Use separate emotion keys belonging to this listener in this scene.");
        bool anger=Read("requireAnger",old?.RequireAngerForPursuit==true ? "yes" : null)=="yes";
        if (anger && (bad==null || item.FollowThrough==null))
            throw new InvalidDataException("An anger requirement needs a bad mood and a reviewed approach or summons.");
        var capability=Read("capability") switch
        {
            null or "keep"=>old?.Capability,
            "clear"=>null,
            "approve" when LocalLimits(old?.Capability)=>ReadLimits(scene,old?.Capability,Read),
            _=>throw new InvalidDataException("Keep the imported conditions or remove them explicitly before adding local limits.")
        };
        if (good==null && bad==null && capability==null)
            throw new InvalidDataException("Choose a local mood or an act-specific capability for this appraisal.");
        var claim=Read("claim",old?.Claim);
        if (capability!=null && rule.Topic!="expression" && claim==null)
            throw new InvalidDataException("Enter the specific words that claim this ability. A topic alone cannot establish the act.");
        return new(good,bad,Read("amused",old?.Amused) ?? "",Read("laugh",old?.Laugh),
            Read("angry",old?.Angry) ?? "",capability==null ? null : Read("dismissal",old?.Dismissal),capability)
            {RequireAngerForPursuit=anger,Claim=capability==null ? null : claim,
                PublicAmused=Read("publicAmused",old?.PublicAmused),PublicAngry=Read("publicAngry",old?.PublicAngry)};
    }

    private static ClaimCapability ReadLimits(AdaptedScene scene,ClaimCapability? previous,
        Func<string,string?,string?> read)
    {
        var key=read("key",previous?.Key) ?? throw new InvalidDataException("Name the ability needed for this particular act.");
        var limits=new List<CapabilityLimit>();
        for (int i=0;i<2;i++)
        {
            var old=previous?.Limits.ElementAtOrDefault(i);
            string? Field(string name,string? prior=null)=>read($"limit{i}."+name,prior);
            if (Field("remove")=="yes") continue;
            var duration=Field("duration",old?.Duration);
            var evidence=Field("evidence",old?.Evidence);
            var fact=Field("fact",old?.Fact);
            var release=Field("release",old?.ReleaseFact);
            var disclosure=Field("disclosure",old?.DisclosureFact);
            if (old==null && duration==null && evidence==null && fact==null && release==null && disclosure==null) continue;
            if (duration is not ("temporary" or "ongoing" or "permanent") || fact==null ||
                evidence is not {Length:>=6 and <=480} || evidence.Any(char.IsControl) ||
                !scene.Passage.Contains(evidence,StringComparison.Ordinal))
                throw new InvalidDataException($"Limit {i+1} needs a duration, an existing fact and exact evidence in this scene.");
            limits.Add(new(duration,evidence,fact,release){DisclosureFact=disclosure});
        }
        if (limits.Count==0) throw new InvalidDataException("Add a supported limit or explicitly remove the capability.");
        return new(key,limits);
    }
}
