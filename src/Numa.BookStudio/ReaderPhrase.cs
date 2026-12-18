using Numa.Core;

namespace Numa.BookStudio;

// In the editorial draft an alternative remains attached to the exact choice
// the reviewer saw. The published edition uses ordinary StoryAction aliases.
public sealed record ReaderPhrase(string Action,string Phrase)
{
    internal const string Instructions="""

        For a character scene in worldContext, optionally include "phrasings" next to "elements" in
        the scene plan. Supply up to eight {"action":"exact actionId from worldContext","phrase":"natural command"}.
        Give at most two alternatives per action in the language of that passage. Prefer first-person wording
        and idioms a reader might actually type. Use exactly the same subject, object, possessors, quantity,
        method, timing, destination and consequences. Do not abbreviate a complex choice, imply a discovery,
        anticipate an outcome, use unclear pronouns, or introduce other facts or interface instructions.
        """;
    internal const string Review="""

        Check each proposed alternative against the exact choice label and its local evidence. Add "phraseVerdicts"
        to the review, an array of booleans in proposed scene order then phrasings order. True only for an
        unambiguous paraphrase of that entire action and no other available or unavailable choice. Reject ambiguity,
        negation, changed targets, omissions, extra steps, hidden knowledge, additions and changes of capability.
        A false phrase verdict discards that phrase without invalidating the rest of the preparation.
        """;

    internal static AdaptedScene Attach(AdaptedScene scene,IReadOnlyList<ReaderPhrase> approved)
    {
        if (approved.Count==0) return scene;
        var choices=scene.Choices.Select(choice=>
        {
            var phrases=approved.Where(p=>p.Action==choice.Label).Take(2).ToArray();
            return choice.Phrasings!=null || phrases.Length==0 ? choice : choice with { Phrasings=phrases };
        }).ToList();
        return scene with { Choices=choices };
    }

    internal static List<string> Bind(AdaptedScene scene,SceneChoice choice)
    {
        if (choice.Phrasings is not { Count:>0 and <=2 }) return [];
        var occupied=scene.Choices.Select(c=>c.Label).Concat(scene.Choices.Select(c=>c.CallbackLabel))
            .Concat((scene.ItemUses ?? []).SelectMany(u=>u.Use.Aliases.Prepend(u.Use.Label)))
            .Where(s=>!string.IsNullOrWhiteSpace(s)).ToArray();
        var all=scene.Choices.SelectMany(c=>c.Phrasings ?? []).Where(p=>p?.Phrase!=null)
            .ToLookup(p=>StoryEngine.MatchText(p.Phrase),StringComparer.Ordinal);
        var result=new List<string>();
        foreach(var p in choice.Phrasings)
        {
            if (p?.Action!=choice.Label || p.Phrase is not { Length:>=3 and <=160 } text || text.Any(char.IsControl) ||
                text!=text.Trim() || text.IndexOfAny(['"','“','”','«','»',';',':','{','}'])>=0 ||
                ReaderIntentions.IsControl(ReaderIntentions.Normalize(text))) continue;
            var key=StoryEngine.MatchText(text);
            if (!key.Contains(' ') || occupied.Any(s=>ReaderIntentions.EquivalentCommands(text,s)) ||
                all[key].Count()!=1 || all.SelectMany(g=>g).Any(other=>other.Action!=choice.Label &&
                    ReaderIntentions.EquivalentCommands(text,other.Phrase))) continue;
            try { ReaderIntentions.ValidateUtterance(text); }
            catch (InvalidOperationException) { continue; }
            result.Add(text);
        }
        return result;
    }
}
