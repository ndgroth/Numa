using System.Text;
using System.Text.RegularExpressions;

namespace Numa.Core;

public enum PassageIssue { InvalidText, Condition, Placement, Custody, Disclosure }

// These checks have access to the private edition. The model reviewing a proposed
// line gets only the evidence available to the speaker or viewpoint.
public static partial class PassageSafety
{
    // Both presentations earn the same citations. A shortened presentation
    // must contain every passage anchor that would be credited on departure.
    // Public guidance cannot be used to reveal a conditional discovery.
    internal static bool AllowsBrief(BookEdition book,Scene scene,Reading state,string summary)
    {
        if (scene.Interior is {} moment && !summary.Contains(moment.Cue,StringComparison.Ordinal) ||
            scene.LiteraryCues.Any(c=>!summary.Contains(c.Quote,StringComparison.Ordinal)) ||
            scene.Perspectives.Any(p=>!summary.Contains(p.Quote,StringComparison.Ordinal))) return false;
        return AllowsSupplement(book,scene,state,summary);
    }

    internal static bool AllowsSupplement(BookEdition book,Scene scene,Reading state,string text)
    {
        if (!Allows(book,scene,state,text)) return false;
        if (book.EventRules.Count==0) return true;
        var words=" "+Words(text)+" ";
        var visible=SceneContinuity.Passage(scene,state);
        foreach (var rule in book.EventRules)
        foreach (var discovery in rule.Discoveries)
        {
            if (!words.Contains(" "+Words(discovery.Text)+" ",StringComparison.Ordinal) ||
                visible.Contains(discovery.Text,StringComparison.Ordinal)) continue;
            if (!state.CharacterMemories.TakeLast(4096).Any(m=>m.CharacterId==scene.ViewpointId &&
                m.Kind=="event-observation" && m.EventId==rule.Id && m.Item==discovery.Text &&
                m.Revision<=state.Revision && KnowledgeHistory.Current(state,m))) return false;
        }
        return true;
    }

    // A reunion can refer to an encounter much older than the recent memories
    // checked for general prose. Neither private line belongs in its public cues.
    internal static bool AllowsReunion(BookEdition book, Scene scene, Reading state, CharacterMemory memory, string text)
    {
        var words = " " + Words(text) + " ";
        bool Reveals(string? value) => value != null && Words(value) is { Length: > 0 } phrase &&
            words.Contains(" " + phrase + " ", StringComparison.Ordinal);
        return !Reveals(memory.Item) && !Reveals(memory.Emotion) && Allows(book, scene, state, text);
    }

    public static bool Allows(BookEdition book, Scene scene, Reading state, string candidate, string? approvedOutcome = null,
        string? visiblePassage = null) =>
        Check(book,scene,state,candidate,approvedOutcome,visiblePassage) is null;

    public static PassageIssue? Check(BookEdition book, Scene scene, Reading state, string candidate,
        string? approvedOutcome = null, string? visiblePassage = null, ItemContinuity? items = null) =>
        CheckText(book,scene,state,candidate,approvedOutcome,visiblePassage,items,null);

    // Authorize only the selected gesture during its own exchange. Treating
    // it as an approved outcome would also authorize facts hidden inside it.
    internal static bool AllowsCue(BookEdition book,Scene scene,Reading state,ConversationSubtext cue) =>
        CheckText(book,scene,state,cue.Cue,null,null,null,cue)==null;

    private static PassageIssue? CheckText(BookEdition book,Scene scene,Reading state,string candidate,
        string? approvedOutcome,string? visiblePassage,ItemContinuity? items,ConversationSubtext? delivering)
    {
        if (string.IsNullOrWhiteSpace(candidate) || candidate.Length > 2400 ||
            candidate.Any(c => char.IsControl(c) && c is not ('\n' or '\r' or '\t'))) return PassageIssue.InvalidText;
        var passage = visiblePassage ?? SceneContinuity.Passage(scene,state);
        scene = scene.At(state);
        var words = Words(candidate);
        if (words.Length == 0) return PassageIssue.InvalidText;
        // A missing model attribution must not bypass the restrictions on the
        // speaking cast. Use the same grammatical attribution as the reader.
        if (SpeechAttribution.QuotationRanges(candidate).Any() &&
            (!CharacterDialogue.CanQuote(scene,scene.ViewpointId) ||
             scene.People.Any(p => !CharacterDialogue.CanQuote(scene,p.Id))))
        {
            var cast = DialogueCast.Candidates(book,scene,DialogueCast.For(book,scene));
            if (SpeechAttribution.Find(candidate,cast).Any(s => !CharacterDialogue.CanQuote(scene,s.CharacterId)))
                return PassageIssue.Disclosure;
        }
        var padded = " " + words + " ";
        bool Includes(string phrase) => phrase.Length > 0 && padded.Contains(" " + phrase + " ",StringComparison.Ordinal);
        PassageIssue? ObsoleteClaim(Scene at)
        {
            if (SceneContinuity.ChangedClaims(at,state) is not { } changed) return null;
            foreach (var index in changed)
                if (Includes(Words(at.Claims[index].Quote)))
                    return at.Claims[index] is SituationClaim ? PassageIssue.Condition : PassageIssue.Placement;
            return null;
        }
        if (ObsoleteClaim(scene) is { } local) return local;
        if (state.SceneId != scene.Id && book.ScenesById.TryGetValue(state.SceneId,out var destination) &&
            ObsoleteClaim(destination) is { } stale) return stale;

        string? evidence = null;
        bool Disclosed(string phrase)
        {
            evidence ??= " " + Words(passage) + "  " + Words(approvedOutcome ?? "") + " ";
            return evidence.Contains(" " + Words(phrase) + " ",StringComparison.Ordinal);
        }
        bool Hidden(string? text) => text!=null && Includes(Words(text)) && !Disclosed(text);
        if (CharacterReality.Concealed(scene,state,candidate,hideAbsent:false) ||
            CharacterReality.ExposesPrivate(scene,state,Hidden,delivering)) return PassageIssue.Disclosure;
        if (scene.World is { } world)
        {
            if (world.Body?.Wardrobe != null && Wardrobe.RevealsHidden(scene,state,text => Includes(Words(text))))
                return PassageIssue.Disclosure;
            // Generated dialogue, detours and prose carry a physical frame.
            // They cannot claim the outcome of another possible operation.
            if (items!=null && world.Laws!=null && WorldLaws.OutcomeClaims(scene)
                .Any(line=>Includes(Words(line)) && !Disclosed(line))) return PassageIssue.Condition;
            if (world.Social is { } social)
            {
                bool Mentions(string? line) => line != null && Includes(Words(line)) && !Disclosed(line);
                if (social.Experiences.Any(e=>Mentions(e.Association))) return PassageIssue.Disclosure;
                foreach (var shift in social.Profiles)
                    if (Mentions(shift.Detail) && (shift.ActorId != scene.ViewpointId ||
                        !SocialDynamics.Active(scene,state,shift))) return PassageIssue.Disclosure;
                foreach (var rule in social.Conversations)
                {
                    if (Mentions(rule.Goal)) return PassageIssue.Disclosure;
                    foreach (var beat in rule.Beats)
                    {
                        if (beat.Inference is { } estimate && Mentions(estimate.Text) &&
                            (beat.ToId != scene.ViewpointId || !SocialDynamics.Expects(state,scene.ViewpointId,estimate)))
                            return PassageIssue.Disclosure;
                        foreach (var privateLine in new[] { beat.Association,beat.MisunderstoodAs })
                            if (Mentions(privateLine) && (beat.ToId != scene.ViewpointId ||
                                !state.SocialHistory.Exists(s=>s.ActorId == scene.ViewpointId && s.SceneId == scene.Id &&
                                    s.Key==rule.Key && s.Detail==privateLine))) return PassageIssue.Disclosure;
                    }
                }
            }
            foreach (var track in world.Development ?? [])
            {
                var before = Includes(Words(track.Below)) && !Disclosed(track.Below);
                var after = Includes(Words(track.AtOrAbove)) && !Disclosed(track.AtOrAbove);
                if (!before && !after) continue;
                if (track.Actor(scene) != scene.ViewpointId || !CharacterGrowth.Known(scene,state,track))
                    return PassageIssue.Disclosure;
                if (CharacterGrowth.Meets(scene,state,track) ? before : after) return PassageIssue.Condition;
            }
            foreach (var cue in world.Perceptions)
                if (!WorldRules.Perceivable(scene,state,cue) && Includes(Words(cue.Text)) && !Disclosed(cue.Text))
                    return PassageIssue.Disclosure;
            foreach (var exposure in world.Exposures)
                if (Includes(Words(exposure.Observation)) && !Disclosed(exposure.Observation) &&
                    !WorldRules.Observations(scene,state).Contains(exposure.Observation,StringComparer.Ordinal))
                    return PassageIssue.Condition;
        }
        string[]? statements = null;
        bool Asserted(string phrase)
        {
            statements ??= Assertions(candidate).Select(s => " " + Words(s) + " ").ToArray();
            return statements.Any(s => s.Contains(" " + phrase + " ",StringComparison.Ordinal));
        }
        bool Visible(FactDefinition f) => state.Facts.Contains(f.Id) &&
            (FactVisibility.ForViewpoint(f,scene) || f.Fixture is { } fixture && scene.Fixtures.Contains(fixture));
        var tokens = words.Split(' ',StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.Ordinal).ToArray();
        foreach (var token in tokens)
        foreach (var trait in book.PrivateTraits[token])
        {
            if (!Includes(trait) || Disclosed(trait)) continue;
            if (!StoryEngine.ViewpointTraits(book,scene,state).Any(t => Words(t) == trait) &&
                (delivering==null || Words(delivering.Cue)!=trait) &&
                !CharacterReality.RecallsSubtext(book,scene,state,line=>Words(line)==trait))
                return PassageIssue.Disclosure;
        }
        foreach (var token in tokens)
        foreach (var entry in book.DisclosureIndex[token])
        {
            if (!Includes(entry.Phrase) || entry.Facts.Any(Visible)) continue;
            if (entry.Facts.All(f => f.Fixture is { } fixture && scene.Fixtures.Contains(fixture)) &&
                !Asserted(entry.Phrase)) continue;
            // The current value of a particular fixture or relationship supersedes
            // a description from the source passage, including a different wording.
            if (entry.Facts.Any(f => book.ExclusiveFacts.TryGetValue(f.Id,out var alternatives) &&
                alternatives.Any(state.Facts.Contains))) return PassageIssue.Condition;
            if (!Disclosed(entry.Phrase)) return PassageIssue.Disclosure;
        }
        if (AccessLanguage.Conflicts(book,scene,state,candidate,passage,approvedOutcome)) return PassageIssue.Condition;
        foreach (var item in state.PersonalItems)
        {
            if (item.HolderId == scene.ViewpointId || !Includes(Words(item.Name)) || Disclosed(item.Name)) continue;
            if ((item.Placement is not null || item.SourceId is not null) && IncidentalActions.VisibleInScene(scene,item)) continue;
            if (!state.CharacterMemories.Any(m => m.CharacterId == scene.ViewpointId && m.ItemId == item.Id)) return PassageIssue.Disclosure;
        }
        // A listener's internal reaction is a separate receipt from the outward
        // gesture. Never send that private line back to a model for approval.
        foreach (var memory in state.CharacterMemories.TakeLast(48))
            if (memory.CharacterId != scene.ViewpointId && memory.Kind == "emotional-encounter" &&
                Includes(Words(memory.Item)) && !Disclosed(memory.Item)) return PassageIssue.Disclosure;
        return items?.Contradicts(candidate,approvedOutcome) == true ? PassageIssue.Custody : null;
    }

    internal sealed record IndexedFact(string Phrase, FactDefinition[] Facts);

    // A reported possibility isn't a change to the physical world. Private
    // disclosures are checked separately, including inside dialogue.
    internal static IEnumerable<string> Assertions(string text)
    {
        var narrative = new StringBuilder(text);
        foreach (var quote in SpeechAttribution.QuotationRanges(text).Reverse())
            narrative.Remove(quote.Start.Value,quote.End.Value - quote.Start.Value).Insert(quote.Start.Value,' ');
        return Clauses().Split(narrative.ToString()).Select(s => s.Trim())
            .Where(s => s.Length > 0 && !s.EndsWith('?') && !s.EndsWith('？') && !NonAssertion().IsMatch(s));
    }

    [GeneratedRegex(@"(?<=[.!?…;。！？])\s*|\r?\n+|\s+(?:but|instead|yet|mais|pero)\s+",RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Clauses();

    [GeneratedRegex(@"\b(?:if|unless|suppose|imagined?|might|could|would|not|never|cannot|(?:did|does|do|is|was|ca|could|would)n['’]t|without|si|acaso|ne\s+\p{L}+\s+pas|sans)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NonAssertion();

    // Index once on load. A candidate only needs to check labels containing
    // one of its words, even in an edition with thousands of future facts.
    internal static ILookup<string,IndexedFact> Index(IEnumerable<FactDefinition> facts) =>
        facts.SelectMany(f => (f.Assertions ?? []).Prepend(f.Label).Select(text => (Fact:f,Text:text)))
            .GroupBy(e => Words(e.Text),StringComparer.Ordinal).Where(g => g.Key.Length > 0)
            .Select(g => new IndexedFact(g.Key,g.Select(e => e.Fact).Distinct().ToArray()))
            .ToLookup(e => e.Phrase.Split(' ').MaxBy(word => word.Length)!,StringComparer.Ordinal);

    // A profile may contain a private intention that is not represented by
    // a fact. Match complete phrases, never isolated adjectives or names.
    internal static ILookup<string,string> IndexTraits(BookEdition book) =>
        book.Characters.SelectMany(c => c.ViewpointTraits).Concat(book.Scenes.SelectMany(s => s.ViewpointTraits))
            .Concat(book.Scenes.SelectMany(s=>s.World?.Reality is {} rules
                ? rules.Subtext.SelectMany(c=>c.Observation==null ? new[]{c.Intention} :
                    new[]{c.Intention,c.Cue,rules.Impressions.FirstOrDefault(i=>i.ObserverId==s.ViewpointId &&
                        i.Key==c.Observation)?.Interpretation}.OfType<string>())
                : []))
            .Select(Words).Where(t => t.Count(c => c == ' ') >= 2).Distinct(StringComparer.Ordinal)
            .ToLookup(t => t.Split(' ').MaxBy(word => word.Length)!,StringComparer.Ordinal);

    // Preserve combining marks. For scripts commonly written without word spaces,
    // a fact can be embedded in a longer run of characters or followed by a particle.
    private static string Words(string value)
    {
        var normalized = value.Normalize(NormalizationForm.FormKC).ToLowerInvariant();
        return Separators().Replace(Unspaced().Replace(normalized," $& ")," ").Trim();
    }

    [GeneratedRegex(@"[^\p{L}\p{N}\p{M}]+",RegexOptions.CultureInvariant)]
    private static partial Regex Separators();

    [GeneratedRegex(@"[\u0E00-\u0EFF\u1000-\u109F\u1780-\u17FF\u3040-\u30FF\u3400-\u9FFF\uF900-\uFAFF]|[\uD840-\uD87F][\uDC00-\uDFFF]")]
    private static partial Regex Unspaced();
}
