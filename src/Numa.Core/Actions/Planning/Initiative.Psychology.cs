namespace Numa.Core;

public sealed partial record Initiative
{
    // Reconsider the selected action at its due minute. The original costs,
    // standing, topic reliability and obligations are already evaluated by
    // Score and InOrder. Do not count those numbers again, look up an
    // interlocutor's answer or infer a beneficiary from narrative text.
    private int Preference(BookEdition book,Scene site,StoryEventRule rule,Reading now,string? source)
    {
        var opening = rule.Exchange?.FirstOrDefault();
        var party = Alignment?.BackId ?? Relay?.ToId ?? Inquiry?.SourceId ??
            rule.Strategy?.DelegateTo ?? opening?.ToId ?? source;
        if (party == null || CharacterDeliberation.Profile(book,site,now,rule.ActorId,party,
            Inquiry?.Topic ?? rule.Topic) is not { } profile) return 0;

        var assisting = Alignment != null || Relay?.Support == true || opening?.Intent == "support";
        var consulting = Inquiry?.SourceId != null;
        var disclosing = DisclosureCost > 0 || Relay != null || MessageId != null;
        // Taking a side and telling that same person count as one choice.
        // Competing loyalties can cancel. Keeping one's distance from a rival
        // alone is not evidence that the actor wants to harm them.
        int preference = Inclination(profile,assisting,consulting,disclosing);
        if (Alignment != null && CharacterDeliberation.Profile(book,site,now,rule.ActorId,
            Alignment.RivalId,rule.Topic) is { } rival)
            preference -= Math.Max(0,Inclination(rival,true,false,false));
        return Math.Clamp(preference,-2,2);
    }

    private static int Inclination(CharacterPsychology profile,bool assisting,bool consulting,bool disclosing)
    {
        // A feeling has no inherent sign. It intensifies an independent
        // reason to help, investigate or avoid a risky interaction.
        var strength = profile.EmotionallySignificant ? 2 : 1;
        if (profile.Pressure >= profile.PressureLimit || profile.Aim == "distance" ||
            profile.Outlook is SocialDecision.Decline or SocialDecision.Defer ||
            disclosing && profile.Aim == "protect") return -strength;
        if (consulting && (profile.Aim is "probe" or "verify" ||
            profile.Outlook == SocialDecision.AskForEvidence || profile.ConflictingMotives)) return strength;
        if (profile.ConflictingMotives || profile.Outlook == SocialDecision.WeighRisk) return -strength;
        if (assisting && (profile.Aim == "support" || profile.OwesDuty) ||
            profile.Outlook is SocialDecision.Explore or SocialDecision.Invite) return strength;
        return 0;
    }
}
