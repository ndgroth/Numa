using System.Text.RegularExpressions;
using Numa.Core;

namespace Numa.BookStudio;

internal sealed record ParticipationChange(int SceneIndex, string Viewpoint, int Order, int Chapter,
    string Name, bool AddPresence, SceneParticipant Role, string SourceHash)
{
    internal string Key => ManuscriptCast.Hash(new { SourceHash, Viewpoint, Order, Chapter, Name, AddPresence, Role });
}

// Inference stays separate from the authored draft until import or a selected reanalysis.
internal sealed partial class ParticipationImport
{
    private readonly SceneEvidenceIndex evidence;
    internal DialogueIdentityIndex Speakers { get; }
    private readonly Dictionary<string, CastProfile> cast;
    private readonly Dictionary<string, CastRoleBinding> identities;
    private readonly StudioDraft draft;
    private readonly string sourceHash;

    internal ParticipationImport(StudioDraft draft, ImportedBook source)
    {
        this.draft = draft;
        sourceHash = source.Sha256;
        evidence = new(source);
        cast = draft.Cast.Where(p => p.Id != FullBookCompiler.BaselineId).ToDictionary(p => p.Id);
        identities = (draft.CastIdentities?.Roles ?? []).ToDictionary(r => r.RoleId);
        Speakers = new(draft);
    }

    internal IReadOnlyList<ParticipationChange> Find(CancellationToken token = default,
        IReadOnlySet<(string Viewpoint, int Order)>? reviewed = null)
    {
        var changes = new List<ParticipationChange>();
        var locked = (draft.ApprovedConversations ?? []).Select(a => a.Id).ToHashSet();
        foreach (var (index, scene) in draft.Scenes.Index())
        {
            token.ThrowIfCancellationRequested();
            if (!cast.ContainsKey(scene.Viewpoint) || reviewed?.Contains((scene.Viewpoint, scene.Order)) == true ||
                scene.ReviewFindings.Count > 0 || scene.Participants.Count >= 20) continue;
            // Presence is part of the approval fingerprint. Preserve the whole reviewed encounter.
            if (locked.Count > 0 && scene.Participants.Any(a => scene.Participants.Any(b => a != b &&
                locked.Contains(ConversationSite.PairId(scene, a.PersonId, b.PersonId))))) continue;
            var parts = evidence.Through(scene, DialogueAttribution.Lookback);
            if (parts.Count == 0) continue;
            foreach (var (role, add) in Roles(scene, parts))
                changes.Add(new(index, scene.Viewpoint, scene.Order, scene.Chapter, cast[role.PersonId].Name, add, role, sourceHash));
        }
        return changes;
    }

    internal StudioDraft Apply(IReadOnlyList<ParticipationChange> changes)
    {
        if (changes.Count == 0) return draft;
        var scenes = draft.Scenes.ToList();
        foreach (var group in changes.GroupBy(c => c.SceneIndex))
        {
            var scene = scenes[group.Key];
            var roles = group.Select(c => c.Role).ToList();
            if (group.Any(c => c.SourceHash != sourceHash || c.Viewpoint != scene.Viewpoint || c.Order != scene.Order || c.Chapter != scene.Chapter ||
                c.AddPresence == scene.Present.Contains(c.Role.PersonId)) ||
                roles.Select(p => p.PersonId).Concat(scene.Participants.Select(p => p.PersonId))
                    .Distinct().Count() != roles.Count + scene.Participants.Count)
                throw new InvalidDataException("This participation review has changed. Reopen it before applying the roles.");
            scenes[group.Key] = scene with
            {
                Present = [.. scene.Present, .. group.Where(c => c.AddPresence).Select(c => c.Role.PersonId)],
                Participants = [.. scene.Participants, .. roles]
            };
        }
        return draft with { Scenes = scenes };
    }

    internal static StudioDraft Prepare(StudioDraft draft, ImportedBook source, CancellationToken token,
        IReadOnlySet<(string Viewpoint, int Order)>? reviewed = null)
    {
        token.ThrowIfCancellationRequested();
        var analysis = new ParticipationImport(draft, source);
        return analysis.Apply(analysis.Find(token, reviewed));
    }

    // Short tags such as "Rob said" recur throughout a book. Recheck them at the relocated
    // anchor rather than matching them globally or carrying a role across a new scene break.
    internal AdaptedScene Recheck(AdaptedScene original, AdaptedScene relocated)
    {
        var prior = original.Participants.Where(p => p.ImportedRole != null).ToDictionary(p => p.PersonId);
        var present = relocated.Present.Where(id => prior.GetValueOrDefault(id)?.ImportedRole?.AddedPresence != true).ToList();
        var scene = relocated with { Present = present };
        var parts = evidence.Through(scene, DialogueAttribution.Lookback);
        if (parts.Count == 0) return scene;
        foreach (var (role, add) in Roles(scene, parts))
        {
            if (!prior.TryGetValue(role.PersonId, out var previous) ||
                previous.ImportedRole!.Anchor.Quote != scene.Evidence[0].Quote) continue;
            if (add) present.Add(role.PersonId);
            scene.Participants.Add(role with { Agency = previous.Agency, SpeechCue = previous.SpeechCue });
        }
        return scene;
    }

    // Legacy imports sometimes split one person into a short role and a full titled role.
    // Treat that as unresolved unless the editorial identity register distinguishes them.
    internal bool Resolved(int chapter, string id) =>
        !string.IsNullOrWhiteSpace(id) && cast.ContainsKey(id) && !(identities.TryGetValue(id, out var identity) &&
            (identity.Status is "ambiguous" or "quarantined" ||
             identity.Status == "scoped" && identity.ByChapter?.ContainsKey(chapter) != true));

    internal bool DistinctPeople(int chapter, string firstId, string secondId)
    {
        if (firstId == secondId || !Resolved(chapter, firstId) || !Resolved(chapter, secondId)) return false;
        if (draft.CastIdentities?.ActorFor(firstId, chapter) is { } firstActor &&
            draft.CastIdentities.ActorFor(secondId, chapter) is { } secondActor) return firstActor != secondActor;
        var first = StudioSource.Key(cast[firstId].Name).Split(' ');
        var second = StudioSource.Key(cast[secondId].Name).Split(' ');
        if (first.Length > second.Length) (first, second) = (second, first);
        return !(first.Length == 1 && (first[0] == second[0] || first[0] == second[^1]) ||
            first.Length == 2 && first[0] == second[0] && first[^1] == second[^1]);
    }

    internal bool AlreadyRepresented(AdaptedScene scene, string id) =>
        draft.CastIdentities?.ActorFor(id, scene.Chapter) is { } actor &&
        scene.Present.Any(other => other != id && draft.CastIdentities.ActorFor(other, scene.Chapter) == actor);

    private sealed record Observation(string Id, StudioEvidence Evidence, bool Speaks = false, bool Hears = false,
        bool Watches = false, bool DirectContact = false, bool Signals = false)
    {
        internal bool Responds => Speaks || Signals;
    }

    private IEnumerable<(SceneParticipant Role, bool Add)> Roles(AdaptedScene scene, IReadOnlyList<ParticipationPassage> parts)
    {
        var known = scene.Present.ToHashSet();
        var excluded = scene.Participants.Select(p => p.PersonId).Append(scene.Viewpoint).ToHashSet();
        var inaudible = new HashSet<string>(StringComparer.Ordinal);
        var found = new List<Observation>();
        var remaining = 20 - known.Count(p => p != scene.Viewpoint);
        var limit = 20 - scene.Participants.Count;
        var speakers = Speakers.At(scene.Chapter);
        var sequence = new DialogueAttribution(speakers).Ongoing(scene, parts).ToArray();
        foreach (var turn in sequence)
            found.Add(new(turn.Actor!, turn.Evidence, Speaks: true));
        foreach (var part in parts.TakeLast(3).Reverse())
        {
            if (Nonlocal(part.Narrative)) break;
            excluded.UnionWith(Absent(part.Narrative, speakers));
            inaudible.UnionWith(NamesIn(CannotHear().Matches(part.Narrative), speakers));
            found.AddRange(Read(part, scene, speakers));
        }
        foreach (var group in found.Where(o => !excluded.Contains(o.Id)).GroupBy(o => o.Id)
            .OrderByDescending(g => known.Contains(g.Key)).ThenByDescending(g => g.Any(o => o.Responds)))
        {
            var id = group.Key;
            if (limit == 0) break;
            if (!DistinctPeople(scene.Chapter, scene.Viewpoint, id)) continue;
            var add = !known.Contains(id);
            var continuous = sequence.Any(t => t.Actor == id);
            if (add && (remaining == 0 || AlreadyRepresented(scene, id) || !continuous && !group.Any(o => o.DirectContact))) continue;
            var citations = group.OrderByDescending(o => o.DirectContact).ThenByDescending(o => o.Responds)
                .Select(o => o.Evidence).Distinct().Take(8).ToList();
            var role = new SceneParticipant(id, group.Any(o => o.Watches), null, citations)
            {
                ImportedRole = new(scene.Evidence[0], add) { FromExchange = continuous, FromSignal = group.Any(o => o.Signals) },
                CanConverse = group.Any(o => o.Responds), HearsSpeech = !inaudible.Contains(id) && group.Any(o => o.Hears)
            };
            if (add) remaining--;
            limit--;
            yield return (role, add);
        }
    }

    private static IEnumerable<Observation> Read(ParticipationPassage part, AdaptedScene scene, SpeechAttribution.SpeakerIndex speakers)
    {
        var text = part.Text;
        var narrative = part.Narrative;
        var addresses = new List<(string Speaker, string Listener, int End)>();
        bool Direct(Match match) => part.FocusStart >= 0 && match.Index >= part.FocusStart &&
            scene.Passage.Contains(match.Value, StringComparison.Ordinal);
        bool Grounded(Match match)
        {
            if (!text.AsSpan(match.Index, match.Length).SequenceEqual(match.Value)) return false;
            var before = text.AsSpan(0, match.Index).TrimEnd();
            return before.IsEmpty || ".!?;:,—–”’\"»".Contains(before[^1]) || Connector().IsMatch(before);
        }
        var script = Script().Match(text);
        if (script.Success)
        {
            // Script text belongs to the speaker. Never parse names inside the line as actions.
            if (speakers.Identify(script.Groups["actor"].Value) is { } actor)
                yield return new(actor, new(part.ParagraphId, text.Trim()), Speaks: true);
            yield break;
        }
        foreach (Match match in Contact().Matches(narrative))
        {
            if (speakers.Identify(match.Groups["actor"].Value) is not { } actor) continue;
            var verb = match.Groups["verb"].Value;
            var to = speakers.Identify(match.Groups["other"].Value);
            var local = Direct(match);
            var watching = verb is "watched" or "watches" or "looked at" or "looks at";
            if (!Grounded(match))
            {
                // A relative clause can identify a local witness after an
                // explicit arrival. It cannot grant speech or add an absent role.
                if (!watching || !local || to!=scene.Viewpoint || !scene.Present.Contains(actor) ||
                    !text.AsSpan(match.Index,match.Length).SequenceEqual(match.Value) ||
                    Arrival().Match(narrative[..match.Index]) is not { Success:true } arrival ||
                    speakers.Identify(arrival.Groups["actor"].Value)!=scene.Viewpoint) continue;
            }
            var proof = new StudioEvidence(part.ParagraphId, match.Value);
            if (watching || verb is "sat beside" or "stood beside" or "sat next to" or "stood next to")
            {
                if (to == scene.Viewpoint)
                    yield return new(actor, proof, Watches: watching, DirectContact: local);
                else if (actor == scene.Viewpoint && to != null)
                    yield return new(to, proof, DirectContact: local);
                continue;
            }
            var directs = to != null && verb is "asked" or "asks" or "told" or "tells" or "answered" or "answers"
                or "said to" or "says to" or "spoke to" or "replied to" or "whispered to" or "called to" or "addressed";
            yield return new(actor, proof, Speaks: true, DirectContact: local);
            // HearsSpeech refers to the viewpoint's actions. Being addressed by a different
            // person does not establish that the viewpoint is within earshot.
            if (directs && to != null && to != actor)
            {
                addresses.Add((actor, to, match.Index + match.Length));
                if (actor == scene.Viewpoint) yield return new(to, proof, Hears: true, DirectContact: local);
            }
        }
        foreach (Match match in Gesture().Matches(narrative))
        {
            if (!Grounded(match) || speakers.Identify(match.Groups["actor"].Value) is not { } actor ||
                speakers.Identify(match.Groups["other"].Value) is not { } other || actor == other) continue;
            var proof = new StudioEvidence(part.ParagraphId, match.Value);
            // A movement aimed at someone establishes presence. A movement
            // by the counterpart toward the viewpoint also shows attention.
            if (other == scene.Viewpoint) yield return new(actor, proof, Watches: true, DirectContact: Direct(match), Signals: true);
            else if (actor == scene.Viewpoint) yield return new(other, proof, DirectContact: Direct(match));
        }
        foreach (Match match in SignalReply().Matches(narrative))
        {
            if (!Grounded(match) || speakers.Identify(match.Groups["actor"].Value) is not { } actor) continue;
            var (speaker, addressee, end) = addresses.LastOrDefault(address => address.End <= match.Index);
            if (speaker != scene.Viewpoint || addressee != actor || match.Index - end > 160) continue;
            var gap = narrative.AsSpan(end, match.Index - end);
            if (gap.Count('.') + gap.Count('!') + gap.Count('?') > 1) continue;
            yield return new(actor, new(part.ParagraphId, match.Value), DirectContact: Direct(match), Signals: true);
        }
        // Inverted tags ("Stop," said Robin) must accompany an actual quotation.
        foreach (var line in speakers.Attributed(text))
        {
            var end = line.Start + line.Length;
            var tag = Inverted().Match(narrative, end);
            if (!tag.Success || speakers.Identify(tag.Groups["actor"].Value) != line.CharacterId) continue;
            var excerpt = text[line.Start..(tag.Index + tag.Length)];
            yield return new(line.CharacterId, new(part.ParagraphId, excerpt), Speaks: true,
                DirectContact: part.FocusStart >= 0 && line.Start >= part.FocusStart &&
                    scene.Passage.Contains(excerpt, StringComparison.Ordinal));
        }
    }

    internal static bool HasSignalEvidence(AdaptedScene scene, SceneParticipant role,
        IReadOnlyList<ParticipationPassage> local, SpeechAttribution.SpeakerIndex speakers) =>
        local.TakeLast(3).Reverse().TakeWhile(part => !Nonlocal(part.Narrative))
            .Any(part => Read(part, scene, speakers).Any(observation => observation.Id == role.PersonId &&
                observation.Signals && role.Evidence.Contains(observation.Evidence)));

    private const string Name = @"(?:(?:Dr|Mr|Mrs|Ms|Prof|St)\.\s+)?\p{Lu}[\p{L}\p{M}’'-]*(?:[ \t]+\p{Lu}[\p{L}\p{M}’'-]*){0,3}";
    private const string Actor = @"(?<![\p{L}\p{N}’'-])(?<actor>" + Name + ")";
    private const string Speech = @"said to|says to|spoke to|replied to|whispered to|called to|addressed|said|says|asked|asks|told|tells|answered|answers|replied|replies|whispered|whispers|murmured|murmurs|shouted|shouts|exclaimed|protested|responded|yelled|insisted";

    [GeneratedRegex(@"^(?:After|Before|When|While|Then|But|And|Once|As|Finally) ", RegexOptions.CultureInvariant)]
    private static partial Regex LeadIn();
    [GeneratedRegex(@"\b(?:and|but|then)$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex Connector();
    [GeneratedRegex(@"(?:^|[.!?])\s*" + Actor + @"\s+(?:entered|enters|stepped into|walked into) (?:the |a |an )?[\p{L}’'-]+(?: [\p{L}’'-]+){0,3},\s+where\s+$", RegexOptions.CultureInvariant, 100)]
    private static partial Regex Arrival();

    [GeneratedRegex(Actor + @"[ \t]+(?<verb>" + Speech + @"|watched|watches|looked at|looks at|sat beside|stood beside|sat next to|stood next to)\b(?:[ \t]+(?<other>" + Name + @")(?![’']s\b))?", RegexOptions.CultureInvariant, 100)]
    private static partial Regex Contact();
    [GeneratedRegex(@"\G[ \t,–—-]*(?:" + Speech + @")[ \t]+" + Actor, RegexOptions.CultureInvariant, 100)]
    private static partial Regex Inverted();
    [GeneratedRegex(@"^\s*" + Actor + @":[ \t]+\S", RegexOptions.CultureInvariant, 100)]
    private static partial Regex Script();
    [GeneratedRegex(Actor + @"\s+(?:signalled|signaled|gestured|waved|signed|nodded)\s+(?:to|at)\s+(?<other>" + Name + @")(?![’']s\b)", RegexOptions.CultureInvariant, 100)]
    private static partial Regex Gesture();
    [GeneratedRegex(Actor + @"\s+(?:" + CastEvidence.ResponseVerb + @"|nodded)\s+in\s+(?:reply|response)\b", RegexOptions.CultureInvariant, 100)]
    private static partial Regex SignalReply();
    [GeneratedRegex(Actor + @"\s+(?:had\s+)?(?:left\b|departed|went (?:away|home|out)|walked (?:out|away)|(?:drove|driven|rode|ridden|sailed|flown|flew) (?:off|away|home)|stepped outside|vanished|fell asleep|(?:was|is) (?:asleep|absent|away|gone|nowhere|due (?:back|to arrive|to return)))\b", RegexOptions.CultureInvariant, 100)]
    private static partial Regex Unavailable();
    [GeneratedRegex(@"\b(?:was silent|remained silent|could not (?:hear|speak)|couldn['’]t (?:hear|speak)|did not hear)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 100)]
    internal static partial Regex SpeechBarrier();
    [GeneratedRegex(Actor + @"\s+(?:could not hear|couldn['’]t hear|did not hear)\b", RegexOptions.CultureInvariant, 100)]
    private static partial Regex CannotHear();
    [GeneratedRegex(@"(?:^|[.!?])\s*(?:if|unless)\b|\b(?:as if|as though|would have|might have|used to|yesterday|last night|once upon|remembered|recalled|imagined|dreamt|dreamed|reported|heard that|said that|told \w+ that|according to|read aloud|wrote|written|(?:in|from|read) (?:a|the|his|her|their) letter|letter (?:said|read|says)|diary|transcript|recording|recorded|message|email|telephone|phone|radio|intercom|on (?:a|the) call|on (?:a|the) screen|over the wire|from afar|from another room)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 100)]
    private static partial Regex NonlocalCue();
    internal static bool Nonlocal(string narrative) => NonlocalCue().IsMatch(narrative);

    internal static IEnumerable<string> Absent(string narrative, SpeechAttribution.SpeakerIndex speakers) =>
        NamesIn(Unavailable().Matches(narrative), speakers);

    private static IEnumerable<string> NamesIn(MatchCollection matches, SpeechAttribution.SpeakerIndex speakers)
    {
        foreach (Match stop in matches)
        {
            var name = stop.Groups["actor"].Value;
            var id = speakers.Identify(name) ?? speakers.Identify(LeadIn().Replace(name, ""));
            if (id != null) yield return id;
        }
    }
}
