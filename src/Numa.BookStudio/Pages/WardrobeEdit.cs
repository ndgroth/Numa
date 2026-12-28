using System.Globalization;
using Numa.Core;

namespace Numa.BookStudio.Pages;

// One article and one decision per save. Leave unrelated gates, practice,
// fatigue, custody and existing sensory conditions intact.
internal static class WardrobeEdit
{
    private static string? Value(IFormCollection form,string field) =>
        form[field].ToString().Trim() is { Length: > 0 } value ? value : null;

    private static decimal? Millimetres(string? text) => text==null ? null :
        decimal.TryParse(text,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var number) ? number :
        throw new InvalidDataException("Use millimetres for footwear measurements.");

    private static int Number(IFormCollection form,string field,int? fallback=null)
    {
        var value=Value(form,field);
        if (value==null && fallback.HasValue) return fallback.Value;
        if (int.TryParse(value,NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out var number)) return number;
        throw new InvalidDataException("Use whole numbers for movement, effort and ability requirements.");
    }

    private static CitedWorldRule<PhysicalProfile> Create(AdaptedScene scene,IFormCollection form)
    {
        var index=Number(form,"profileEvidence");
        if (index<0 || index>=scene.Evidence.Count || Value(form,"profileKey") is not { } key ||
            Value(form,"profilePosture") is not { } posture)
            throw new InvalidDataException("Choose a source quotation, a profile key and a posture.");
        return new(new(key,posture,Number(form,"profileGrips"),Number(form,"profileEndurance"),[])
            { Clothing=Value(form,"profileOutfit") },"inferred",scene.Evidence[index]);
    }

    internal static CitedSceneWorld? Apply(AdaptedScene scene,IFormCollection form)
    {
        if (form["articleEdit"]!="yes") return scene.World;
        if (scene.Viewpoint==FullBookCompiler.BaselineId)
            throw new InvalidDataException("Choose a character viewpoint for physical observations.");
        var body=scene.World?.Body ?? Create(scene,form);
        var articles=body.Rule.Wardrobe?.ToList() ?? [];
        string? Value(string field) => WardrobeEdit.Value(form,field);
        var key=Value("articleKey") ?? throw new InvalidDataException("Enter an article key.");
        int index=articles.FindIndex(w=>w.Key==key);
        if (index<0 && form["articleMode"]!="add" || index>=0 && form["articleMode"]!="revise")
            throw new InvalidDataException("Use a new key to add an article or choose an existing key to revise.");
        var item=index>=0 ? articles[index] : new Wearable(key,
            Value("articleName") ?? throw new InvalidDataException("Name the new article."),
            Value("articleQuote") ?? throw new InvalidDataException("Cite the article in the current passage."))
        {
            WearerId=Value("articleWearer"),Outfit=Value("articleOutfit"),ItemId=Value("articleItem"),
            Pictured=form["articlePictured"]=="yes"
        };
        var revised=item with
        {
            Material=Value("articleMaterial") ?? item.Material,
            Category=Value("articleCategory") ?? item.Category,
            HeelMm=Millimetres(Value("articleHeel")) ?? item.HeelMm,
            PlatformMm=Millimetres(Value("articlePlatform")) ?? item.PlatformMm,
            Sound=Value("articleSound") is {} sound ? new("hearing",sound) : item.Sound,
            Acoustics=Value("articleSignature") is {} signature
                ? new(Value("articleSoundSurface") ?? "",signature,Value("articleEffect") ?? "")
                    { ThroughDoor=form["articleThroughDoor"]=="yes",FamiliarAfter=Number(form,"articleFamiliar",0) }
                : item.Acoustics,
            Association=Value("articleMeaning") is {} meaning ? new("sight",meaning) : item.Association
        };
        if (index>=0 && (item.Association!=null && Value("articleMeaning")!=null ||
            item.Sound!=null && Value("articleSound")!=null))
            throw new InvalidDataException("Revise existing sensory conditions together in the cited draft rule.");
        var demands=body.Rule.Demands.ToList();
        if (Value("articleRule") is { } rule)
            revised=Bind(scene,revised,demands,form,rule);
        if (index<0) articles.Add(revised);
        else articles[index]=revised;
        var profile=body.Rule with { Wardrobe=articles, Demands=demands };
        if (!Embodiment.Valid(profile)) throw new InvalidDataException("Check the article, its dimensions and its movement conditions.");
        return (scene.World ?? new()) with { Body=body with {Rule=profile} };
    }

    private static Wearable Bind(AdaptedScene scene,Wearable item,List<PhysicalDemand> demands,IFormCollection form,string mode)
    {
        string Required(string name) => Value(form,name) ??
            throw new InvalidDataException("Fill in the encounter key, evidence and wording for the selected rule.");
        var label=Value(form,"articleAction");
        var evidence=Required("articleEvidence");
        var sense=Value(form,"articleSense") ?? "sight";
        var partner=Value(form,"articlePartner");
        var senses=Value(form,"articleSenses")?.Split(',',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries);
        ExperienceRequirement? Trigger() => Value(form,"articleTrigger") is {} trigger
            ? new(trigger,Required("articleTriggerState")) : null;
        if (mode=="sensation")
        {
            var cues=item.Sensations?.ToList() ?? [];
            var at=cues.FindIndex(c=>c.Sense.Equals(sense,StringComparison.OrdinalIgnoreCase));
            var detail=new PerceptionCue(sense,Value(form,"articleRecollection") ?? evidence)
            {
                Evidence=evidence,When=Trigger(),
                BlockedBy=Value(form,"articleBlockedBy")?.Split(',',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries) ?? []
            };
            if (at<0) cues.Add(detail);
            else cues[at]=detail;
            item=item with { Sensations=cues };
            if (label==null) return item;
        }
        if (mode=="association")
        {
            var origin=Required("articleEncounter");
            var reminders=item.Reminders?.ToList() ?? [];
            var at=reminders.FindIndex(r=>r.Encounter==origin);
            if (at<0) throw new InvalidDataException("Review a reminder for this encounter before adding a change of meaning.");
            var rows=reminders[at].Associations?.ToList() ?? [];
            var key=Required("articleAssociation");
            var prior=rows.FindIndex(row=>row.Key==key);
            var changedMeaning=new ObjectAssociation(key,Required("articleState"),
                Required("articleFeelings").Split(',',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries),
                new(sense,Required("articleRecollection")) { Evidence=evidence,When=Trigger() })
            {
                Senses=senses,
                Pull=Value(form,"articlePull") ?? (prior>=0 ? rows[prior].Pull : null),
                EarlierEncounter=Value(form,"articleEarlier"),
                WithinMinutes=Value(form,"articleWindow")==null ? null : Number(form,"articleWindow")
            };
            if (prior<0) rows.Add(changedMeaning);
            else rows[prior]=changedMeaning;
            reminders[at]=reminders[at] with { Associations=rows };
            item=item with { Reminders=reminders };
            if (label==null) return item;
        }
        if (mode=="reminder")
        {
            var origin=Required("articleEncounter");
            var cues=item.Reminders?.ToList() ?? [];
            var position=cues.FindIndex(r=>r.Encounter==origin);
            if (position>=0 && cues[position].Cue is { When:not null } or { BlockedBy.Count:>0 })
                throw new InvalidDataException("Revise this cue together with its sensory conditions in the draft.");
            var current=position<0 ? null : cues[position].Attention;
            var group=Value(form,"articleGroup") ?? current?.Group;
            if (group==null && Value(form,"articlePull")!=null)
                throw new InvalidDataException("Name an attention group for this response.");
            var reminder=new WearReminder(origin,new(sense,Required("articleRecollection")) { Evidence=evidence })
            {
                Attention=group==null ? null : new(group,Value(form,"articlePull") ?? current?.Pull ?? "ordinary"),
                Scope=Value(form,"articleScope") switch
                {
                    "article"=>null,
                    null when position>=0=>cues[position].Scope,
                    var value=>value
                },
                Associations=position<0 ? null : cues[position].Associations,
                Relationship=Value(form,"articleAttitude") is { } aspect
                    ? new(Required("articlePartner"),aspect,Number(form,"articleMinimum")) : null
            };
            if (position<0) cues.Add(reminder);
            else cues[position]=reminder;
            item=item with { Reminders=cues };
            if (label==null) return item;
        }
        if (label==null || scene.Choices.Count(c=>c.Label==label)!=1)
            throw new InvalidDataException("Select a unique choice for this article.");
        var index=demands.FindIndex(d=>d.ActionId==label);
        var demand=index<0 ? new PhysicalDemand(label) : demands[index];
        var wear=demand.Wear ?? new WearRequirement(item.Key);
        if (wear.Key!=item.Key) throw new InvalidDataException("This choice already depends on another article.");
        if (senses!=null && mode!="association") wear=wear with { Senses=senses };
        var changed=mode switch
        {
            "attention" => wear with
            {
                Recall=Required("articleEncounter"),AssociationKey=Value(form,"articleAssociation"),Unresolved=false,
                Attention=new(Required("articleAttention"),evidence,Value(form,"articleAttentionMinutes")==null ?
                    null : Number(form,"articleAttentionMinutes"))
            },
            "sensation" => wear with { Senses=[..(wear.Senses ?? []).Append(sense).Distinct(StringComparer.OrdinalIgnoreCase)] },
            "encounter" => wear with { Encounter=new(Required("articleEncounter"),sense,evidence) { PartnerId=partner } },
            "reminder" => wear with { Recall=Required("articleEncounter"),AssociationKey=null,
                Attention=null,Unresolved=form["articleUnresolved"]=="yes" },
            "association" => wear with { Recall=Required("articleEncounter"),AssociationKey=Required("articleAssociation"),
                Attention=null,Unresolved=false },
            "movement" => wear with { Movement=new(evidence)
            {
                Material=item.Material,Environment=Value(form,"articleEnvironment"),Skill=Value(form,"articleSkill"),
                RequiresSkill=form["articleRequiresSkill"]=="yes",ExtraEffort=Number(form,"articleEffort",0),
                FreeGrips=Number(form,"articleGrips",0),
                Footing=Value(form,"articleGait") is {} gait ? new(Required("articleSurface"),gait)
                {
                    RequiresGait=Value(form,"articlePriorGait"),
                    Practice=Value(form,"articlePracticeAfter")!=null ? new(Number(form,"articlePracticeAfter"),
                        Number(form,"articlePracticeWithin"),Number(form,"articlePracticeCost"),Required("articlePracticeQuote"))
                        : wear.Movement?.Footing?.Practice,
                    MaximumHeelMm=Millimetres(Value(form,"articleHeelClearance")),
                    MaximumPlatformMm=Millimetres(Value(form,"articlePlatformClearance")),
                    MaximumFatigue=Value(form,"articleFatigue")==null ? null : Number(form,"articleFatigue")
                } : wear.Movement?.Footing
            } },
            _ => throw new InvalidDataException("Choose a supported article rule.")
        };
        var revised=demand with { Wear=changed,
            Posture=Value(form,"articlePosture") ?? demand.Posture,EndPosture=Value(form,"articleEndPosture") ?? demand.EndPosture };
        if (index<0) demands.Add(revised);
        else demands[index]=revised;
        return item;
    }
}
