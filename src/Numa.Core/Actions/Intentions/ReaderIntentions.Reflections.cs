namespace Numa.Core;

// The proposal describes one private comparison. It cannot name a destination,
// grant knowledge, alter a possession or direct another actor.
public sealed record PersonalIntention(string Cue, string Evidence, string Label, string? Reflection)
{
    internal bool Grounded(string outcome)
    {
        static bool Line(string text) => text.Trim() == text && !text.Any(char.IsControl);
        return ReaderIntentions.CueError(Cue) == null &&
            Evidence is { Length: >= 8 and <= 240 } && Line(Evidence) && RecursIn(Evidence) &&
            Label is { Length: > 0 and <= 100 } && Line(Label) && RecursIn(Label) &&
            Reflection is { Length: > 0 and <= 380 } && Line(Reflection) && RecursIn(Reflection) &&
            RecursIn(outcome) && Reflection != outcome && !ReaderIntentions.IsControl(Label) &&
            Label.IndexOfAny([':', ';', '?']) < 0 && !CharacterDialogue.IsDirectUtterance(Label) &&
            !SpeechAttribution.QuotationRanges(Label).Any() && !SpeechAttribution.QuotationRanges(Reflection).Any();
    }

    // Retain the book's spelling. An overlapping fragment of another word
    // cannot fire the cue, even if the submitted evidence clips that word.
    internal bool RecursIn(string text) => WorldStudy.FindPhrase(text,Cue,StringComparison.Ordinal) >= 0;
}

public static partial class ReaderIntentions
{
    public const int MaximumCueLength = 64;

    // Show literal overlap with the request, without searching another scene.
    // A phrase is never a prediction that the book will use it again.
    internal static string[] SharedPhrases(string request, string passage)
    {
        var terms = request.Split([' ','.',',','!','?',':',';','“','”','"'],StringSplitOptions.RemoveEmptyEntries);
        var results = new List<string>(StoryEngine.MaximumSuggestions);
        for (int i = 0; i < terms.Length && results.Count < StoryEngine.MaximumSuggestions; i++)
        {
            for (int count = Math.Min(4,terms.Length - i); count > 0; count--)
            {
                string text = string.Join(" ",terms,i,count);
                if (CueError(text) != null) continue;
                int at = WorldStudy.FindPhrase(passage,text,StringComparison.OrdinalIgnoreCase);
                if (at < 0) continue;
                results.Add(passage.Substring(at,text.Length));
                i += count-1;
                break;
            }
        }
        return results.OrderByDescending(c => c.Length).ToArray();
    }

    // A future reminder is different from asking what already happened.
    // The overlap may omit part of a description. Show the exact wording
    // before saving anything and let the reader decide what to follow.
    internal static string? ForLater(string request)
    {
        var text = request.TrimEnd('.', '!');
        foreach (var prefix in new[] { "remember ", "memorize ", "memorise ", "retenir ", "mémoriser " })
        {
            if (!text.StartsWith(prefix,StringComparison.OrdinalIgnoreCase) ||
                text.StartsWith("remember to ",StringComparison.OrdinalIgnoreCase)) continue;
            foreach (var suffix in new[] { " for later", " for next time", " pour plus tard", " pour la prochaine fois" })
                if (text.EndsWith(suffix,StringComparison.OrdinalIgnoreCase) && text.Length > prefix.Length+suffix.Length)
                    return text[prefix.Length..^suffix.Length].Trim();
        }
        return null;
    }

    public static string? CueError(string cue) =>
        cue is { Length: >= 4 and <= MaximumCueLength } && cue.Any(char.IsLetter) &&
        char.IsLetterOrDigit(cue[0]) && char.IsLetterOrDigit(cue[^1]) &&
        cue.All(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '\'' or '’' ||
            char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.NonSpacingMark)
        ? null : "Use 4–64 characters. Copy a word or phrase without surrounding punctuation.";

    // A phrase marked by the reader compares two literal excerpts. It never
    // asks a writer to interpret either one and cannot inject a reflection.
    internal static (StoryAction Action, Reading State) Notice(BookEdition book, Reading state, string cue)
    {
        var scene = book.FindScene(state.SceneId)!.At(state);
        if (CueError(cue) is { } error) throw new InvalidOperationException(error);
        var fr = StoryEnvironment.French(book);
        if (Comparison(book,scene,state,cue) is not { } comparison)
            throw new InvalidOperationException("Copy the exact words from this character’s current passage.");
        var action = new StoryAction
        {
            Id = "reader:instruction", Label = fr ? $"Retenir {cue}" : $"Notice {cue} again",
            Passage = fr ? $"Si « {cue} » revient, vous pourrez comparer les deux passages." :
                $"If “{cue}” appears again, you can compare the two passages.",
            Directive = new(state.Revision+1,scene.ViewpointId,"reflection",comparison.Label) { Intention = comparison },
            IsReaderControl = true, Quiet = true
        };
        return (action,StoryEngine.ApplyResolved(book,state,action));
    }

    internal static PersonalIntention? Comparison(BookEdition book, Scene scene, Reading state, string cue)
    {
        if (CueError(cue) != null || !CanReflect(book,scene,state) ||
            WorldStudy.Excerpt(SceneContinuity.Passage(scene,state),cue,exact:true) is not { } evidence) return null;
        var label = StoryEnvironment.French(book) ? $"Comparer les passages sur {cue}" : $"Compare the passages about {cue}";
        if (Pending(scene,state,book).Any(d => d.Intention?.Cue == cue || EquivalentCommands(d.Text,label)) ||
            !PassageSafety.Allows(book,scene,state,label) || !PassageSafety.Allows(book,scene,state,evidence)) return null;
        return new(cue,evidence,label,null);
    }

    internal static Reading RememberDecision(Scene scene, Reading state, PersonalIntention intention)
    {
        var entry = new ReaderDirective(state.Revision,scene.ViewpointId,"reflection",intention.Label)
            { Intention = intention };
        return state with { Directives = [..state.Directives,entry] };
    }

    internal static bool CanReflect(BookEdition book, Scene scene, Reading state) =>
        Available(scene,state) && Freedom(state) == NarrativeFreedom.Free && scene.ReplyReturn == null &&
        CapacityError(Pending(scene,state,book).Count()) == null;

    internal static bool CanRemember(BookEdition book, Scene scene, Reading state, PersonalIntention intention,
        string outcome, ItemContinuity items)
    {
        if (intention.Reflection == null) return Comparison(book,scene,state,intention.Cue) == intention;
        if (!CanReflect(book,scene,state) || !intention.Grounded(outcome) ||
            Pending(scene,state,book).Any(d => EquivalentCommands(d.Text,intention.Label) || d.Intention?.Cue == intention.Cue))
            return false;
        var passage = SceneContinuity.Passage(scene,state);
        return passage.Contains(intention.Evidence,StringComparison.Ordinal) && intention.RecursIn(passage) &&
            !StoryEngine.NamesPreparedAction(book,state,intention.Label) &&
            !WorldLaws.NamesOperation(scene,intention.Label) &&
            PassageSafety.Check(book,scene,state,intention.Label,items:items) == null &&
            PassageSafety.Check(book,scene,state,intention.Reflection,items:items) == null;
    }

    // The immutable decision receipt and its still-current memory must agree.
    // Correcting that memory, or forking before the decision, retires the offer.
    private static bool RetainsDecision(Reading state, ReaderDirective entry)
    {
        int revision = entry.Revision;
        if (revision < 1 || revision > state.Revision || revision > state.Turns.Count ||
            entry.Intention is not { } intention || entry.Text != intention.Label) return false;
        var turn = state.Turns[revision - 1];
        if (turn.Revision != revision || turn.FromSceneId != turn.SceneId) return false;
        if (intention.Reflection == null && (CueError(intention.Cue) != null ||
            intention.Evidence is not { Length: > 0 and <= 240 } || !intention.RecursIn(intention.Evidence))) return false;
        if (turn.ActionId == "reader:instruction") return intention.Reflection == null;
        // Studio keeps old turn identities but compacts their display text.
        return turn.ActionId == "reader-detour" &&
            state.CharacterMemories.Exists(m => m.Revision == revision && m.SceneId == turn.SceneId &&
                m.CharacterId == entry.ActorId && m.SubjectId == entry.ActorId &&
                m.Kind == "observed-detail" && (turn.Passage.Length == 0 || m.Item == turn.Passage) &&
                (intention.Reflection == null || intention.Grounded(m.Item)));
    }

    private static bool SameHistory(BookEdition book, Scene scene, Reading state, ReaderDirective entry) =>
        book.FindScene(state.Turns[entry.Revision - 1].SceneId) is { } origin &&
        origin.ViewpointId == scene.ViewpointId && origin.HistoryScope == scene.HistoryScope &&
        origin.Chapter <= scene.Chapter;

    internal static IEnumerable<ReaderDirective> EarlierIntentions(BookEdition book,Scene scene,Reading state) =>
        Pending(scene,state,book).Where(d => d.Intention != null && state.Turns[d.Revision-1].SceneId != scene.Id);

    internal static void OfferReflections(BookEdition book, Scene scene, Reading state, List<StoryAction> allowed)
    {
        if (state.Directives.Count == 0 || Freedom(state) != NarrativeFreedom.Free) return;
        string? visible = null;
        Lazy<SemanticGraph>? graph = null;
        ItemContinuity? items = null;
        foreach (var entry in EarlierIntentions(book,scene,state))
        {
            var intention = entry.Intention!;
            visible ??= SceneContinuity.Passage(scene,state);
            var current = WorldStudy.Excerpt(visible,intention.Cue,exact:true);
            MemoryMatch? match = null;
            if (current == null)
            {
                graph ??= new(() => SemanticWorld.For(book,state,visible));
                match = ReadingConnections.Reviewed(state,scene,entry.Revision,visible) ??
                    ReadingConnections.Offline(book,scene,state,ReadingConnections.Prior(state,entry),visible,graph);
                if (match == null || match.Revision != entry.Revision || match.Heading(false) == null ||
                    !visible.Contains(match.Quote,StringComparison.Ordinal)) continue;
                current = match.Quote;
            }
            // A reflection written for a literal recurrence cannot describe
            // a new, differently worded event. Let the reader see both texts.
            var response = match == null ? intention.Reflection : null;
            if (response == null)
                response = ReadingConnections.Compare(book,intention.Evidence,current,match);
            else
            {
                items ??= ItemContinuity.For(scene,state,visible[..Math.Min(1000,visible.Length)],true,style:book.NarrativeStyle);
                if (PassageSafety.Check(book,scene,state,intention.Label,items:items) != null ||
                    PassageSafety.Check(book,scene,state,response,items:items) != null) continue;
            }
            // Only a verbatim comparison may cite the earlier excerpt for
            // disclosure. Generated prose must stand on its own today.
            ConsequenceActions.TryOffer(book,scene,state,allowed,new()
            {
                Id = FormattableString.Invariant($"reader:reflect-{entry.Revision}"),
                Label = intention.Label, Passage = response, FulfillsIntention = entry.Revision,
                FollowUp = FollowUpKind.Recall, IsReaderControl = true, Quiet = true, Connection = match
            }, earlierExcerpt: match != null || intention.Reflection == null ? intention.Evidence : null);
        }
    }

    internal static bool NamesPendingReflection(BookEdition book, Scene scene, Reading state, string request) =>
        state.Directives.Count != 0 && Pending(scene,state,book).Any(d => d.Intention != null &&
            StoryEngine.MatchText(request) == StoryEngine.MatchText(d.Text));
}
