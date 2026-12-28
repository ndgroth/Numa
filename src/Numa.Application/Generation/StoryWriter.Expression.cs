using Numa.Core;

namespace Numa.Web.Services;

public sealed partial class StoryWriter
{
    // Only closed wording instructions leave this boundary. No scores, trait
    // names, evidence or hidden motives go to the composer or reviewer.
    internal static string Phrasing(ProfileCadence cadence, bool dialogue = false, NarrationPlan? plan = null)
    {
        if (cadence == ProfileCadence.Original) return "";
        var pace = cadence & ProfileCadence.Pace;
        var emphasis = cadence & ~(ProfileCadence.Pace | ProfileCadence.Learned);
        if (dialogue) return SpokenPhrasing(pace, emphasis, cadence);

        // A direction in the edition takes priority over an inferred pace.
        var authored = plan?.Voice.Techniques?.GetValueOrDefault("pace");
        if (authored is "compressed" or "extended") pace = ProfileCadence.Original;
        bool brief = plan?.Weight == "brief" || plan?.TargetWords <= 8;
        var rhythm = pace switch
        {
            ProfileCadence.Brisk when brief => "Use one compact clause with the verb early. ",
            ProfileCadence.Brisk => "Break the event into short, direct sentences. Put the action first. ",
            ProfileCadence.Measured when brief => "Use one quietly balanced clause with the stress at its end. ",
            ProfileCadence.Measured => "Carry the action into its result in one flowing sentence where possible. ",
            _ => ""
        };
        var focus = emphasis switch
        {
            ProfileCadence.Descriptive => "Give the existing description a natural pause. Keep its exact attribution and scope. ",
            ProfileCadence.Precise => "Make the exact means of the action prominent. Choose a precise verb over a general one. ",
            ProfileCadence.Conversational => "Use familiar, unforced diction. Where two actions overlap, link them in a single flowing sentence. ",
            ProfileCadence.Understated => "Use spare diction. Let a concrete detail carry the last stress. ",
            ProfileCadence.Indirect => "Use understatement. Leave implications unspoken while keeping every fact explicit. ",
            ProfileCadence.Polished => "Choose a formal idiom and balance parallel phrases when present. ",
            ProfileCadence.Light when brief => "Give the closing words a light, natural lift. ",
            ProfileCadence.Light => "Lead with a short prepositional phrase about the means of the action. Keep the same subject and give the last phrase a light turn. ",
            ProfileCadence.Purposeful => "Give the practical result the final emphasis. ",
            ProfileCadence.Guarded => "Keep the original sentence breaks. Use short, separate statements with no explanation. Retain all qualifications. ",
            ProfileCadence.Contrasting when brief => "Let the final words land abruptly. ",
            ProfileCadence.Contrasting => "Follow the longer phrase with a short, plain one. Leave any tension unresolved. ",
            _ => ""
        };
        var habit = VoicePhrasing(cadence, false, allowRhythm: !brief && authored is not ("compressed" or "extended"));
        return rhythm.Length + focus.Length + habit.Length == 0 ? "" :
            $"\nWithin the established voice, vary the narration only. {rhythm}{focus}{habit}Keep the event and any quotations unchanged.\n";
    }

    private static string SpokenPhrasing(ProfileCadence pace, ProfileCadence emphasis, ProfileCadence cadence)
    {
        if (emphasis == ProfileCadence.Conversational && cadence.HasFlag(ProfileCadence.FormalVoice))
            emphasis = ProfileCadence.Original;
        var rhythm = pace switch
        {
            ProfileCadence.Brisk => "Get straight to the point in a few words. Skip the preamble. ",
            ProfileCadence.Measured => "Use an unhurried, complete phrase. Let the listener finish the thought. ",
            _ => ""
        };
        var focus = emphasis switch
        {
            ProfileCadence.Precise => "Use one exact detail from the words just heard. If uncertain, ask about that detail. ",
            ProfileCadence.Conversational => "Use a familiar conversational turn, picking up the other person's wording. ",
            ProfileCadence.Understated => "Keep the language plain and understated. ",
            ProfileCadence.Indirect => "Use a courteous, indirect construction while keeping any boundary clear. ",
            ProfileCadence.Polished => "Use a formal, composed register. ",
            ProfileCadence.Light => "Give the line a light turn of phrase without introducing a joke or a comparison. ",
            ProfileCadence.Purposeful => "Concentrate on the practical point the speaker raised. ",
            ProfileCadence.Guarded => "Avoid familiar address. Preserve each qualification. ",
            ProfileCadence.Contrasting => "Use a brief pause before the point of the reply. ",
            _ => ""
        };
        string learned = VoicePhrasing(cadence, true);
        return rhythm.Length + focus.Length + learned.Length == 0 ? "" :
            $"\nSpoken delivery only. {rhythm}{focus}{learned}Preserve the response and all boundaries.\n";
    }

    // Only closed stylistic instructions reach the composer. Even a habitual
    // form of address is not authority to name anyone or infer a relationship.
    private static string VoicePhrasing(ProfileCadence cadence, bool spoken, bool allowRhythm = true)
    {
        bool Has(ProfileCadence feature) => (cadence & feature) != 0;
        if (!Has(ProfileCadence.Learned) || Has(ProfileCadence.Contrasting | ProfileCadence.Guarded)) return "";
        var diction = Has(ProfileCadence.FormalVoice) ? "Prefer courteous full forms. Add no title or name. " :
            spoken && Has(ProfileCadence.ContractedVoice) ? "Use natural spoken contractions. " :
            spoken && Has(ProfileCadence.LeadIn) ? "A brief conversational lead-in suits this speaker. " :
            Has(ProfileCadence.Imperative) ? "Put the principal verb early without adding an order. " : "";
        if (spoken && Has(ProfileCadence.Tone) && !Has(ProfileCadence.FormalVoice))
            diction += Has(ProfileCadence.Playful)
                ? "Only for a friendly invitation or neutral clarification, allow a light turn of phrase. Keep boundaries literal. "
                : "Only for a friendly invitation or neutral clarification, use dry understatement. Avoid mockery and keep boundaries literal. ";
        if (Has(ProfileCadence.Elaborate)) diction += "Use precise vocabulary and complete sentences. ";
        if (Has(ProfileCadence.Explanatory)) diction += "Make existing logical connections clear without adding a reason. ";
        if (Has(ProfileCadence.Tentative)) diction += "Keep existing qualifications. Never soften a boundary or change certainty. ";
        if (!allowRhythm) return diction;
        var rhythm = !spoken && Has(ProfileCadence.FamiliarMovement)
            ? "Give the already described gesture its own beat. Add no movement. " :
            Has(ProfileCadence.Pauses) ? "Let a short pause separate existing phrases where natural. " :
            Has(ProfileCadence.LinkedClauses) && !Has(ProfileCadence.Brisk)
                ? "Join related clauses with a simple conjunction. " :
            Has(ProfileCadence.SeparateBeats) && !Has(ProfileCadence.Measured) ? "Prefer two short beats to a long clause. " :
            spoken && Has(ProfileCadence.Questioning) ? "Favor a question only if the existing response is a question. " : "";
        return diction + rhythm;
    }
}
