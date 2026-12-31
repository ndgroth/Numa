using Numa.Core;
using System.Text.RegularExpressions;

namespace Numa.Web.Services;

public enum NotebookSection { People, Places, Possessions, Correspondence, Calendar, Discoveries, Conversations }
public sealed record ReadingSubject(string Text, NotebookSection? Section, string Name, IReadOnlyList<ChoiceCard> Choices);

// The browser receives a vocabulary, never the action pool. The small menu
// for a selected word is resolved against this reading and this segment.
public static partial class ReaderSubjects
{
    internal const int MaximumAdditionalChoices = 24;

    internal static IReadOnlyList<ChoiceCard> AdditionalChoices(BookEdition book, Scene scene, Reading state,
        IReadOnlyList<StoryAction>? pool, IReadOnlyList<ChoiceCard>? saved)
    {
        if (pool is not { Count: > 0 and <= 128 } || !ReaderIntentions.Available(scene, state) ||
            ReaderIntentions.Freedom(state) == NarrativeFreedom.Faithful || PovChoices.IsPicker(book, scene)) return [];
        return pool.Where(a => saved?.Any(c => c.Id == a.Id || c.Label.Equals(a.Label, StringComparison.OrdinalIgnoreCase)) != true &&
                a.Label.Length is > 0 and <= 200 && !a.Label.Any(char.IsControl) &&
                a.To != "choose-viewpoint" && !ReadingControls.Utility(a))
            .OrderByDescending(a => a.IsReplyFollowUp).Where(a => StoryEngine.MatchAction(pool, a.Label) == a.Id &&
                PassageSafety.Allows(book, scene, state, a.Label))
            .Take(MaximumAdditionalChoices).Select(ChoiceCard.From).ToArray();
    }

    private static readonly HashSet<string> Ignore = new((
        "the and for when with from same his her him their them you its your this that those before after about " +
        "whether what why where how have has someone anyone some other while over into around inside outside " +
        "again next now here there then across side last right left start keep back first take make give follow " +
        "until both each must still one two three four down come through out use put own time ask tell let " +
        "instead without change away more stop press look try another continue read turn examine see write " +
        "open shut finish private together reply under begin choice find say send done give did would should " +
        "les une des dans par pour avec sur son ses cette qui aux lui elle vous nous faire aller puis avant"
        ).Split(' '), StringComparer.OrdinalIgnoreCase);

    [GeneratedRegex(@"[\p{L}\p{M}\p{N}]+", RegexOptions.CultureInvariant)]
    private static partial Regex Words();
    public static IEnumerable<string> Terms(string text) => Words().Matches(text).Select(m => m.Value)
        .Where(w => w.Length is >= 3 and <= 50 && !Ignore.Contains(w) && w.Any(char.IsLetter));
    public static bool Mentions(string text, string name) =>
        Terms(name).Any(term => Words().Matches(text).Any(match => Same(term, match.Value)));
    private static bool Same(string left, string right) =>
        left.Equals(right, StringComparison.OrdinalIgnoreCase) ||
        left.Length >= 3 && (left + "s").Equals(right, StringComparison.OrdinalIgnoreCase) ||
        right.Length >= 3 && (right + "s").Equals(left, StringComparison.OrdinalIgnoreCase);

    // Notebook and conversation shortcuts have no physical page position.
    // End-of-passage choices stay in the paginated menu and action browser.
    private static IEnumerable<ChoiceCard> Shortcuts(ReadingView view)
    {
        foreach (var card in view.Choices)
            if (view.DecisionHints.GetValueOrDefault(card.Id)?.RequiresFinalPage != true) yield return card;
        if (view.Plans is not { } plans) yield break;
        foreach (var card in plans.RelatedActions)
            if (view.ChoiceWindows?.ContainsKey(card.Id) != true ||
                plans.RelatedHints?.Value.GetValueOrDefault(card.Id)?.RequiresFinalPage != true) yield return card;
    }

    // Keep earned responses together, including those outside the saved main menu.
    // Only ordinary dialogue labels need a name match. The terms of an offer can
    // mention someone entirely different from the person who made it.
    public static IReadOnlyList<ChoiceCard> ConversationChoices(ReadingView view, DialoguePartner person, int segment,
        int? agreementOrigin = null)
    {
        if (view.Ended || view.Personas.Count != 0 || segment < 0 ||
            segment >= Math.Max(1, view.SourceSegments.Count) || view.SourceSegments.ElementAtOrDefault(segment)?.AfterParagraph != null ||
            !view.Contacts.Any(p => p.Id == person.Id && p.Name == person.Name)) return [];
        return Shortcuts(view)
            // Scope the calendar to the selected agreement before limiting the
            // list. Other replies to the same person can fill an entire menu.
            .Where(choice => agreementOrigin == null ||
                choice.ReplyAgreementOrigin == agreementOrigin && choice.ReplyRecipientId == person.Id)
            .Where(choice => MatchesContact(choice, person, view.Contacts, speechOnly: true))
            .OrderByDescending(choice => choice.ReplyRecipientId != null)
            .DistinctBy(choice => choice.Id).Take(StoryEngine.MaximumSuggestions).ToArray();
    }

    internal static bool MatchesContact(ChoiceCard choice, DialoguePartner person,
        IReadOnlyList<DialoguePartner> contacts, bool speechOnly)
    {
        if (choice.ReplyRecipientId is { } id)
            return id == person.Id && !id.StartsWith("alias:", StringComparison.Ordinal);
        if (speechOnly && choice.Label.Split(' ', 2)[0].ToLowerInvariant() is not ("say" or "tell" or "ask" or "explain" or "answer"
            or "thank" or "talk" or "speak" or "offer" or "reply" or "discuss" or "apologize" or "apologise"
            or "show" or "promise" or "disagree" or "demander" or "dire" or "répondre" or "parler")) return false;
        var words = Words().Matches(choice.Label).Skip(speechOnly ? 1 : 0).Select(m => m.Value).ToArray();
        bool Named(DialoguePartner contact) => Terms(contact.Name).Any(n => words.Contains(n, StringComparer.OrdinalIgnoreCase));
        if (!Named(person)) return false;
        var matches = contacts.Where(Named).ToArray();
        if (matches.Length == 1) return true;
        // A shared family name alone cannot identify a contact. An unambiguous
        // complete name still works when two people share part of their name.
        string phrase = " " + string.Join(" ", words) + " ";
        var exact = matches.Where(p => phrase.Contains(" " + string.Join(" ", Words().Matches(p.Name).Select(m => m.Value)) + " ",
            StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
        return exact is [var match] && match.Id == person.Id && Words().Matches(match.Name).Count > 1;
    }

    public static IReadOnlyDictionary<string,ReadingSubject> For(ReadingView view, int part)
    {
        var index = new Dictionary<string,ReadingSubject>(StringComparer.OrdinalIgnoreCase);
        if (view.Personas.Count > 0 || part < 0 || part >= Math.Max(1, view.SourceSegments.Count)) return index;
        var segment = view.SourceSegments.ElementAtOrDefault(part);
        var complete = segment?.AfterParagraph is null;
        IReadOnlyList<ChoiceCard> choices = !complete ? segment!.Choices :
            view.Ended ? [] : [..Shortcuts(view)];
        var blocks = segment?.Blocks ?? view.Passage;
        var visible = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var block in blocks)
        {
            visible.UnionWith(Terms(block.Text));
            if (block.Speaker != null) visible.UnionWith(Terms(block.Speaker));
        }

        void Link(string word, NotebookSection? section, string name)
        {
            if (index.Count >= 128 || !visible.Contains(word) || index.ContainsKey(word)) return;
            IEnumerable<ChoiceCard> related;
            if (section == NotebookSection.People)
            {
                var contacts = view.Contacts.Where(p => p.Name == name).Take(2).ToArray();
                related = contacts switch
                {
                    [var person] => choices.Where(c => MatchesContact(c, person, view.Contacts, speechOnly: false))
                        .OrderByDescending(c => c.ReplyRecipientId != null),
                    [] => choices.Where(c => c.ReplyRecipientId == null && Mentions(c.Label, name)),
                    _ => []
                };
            }
            else related = choices.Where(c => Mentions(c.Label, word));
            var actions = related.DistinctBy(c => c.Id).Take(StoryEngine.MaximumSuggestions).ToArray();
            if (section != null || actions.Length > 0) index.Add(word, new(word, section, name, actions));
        }

        var names = complete ? blocks.Select(b => b.Speaker).OfType<string>() : [];
        if (complete) names = view.Contacts.Select(c => c.Name).Concat(view.Portraits.Select(p => p.Name)).Concat(names);
        foreach (var group in names.Distinct().SelectMany(n => Terms(n).Select(word => (word,n)))
            .GroupBy(pair => pair.word, StringComparer.OrdinalIgnoreCase))
            if (group.Count() == 1) Link(group.Key, NotebookSection.People, group.First().n);

        if (complete)
        {
            foreach (var item in view.Inventory)
                foreach (var word in Terms(item).Where(w => !char.IsUpper(w[0])))
                    Link(word, NotebookSection.Possessions, item);
            foreach (var word in Terms(view.Location)) Link(word, NotebookSection.Places, view.Location);
        }
        foreach (var choice in choices)
        {
            foreach (var word in Words().Matches(choice.Label).Skip(1).Select(m => m.Value).Where(w =>
                w.Length is >= 3 and <= 50 && !Ignore.Contains(w) && w.Any(char.IsLetter)))
            {
                Link(word, null, word);
                if (word.EndsWith('s') && word.Length > 3) Link(word[..^1], null, word);
                else Link(word + "s", null, word);
            }
        }
        return index;
    }
}
