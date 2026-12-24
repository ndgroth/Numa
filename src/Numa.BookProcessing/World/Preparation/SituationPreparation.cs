using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Numa.Core;

namespace Numa.BookStudio;

// Source evidence stays in the editorial draft. An update cites the chosen
// outcome separately, since that branch may never occur in the manuscript.
public sealed record CitedSituation(string Key, string Label, string Kind, StudioEvidence Evidence,
    decimal? Value = null, string? Unit = null, string? Stage = null, string? CounterpartyId = null,
    IReadOnlyList<SituationUpdate>? Updates = null, SituationWording? Wording = null, decimal? Minimum = null, decimal? Maximum = null,
    string? ValueWords = null)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public CitedRoutine? Routine { get; init; }
}

public sealed record SituationUpdate(int Choice, string Contact, decimal? Delta = null, string? Stage = null,
    bool Close = false, bool RequireCurrent = false, string? DeltaWords = null);
public sealed record SituationWording(string Quote,string Alternative);

internal static partial class SituationPreparation
{
    internal static string? Problem(AdaptedScene scene, CitedSituation entry)
    {
        if (entry is null ||
            entry.Key is null || !KeyPattern().IsMatch(entry.Key) || !StudioSource.Short(entry.Label,120) ||
            !StudioSource.Short(entry.Kind,80) || entry.Evidence is null ||
            !StudioSource.Short(entry.Evidence.ParagraphId,500) || !StudioSource.Short(entry.Evidence.Quote,240) ||
            entry.CounterpartyId is { } other && (other == scene.Viewpoint || !scene.Present.Contains(other)))
            return "A situation needs a short label and kind, local evidence and a present counterpart if specified.";
        if (entry.Value.HasValue == (entry.Stage is not null) ||
            entry.ValueWords is not null && entry.Value is null ||
            entry.Value is decimal amount && (!ContainsAmount(entry.Evidence.Quote,amount,entry.ValueWords) ||
                amount < entry.Minimum || amount > entry.Maximum ||
                entry.Minimum is decimal min && min != 0 && !ContainsAmount(entry.Evidence.Quote,min) ||
                entry.Maximum is decimal max && !ContainsAmount(entry.Evidence.Quote,max)) ||
            entry.Unit is { } unit && (!StudioSource.Short(unit,40) || !entry.Evidence.Quote.Contains(unit,StringComparison.Ordinal)) ||
            entry.Stage is { } stage && (entry.Unit is not null || entry.Minimum.HasValue || entry.Maximum.HasValue ||
                !StageIn(entry.Evidence.Quote,stage)))
            return "Cite a literal quantity and its unit or a brief state description, without inventing a scale.";
        if (entry.Wording is not null && !HasSafeWording(scene, entry))
            return "A situation replacement needs one exact, independently replaceable assertion in the opening and neutral wording.";
        if (entry.Routine != null && RoutineProblem(scene,entry,entry.Routine) is { } problem) return problem;
        var updates = entry.Updates ?? [];
        if (scene.Viewpoint == FullBookCompiler.BaselineId && (updates.Count != 0 || entry.CounterpartyId is not null))
            return "The complete source route can record observations only.";
        if (updates.Count > 8 || updates.Any(u => u is null) || updates.DistinctBy(u => u.Choice).Count() != updates.Count)
            return "Give at most one update per choice for this situation.";
        foreach (var update in updates)
        {
            if (update.Choice < 0 || update.Choice >= scene.Choices.Count || !StudioSource.Short(update.Contact,350) ||
                !scene.Choices[update.Choice].Outcome.Contains(update.Contact,StringComparison.Ordinal))
                return "A proposed change needs an exact clause from the corresponding choice outcome.";
            if ((update.Delta.HasValue ? 1 : 0) + (update.Stage is null ? 0 : 1) + (update.Close ? 1 : 0) +
                (update.RequireCurrent ? 1 : 0) != 1 || update.RequireCurrent && !StatesValue(update.Contact,entry) ||
                update.DeltaWords is not null && update.Delta is null ||
                update.Delta is decimal delta && (entry.Value is null || delta == 0 ||
                    !ContainsAmount(update.Contact,Math.Abs(delta),update.DeltaWords) && !ContainsAmount(update.Contact,delta,update.DeltaWords) ||
                    !AllowedAmount(entry,delta)) ||
                update.Stage is { } next && (entry.Stage is null || next == entry.Stage || !StageIn(update.Contact,next)))
                return "A change must be a supported signed amount, an explicit new state or a completed resolution.";
        }
        return null;
    }

    internal static bool HasSafeWording(AdaptedScene scene, CitedSituation entry) => entry.Wording is { } wording &&
        StudioSource.Short(wording.Quote,240) && StudioSource.Short(wording.Alternative,500) &&
        !wording.Alternative.Any(char.IsControl) && StatesValue(wording.Quote,entry) &&
        !StatesValue(wording.Alternative,entry) &&
        NumberPattern().Matches(wording.Quote).Count <= (entry.Value.HasValue ? 1 : 0) &&
        !NumberPattern().IsMatch(wording.Alternative) && Position(scene.Passage,wording.Quote) >= 0;

    internal static bool Compatible(CitedSituation a, CitedSituation b) =>
        a.Kind == b.Kind && a.Label == b.Label && a.Unit == b.Unit && a.CounterpartyId == b.CounterpartyId &&
        a.Value.HasValue == b.Value.HasValue && a.Minimum == b.Minimum && a.Maximum == b.Maximum;

    internal static bool StatesValue(string passage,CitedSituation entry) =>
        entry.Value is decimal amount ? ContainsAmount(passage,amount,entry.ValueWords) || ContainsAmount(passage,amount) :
            StageIn(passage,entry.Stage!);

    private static int Position(string text,string quote)
    {
        int at = text.IndexOf(quote,StringComparison.Ordinal);
        if (at < 0 || text.LastIndexOf(quote,StringComparison.Ordinal) != at ||
            SpeechAttribution.QuotationRanges(text).Any(q => q.Start.Value < at + quote.Length && q.End.Value > at)) return -1;
        return at;
    }

    internal static string Id(string viewpoint,string key) =>
        "situation-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{viewpoint}/{key}")).AsSpan(0,12));

    internal static bool AllowedAmount(CitedSituation entry,decimal delta)
    {
        try
        {
            var result = entry.Value!.Value + delta;
            return result - entry.Value == delta && result - delta == entry.Value &&
                !(result < entry.Minimum || result > entry.Maximum);
        }
        catch (OverflowException) { return false; }
    }

    internal static bool HasAlternative(AdaptedScene scene, IReadOnlyList<CitedSituation> entries)
    {
        var affected = entries.SelectMany(e => e?.Updates ?? []).OfType<SituationUpdate>().Select(u => u.Choice).ToHashSet();
        if (scene.World is { } world)
        {
            var gates = (world.Requirements ?? []).Select(c => c?.Rule?.ActionId)
                .Concat((world.Contexts ?? []).Select(c => c?.Rule?.ActionId))
                .Concat((world.Opportunities ?? []).SelectMany(o => o?.Rule?.ControlledActions() ?? []))
                .Concat((world.Reality?.Rule?.Gates ?? []).Select(g=>g?.ActionId))
                .Concat((world.Body?.Rule?.Demands ?? []).Select(d=>d?.ActionId))
                .Concat((world.Social?.Requirements ?? []).Select(c=>c?.Rule?.ActionId))
                  .Concat((world.Laws ?? []).SelectMany(l=>l?.Rule?.Governs ?? []))
                .Concat((world.Development ?? []).SelectMany(c => (c?.Rule?.Before ?? []).Concat(c?.Rule?.After ?? [])))
                .Concat((world.Routes ?? []).Where(c => c?.Rule?.RequiresFact != null || c?.Rule?.BlockedBy is { Count:>0 })
                    .Select(c => c.Rule.ActionId)).ToHashSet(StringComparer.Ordinal);
            foreach (var (index,choice) in scene.Choices.Index())
                if (gates.Contains(choice.Label)) affected.Add(index);
        }
        return affected.Count == 0 || scene.Choices.Index().Any(pair =>
            !affected.Contains(pair.Index) && !pair.Item.Local && !pair.Item.OptionalInteraction &&
            pair.Item.Requires.Count == 0 && pair.Item.Forbids.Count == 0 && pair.Item.Held is null &&
            pair.Item.Object is null && pair.Item.Exchange is null && pair.Item.Handoff is null &&
            pair.Item.ArcRequires.Count == 0 && pair.Item.BeliefRequires is null &&
            pair.Item.SituationRequires is not { Count: > 0 } && pair.Item.SituationChanges is not { Count: > 0 });
    }

    private static bool StageIn(string text,string stage) =>
        StudioSource.Short(stage,180) && !stage.Any(char.IsControl) && text.Contains(stage,StringComparison.Ordinal);

    private static bool ContainsAmount(string text,decimal value,string? words = null)
    {
        if (words is not null)
            return StudioSource.Short(words,120) && words.Any(char.IsLetter) && !words.Any(char.IsDigit) &&
                text.Contains(words,StringComparison.Ordinal);
        foreach (Match match in NumberPattern().Matches(text))
        {
            var token = match.Value.Replace(',','.').Replace('−','-');
            // Three digits after a separator could represent thousands. Leave
            // ambiguous amounts to explicit authoring and independent review.
            var dot = token.IndexOf('.');
            if (dot >= 0 && token.Length - dot == 4) continue;
            if (decimal.TryParse(token,NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out var number) && number == value)
                return true;
        }
        return false;
    }

    [GeneratedRegex(@"(?<![\d.,+−-])[+−-]?\d+(?:[.,]\d+)?(?!\d|[.,]\d)",RegexOptions.CultureInvariant)]
    private static partial Regex NumberPattern();
    [GeneratedRegex(@"^[a-z0-9][a-z0-9-]{0,59}$",RegexOptions.CultureInvariant)]
    private static partial Regex KeyPattern();

    internal static StudioDraft Compile(StudioDraft draft)
    {
        if (!draft.Scenes.Any(s => s.SituationEvidence is { Count: > 0 })) return draft;
        var definitions = new List<SituationDefinition>(draft.Situations);
        var scenes = draft.Scenes.ToArray();
        var observations = scenes.Index().SelectMany(pair => (pair.Item.SituationEvidence ?? [])
            .Select(entry => (pair.Index,pair.Item.Viewpoint,pair.Item.Order,Entry:entry)));
        foreach (var group in observations.GroupBy(row => (row.Viewpoint,row.Entry.Key)))
        {
            var ordered = group.OrderBy(row => row.Order).ToArray();
            var first = ordered[0].Entry;
            if (ordered.Skip(1).Any(row => row.Entry.Routine != null))
                throw new InvalidDataException("A site routine must begin at the first observation of its measure.");
            var id = Id(group.Key.Viewpoint,first.Key);
            // Ordinals are internal identities. Only the exact source-language
            // descriptions of stages are visible, with no manufactured percentages.
            var levels = ordered.SelectMany(row => (row.Entry.Updates ?? []).Select(u => u.Stage).Prepend(row.Entry.Stage))
                .OfType<string>().Distinct(StringComparer.Ordinal).Select((label,index) => new SituationLevel(index,label)).ToArray();
            var values = levels.ToDictionary(level => level.Label,level => level.From,StringComparer.Ordinal);
            definitions.Add(new(id,group.Key.Viewpoint,first.Label)
            {
                Kind=first.Kind, Unit=first.Unit, CounterpartyId=first.CounterpartyId, Evidence=first.Evidence.ParagraphId,
                Minimum=first.Value.HasValue ? first.Minimum : 0, Maximum=first.Value.HasValue ? first.Maximum : levels.Length - 1,
                ShowValue=first.Value.HasValue, Levels=levels
            });
            decimal? previous = null;
            foreach (var row in ordered)
            {
                var scene = scenes[row.Index];
                var entry = row.Entry;
                var initial = entry.Value ?? values[entry.Stage!];
                var seed = previous.HasValue && previous != initial
                    ? new SituationChange(id) { Set=initial, Follows=previous, Evidence=entry.Evidence.ParagraphId }
                    : new SituationChange(id) { Initialize=initial, Evidence=entry.Evidence.ParagraphId };
                previous = initial;
                var choices = scene.Choices.ToList();
                foreach (var update in entry.Updates ?? [])
                {
                    var choice = choices[update.Choice];
                    var change = new SituationChange(id)
                    {
                        Evidence=entry.Evidence.ParagraphId, Delta=update.Delta, Close=update.Close,
                        Set=update.Stage is { } stage ? values[stage] : null
                    };
                    var exact = entry.Stage is not null || update.RequireCurrent;
                    var guard = new SituationRequirement(id)
                    {
                        AtLeast=exact ? initial : null, AtMost=exact ? initial : null
                    };
                    choices[update.Choice] = choice with
                    {
                        SituationChanges=update.RequireCurrent ? choice.SituationChanges : [..choice.SituationChanges ?? [],change],
                        SituationRequires=[..choice.SituationRequires ?? [],guard]
                    };
                }
                scenes[row.Index] = scene with { Choices=choices, SituationChanges=[..scene.SituationChanges ?? [],seed] };
            }
        }
        return draft with { Situations=definitions, Scenes=scenes.ToList() };
    }

    internal static void BindClaims(BookEdition book,StudioDraft draft,ImportedBook source)
    {
        if (!draft.Scenes.Any(s => s.SituationEvidence?.Any(entry => entry.Wording is not null) == true)) return;
        var target = book.Scenes.ToDictionary(s => s.Id);
        var originals = book.Scenes.Where(s => s.ViewpointId == FullBookCompiler.BaselineId && !s.Ending)
            .ToDictionary(s => s.Chapter);
        var paragraphs = source.Chapters.SelectMany(c => c.Paragraphs).ToDictionary(p => p.Id);
        var candidates = new Dictionary<Scene,List<SituationClaim>>();
        foreach (var group in draft.Scenes.GroupBy(s => s.Viewpoint))
        foreach (var (index,episode) in group.OrderBy(s => s.Order).Index())
        {
            if (!target.TryGetValue($"role.{episode.Viewpoint}.{index + 1}",out var role)) continue;
            foreach (var entry in episode.SituationEvidence ?? [])
            {
                if (entry.Wording is not { } words) continue;
                var id = Id(episode.Viewpoint,entry.Key);
                var seed = episode.SituationChanges!.Single(c => c.SituationId == id);
                var claim = new SituationClaim(id,seed.Initialize ?? seed.Set!.Value,
                    Position(role.Passage,words.Quote),words.Quote,words.Alternative,seed.Follows);
                Add(role,claim);
                if (originals.TryGetValue(episode.Chapter,out var original) && original != role &&
                    entry.Evidence.Quote.Contains(words.Quote,StringComparison.Ordinal) &&
                    Position(paragraphs[entry.Evidence.ParagraphId].Text,words.Quote) >= 0)
                    Add(original,claim with { Start=Position(original.Passage,words.Quote) });
            }
        }
        foreach (var (scene,claims) in candidates)
        {
            foreach (var candidate in claims.Distinct().OrderBy(c => c.Start))
                if (!claims.Any(c => c != candidate && Overlaps(candidate,c.Start,c.Quote.Length)))
                    scene.SituationClaims.Add(candidate);
        }

        static bool Overlaps(SituationClaim claim,int start,int length) =>
            claim.Start < start + length && start < claim.Start + claim.Quote.Length;

        void Add(Scene scene,SituationClaim claim)
        {
            if (claim.Start < 0 || scene.Interventions.Any(cut => cut.Offset > claim.Start && cut.Offset < claim.Start + claim.Quote.Length) ||
                scene.Speech.Any(s => Overlaps(claim,s.Start,s.Length)) || scene.LocationClaims.Any(c => Overlaps(claim,c.Start,c.Quote.Length)) ||
                scene.SourceHandoffs.Any(h => Overlaps(claim,h.EndOffset-h.Quote.Length,h.Quote.Length))) return;
            if (!candidates.TryGetValue(scene,out var list)) candidates.Add(scene,list=[]);
            if (list.Count < 32) list.Add(claim);
        }
    }

    internal const string Instructions = """
        For scenes in situationContext, decide from the manuscript itself which changing circumstances matter.
        Identify any persistent subject, attribute, context, relationship, limitation or process whose state
        can affect a later observation or decision. There is no prescribed category. Use the book's own terms.
        Separate independently changing dimensions, even for the same subject. Supply up to three "situations"
        per encounter and omit this field when the evidence is insufficient. Name the subject and dimension
        in a concise label, select kind freely, and assign a stable lowercase ASCII slug key. Reuse earlier keys,
        labels, kinds, units and counterpart IDs for the same measure. Cite the literal source clause at this
        viewpoint's focus. Use a present person's supplied counterpartyId only for an unambiguous counterpart.
        For source-narrator, sample the section excerpts for broader changes in the world. Record only what the
        text establishes at the cited words, with no counterparty or choice override. For character scenes
        restrict evidence to what the viewpoint could know at that time, even for impersonal changes.
        Supply a signed decimal "value" explicit in the quote with its exact "unit" when present,
        or a short descriptive "stage" copied directly from the source clause. Never invent a scale. For a
        quantity, supply "minimum":0 when zero is an inherent floor. Other bounds require an explicit printed
        number in the evidence. Leave uncertain bounds absent. For situationsOnly scenes leave elements empty.
        A change is optional. Only link it to a supplied zero-based choice number and copy an exact clause
        from its outcome into "contact". Supply ONE of "delta" (signed amount with the same magnitude printed
        in contact), "stage" (new state stated in contact), "close":true (explicit end of the situation), or
        "requireCurrent":true for a choice that explicitly requires the current amount or stage and leaves it
        unchanged. The exact amount or stage must appear in that choice's outcome. Never gate a general choice.
        For an exact number written out in words, also copy the number phrase verbatim into "valueWords"
        or "deltaWords", respectively. Keep the corresponding signed decimal in value or delta. Omit those
        word fields for digits. Do not convert an idiom, an estimate, or an implied quantity to a number.
        A change must actually occur in that outcome. Never infer one from a plan, question or possible future.
        For a recurring situation whose current value or stage is asserted in the supplied focus, include
        "wording":{"quote":"exact unambiguous assertion from focus","alternative":"neutral wording in the same voice"}.
        Include its punctuation. Choose only the smallest standalone assertion about this one state, preserving
        other details, actions and speech. The alternative must work if that state has changed, without naming an
        amount, stage, cause or private circumstance. Where possible cite the identical quote in the source.
        If the passage cannot safely be adapted, omit that observation. Do not edit dialogue.
        Keep an unconditional onward choice without any situation change in each scene.
        "situations":[{"key":"...","label":"...","kind":"...","evidence":{"paragraphId":"...","quote":"..."},
          "stage":"...","updates":[{"choice":0,"contact":"...","stage":"..."}]}]
        """;
    internal const string Review = """
        For each situation verify the subject, observer, counterpart if relevant, and exact quantity, bounds or
        state against the cited source as known at that moment. Verify each change independently against the
        numbered choice outcome. Reject imprecise amounts, invented scales or links, wrong signs, hidden or later
        information and changes where the result is only anticipated. A partial change cannot close a process.
        Check the exact wording span in the opening. Its alternative must
        independently preserve sentence structure, voice and every unrelated detail across changed or closed states.
        """;
}
