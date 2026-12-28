using System.Text.RegularExpressions;

namespace Numa.Core;

internal static partial class SocialInteractions
{
    // Narrow surface cues only. Mentioning a proof, order or risk in a
    // story does not establish a claim, instruction, entitlement or hazard.
    [GeneratedRegex(@"^(?:(?<evidence>(?:what|which) (?:evidence|proof|grounds)|(?:do you have|can you show me) (?:any )?(?:evidence|proof)|quelle preuve|quelles preuves|sur quoi (?:vous|te))|(?<risk>(?:what|which) (?:could go wrong|are the risks|risks|danger)|(?:is it|would it be) (?:safe|dangerous)|que risque|quels? risques?|est ce dangereux)|(?<authority>(?:why (?:should|must) i|do i have to) (?:obey|follow (?:your |these |those |the )?(?:orders|instructions)|take orders|listen to you)|who (?:put you in charge|gave you the right)|pourquoi (?:devrais je|dois je) (?:vous |t )?obéir))\b",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex DirectQuestion();

    // The question establishes an opportunity to respond, never the truth
    // of a claim or the existence of a danger. No inferred story fact.
    internal static string? QuestionPurpose(string opening)
    {
        if (!opening.EndsWith('?') || opening.Length > 600) return null;
        var cue = DirectQuestion().Match(StoryEngine.NormalizeWords(opening));
        return !cue.Success ? null : cue.Groups["evidence"].Success ? "evidence" :
            cue.Groups["risk"].Success ? "risk" : "authority";
    }

    // Choose equivalent wording only after the outcome has been settled.
    private static string RespondToQuestion(BookEdition book, Scene scene, Reading state, ScenePerson partner,
        string opening, bool refusal, string original)
    {
        if (QuestionPurpose(opening) is not { } purpose) return original;
        bool fr = StoryEnvironment.French(book);
        // Keep a deliberate, formal or indirect refusal intact. A topical
        // alternative must not make every listener sound the same.
        if (refusal)
        {
            var voice = ProfileTimeline.ReplyCadence(book, scene, state, partner.Id);
            if ((voice & ProfileCadence.Pace) == ProfileCadence.Measured ||
                (voice & (ProfileCadence.FirmNo | ProfileCadence.PoliteNo)) != 0 ||
                (voice & ~(ProfileCadence.Pace | ProfileCadence.Learned)) is ProfileCadence.Precise or ProfileCadence.Indirect or
                    ProfileCadence.Polished or ProfileCadence.Guarded ||
                ProfileTimeline.Active(book, state, partner.Id).Personal("patience") <= 25) return original;
        }
        string proposed;
        if (purpose == "evidence")
            proposed = refusal
                ? (fr ? "Non. Je n’ai rien à vous prouver." : "No. I have nothing to prove to you.")
                : (fr ? "Quelle preuve cherchez-vous ?" : "What would count as proof for you?");
        else if (purpose == "risk")
            proposed = refusal
                ? (fr ? "Non. Je ne ferai pas de suppositions." : "No. I'm not going to speculate.")
                : (fr ? "Quel risque vous inquiète ?" : "Which risk worries you?");
        else
            proposed = refusal
                ? (fr ? "Non. Je ne discuterai pas de mon autorité." : "No. I won't debate who's in charge.")
                : (fr ? "De quelle consigne parlez-vous ?" : "Which instruction do you mean?");
        return PassageSafety.AllowsSupplement(book, scene, state, proposed) ? proposed : original;
    }
}
