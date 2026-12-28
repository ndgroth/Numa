using Numa.Core;

namespace Numa.BookStudio.Pages;

// Only explicit edits change the decision. Wording and speaker attribution
// still pass the ordinary draft and edition checks, including on a JSON import.
internal static class ParticipationEdit
{
    internal static readonly (string Key,string Label)[] Decisions =
    [
        ("asked","Asked"), ("paused","No answer yet"), ("agreed","Both agreed"),
        ("refused","Refused"), ("withdrawn","Withdrew agreement"),
        ("suspended","Paused the agreed sequence"), ("resumed","Both agreed to resume"),
        ("honoured","Respected a boundary"), ("ignored","Ignored a boundary"),
        ("voluntary","Participated voluntarily"), ("pressured","Complied under pressure"),
        ("imposed","Imposed on a participant"), ("checked-in","Checked in after the encounter")
    ];

    internal const int AdditionalLimit = 16;

    // Append only. Existing editorial references use the original choice
    // positions. A new stage follows the same review path as an edited one.
    internal static void Append(AdaptedScene scene,List<SceneChoice> choices,IFormCollection form)
    {
        while (form.TryGetValue($"newAction{choices.Count}",out var label))
        {
            var i=choices.Count;
            var outcome=form[$"newOutcome{i}"].ToString().Trim();
            if (i-scene.Choices.Count >= AdditionalLimit || scene.Viewpoint==FullBookCompiler.BaselineId ||
                !StudioSource.Short(label.ToString().Trim(),300) || !StudioSource.Short(outcome,1200))
                throw new InvalidDataException("Each new participation choice needs a concise action and an outcome.");
            var choice=Apply(scene,new(label.ToString().Trim(),outcome,"",null,null,"",""),i,form);
            if (choice.Participation == null && choice.ParticipationRequires == null)
                throw new InvalidDataException("Select a participation decision or an earlier outcome for each new choice.");
            choices.Add(choice);
        }
    }

    internal static SceneChoice Apply(AdaptedScene scene,SceneChoice choice,int index,IFormCollection form)
    {
        string Field(string key)=>form[$"decision{index}.{key}"].ToString().Trim();
        if (Field("edit")!="yes")
        {
            if (choice.Participation is { PartnerEvidence:not null } &&
                (choice.Label != scene.Choices[index].Label || choice.Outcome != scene.Choices[index].Outcome))
                throw new InvalidDataException("Review the participants’ words again after editing an agreement or a stage.");
            return choice;
        }
        var kind=Field("kind");
        var requires=Field("requires");
        var updateGuard=Field("guard")=="yes";
        if (kind=="" && (!updateGuard || requires=="")) return choice with
            { Participation=null, ParticipationRequires=updateGuard ? null : choice.ParticipationRequires };
        if (!int.TryParse(Field("source"),out var citation) || citation<0 || citation>=scene.Evidence.Count ||
            kind!="" && (!Decisions.Any(o=>o.Key==kind) || !scene.Present.Contains(Field("partner"))))
            throw new InvalidDataException("Choose the decision, its source passage and a present character.");
        var scope=new ParticipationScope(Field("partner"),Field("activity"),Field("circumstances"));
        if (!StudioSource.Short(scope.PartnerId,100) || !StudioSource.Short(scope.Activity,100) ||
            !StudioSource.Short(scope.Circumstances,100) || scope.PartnerId == scene.Viewpoint)
            throw new InvalidDataException("Choose another participant and identify the activity and circumstances.");
        if (updateGuard)
        {
            if (requires!="" && requires!="completed" && !Decisions.Any(o=>o.Key==requires && o.Key!="agreed"))
                throw new InvalidDataException("Choose a recorded outcome to require.");
            choice=choice with { ParticipationRequires=requires=="" ? null : new(scope,requires) };
        }
        if (kind=="") return choice with {Participation=null,ChoiceEvidence=scene.Evidence[citation]};
        var stages=Field("stages").Split('\n',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);
        var witnesses=form[$"decision{index}.witnesses"].OfType<string>().ToArray();
        var stage=Field("stage");
        var lead=Field("leads");
        NegotiatedRoles? roles=null;
        if (Field("roles")=="yes")
        {
            roles=new(Field("selfRole"),Field("partnerRole"),Field("limit"),Field("stopSignal"))
                { Intimate=Field("intimate")=="yes" };
            if (kind!="agreed" || stages.Length<2 ||
                new[]{roles.ViewpointRole,roles.PartnerRole,roles.Limit,roles.StopSignal}.Any(s=>!StudioSource.Short(s,100)) ||
                roles.Intimate && Field("adults")!="yes")
                throw new InvalidDataException("Cite the two roles, limit and stop phrase in a staged agreement. Confirm adult participants for intimacy.");
        }
        if (lead.Length>0 && (kind!="voluntary" || stage.Length==0))
            throw new InvalidDataException("Assign a lead only to a voluntary stage.");
        bool confirm=kind is "agreed" or "resumed" || kind=="voluntary" && stage.Length>0;
        if (stages.Length>8 || witnesses.Length>8 || kind!="agreed" && (stages.Length>0 || witnesses.Length>0) ||
            witnesses.Any(w=>w==scope.PartnerId || w==scene.Viewpoint || !scene.Present.Contains(w)) ||
            stage.Length>0 && kind is not ("voluntary" or "withdrawn"))
            throw new InvalidDataException("Check the stage, sequence and witnesses for this choice.");
        var decision=new ParticipationDecision(scope,kind,Field("evidence"))
        {
            Roles=roles, Leads=lead.Length==0 ? null : lead,
            Stages=stages.Length==0 ? null : stages,
            Witnesses=witnesses.Length==0 ? null : witnesses,
            Stage=stage.Length==0 ? null : stage,
            PartnerEvidence=confirm ? Field("answer") : null,
            ValidForMinutes=kind=="agreed" && int.TryParse(Field("minutes"),out var minutes) ? minutes : null,
            ByPartner=Field("other")=="yes"
        };
        if (form.ContainsKey($"decision{index}.stay") && !choice.OptionalInteraction && choice.TargetOrder==null)
            choice=choice with { Local=Field("stay")=="yes" };
        if (Field("duration") is {Length:>0} value)
        {
            if (!int.TryParse(value,out int duration) || duration is <0 or >1440)
                throw new InvalidDataException("Enter a duration between zero and 1,440 story minutes.");
            choice=choice with {Minutes=duration};
        }
        if (confirm && (decision.ByPartner || Field("reviewed")!="yes" ||
            !SpeechAttribution.IsQuotedLine(decision.PartnerEvidence!) ||
            !choice.Outcome.Contains(decision.PartnerEvidence!,StringComparison.Ordinal)))
            throw new InvalidDataException("Verify the other participant’s voluntary words in this outcome.");
        if (kind is "agreed" or "resumed" or "suspended" && !choice.Local && !choice.OptionalInteraction ||
            kind=="agreed" && decision.ValidForMinutes is not (>=1 and <=1440))
            throw new InvalidDataException("Confirm the two voluntary statements and set a time limit on a local choice.");
        if (!StudioSource.Short(decision.Evidence,240) || !choice.Outcome.Contains(decision.Evidence,StringComparison.Ordinal))
            throw new InvalidDataException("Identify the activity, circumstances and exact evidence in the outcome.");
        return choice with {Participation=decision,ChoiceEvidence=scene.Evidence[citation]};
    }

    internal static List<SpokenQuote> Speech(AdaptedScene scene, IReadOnlyList<SceneChoice> choices, IFormCollection form)
    {
        var speech=new List<SpokenQuote>(scene.Speech);
        foreach (var (index,choice) in choices.Index())
        {
            if (form[$"decision{index}.edit"]!="yes" || form[$"decision{index}.attribute"]!="yes" ||
                choice.Participation is not { } decision) continue;
            if (decision.Kind is "agreed" or "resumed") Add(scene.Viewpoint,decision.Evidence);
            if (decision.PartnerEvidence is { } answer) Add(decision.Scope.PartnerId,answer);
            if (decision.ByPartner) Add(decision.Scope.PartnerId,decision.Evidence);
        }
        return speech;

        void Add(string actor,string line)
        {
            if (!SpeechAttribution.IsQuotedLine(line) || speech.Any(s=>s.Quote==line && s.CharacterId!=actor))
                throw new InvalidDataException("Check the quotation marks and speaker before attributing this line.");
            if (!speech.Any(s=>s.Quote==line)) speech.Add(new(actor,line));
            if (speech.Count>32) throw new InvalidDataException("A scene supports up to 32 attributed lines.");
        }
    }
}
