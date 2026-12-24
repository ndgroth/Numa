using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Numa.Core;

namespace Numa.BookStudio;

internal sealed partial class EditionReanalysis
{
    private readonly Dictionary<(string Scene, string Action), DocumentOperation> documents = [];
    private readonly List<Citation> review = [];
    private readonly List<InteractionCheck> comparisons = [];
    private readonly List<object> alternativeChanges = [];

    internal void CompareAlternatives(VirtualPath before, VirtualPath after)
    {
        if (before.Alternatives != after.Alternatives)
            alternativeChanges.Add(new { before.Id, source = before.Alternatives, candidate = after.Alternatives });
    }

    private static bool Playable(Scene scene) => !scene.Ending && scene.Id != "choose-viewpoint" &&
        scene.ViewpointId != "source-narrator" && scene.Interventions.Count == 0;
    private static bool RouteFallback(StoryAction action) =>
        action.Requires.Count == 0 && action.Forbids.Count == 0 && action.Held == null && action.Object == null &&
        action.Handoff == null && action.Exchange == null && action.Pursuit == null && action.BeliefRequires == null &&
        action.ArcRequires.Count == 0 && action.SituationRequires.Count == 0 && action.SituationChanges.Count == 0 &&
        action.PerspectiveRequires == null;

    private static bool Fallback(StoryAction action) =>
        RouteFallback(action) && action.Document == null && action.DisclosureRequires == null && action.Account == null;

    // Bind an existing document chain only when all entrances grant the
    // same physical fact and the copied words occur in the displayed original.
    internal void PrepareInteractions(CancellationToken token)
    {
        if (source.Scenes.Any(s => s.Actions.Any(a => a.Document != null))) return;
        var choices = source.Scenes.Where(Playable).SelectMany(s => s.Actions.Select(a => (Scene: s, Action: a))).ToArray();
        var producers = choices.SelectMany(c => c.Action.Add.Select(id => (Id: id, Choice: c)))
            .ToLookup(p => p.Id, p => p.Choice);
        var consumers = choices.SelectMany(c => c.Action.Requires.Select(id => (Id: id, Choice: c)))
            .ToLookup(p => p.Id, p => p.Choice);

        bool Supported(string id) => id.Length <= 120 && facts.TryGetValue(id, out var fact) &&
            fact.ReaderVisible && Plain(fact.Label, 120) && !source.Scenarios.Any(s => s.InitialFacts.Contains(id)) &&
            !source.Rules.Any(r => r.Action.Add.Contains(id)) && !source.EventRules.Any(e => e.Add.Contains(id));
        static bool Unique(StoryAction action) => action.Add is [var key] && action.Forbids.Contains(key);
        static bool ShortOutcome(StoryAction action) => action.Passage.Length is >= 3 and <= 600;
        static bool CanBind(Scene scene) => scene.World == null && scene.Actions.Any(Fallback);

        foreach (var original in source.Facts.Where(f => f.Kind == "item" && DocumentName().IsMatch(f.Label)))
        {
            token.ThrowIfCancellationRequested();
            if (!Supported(original.Id) || original.Label.Length > 80) continue;
            var origins = producers[original.Id].ToArray();
            if (origins.Length is 0 or > 8 || origins.Any(p => !ShortOutcome(p.Action) || p.Action.To == null) ||
                origins.Select(p => p.Action.To).Distinct().Count() != 1 ||
                source.FindScene(origins[0].Action.To!) is not { } page || !Playable(page) || !CanBind(page) ||
                origins.Any(p => p.Scene.ViewpointId != page.ViewpointId) ||
                !FactVisibility.ForViewpoint(original, page)) continue;
            var copies = page.Actions.Where(a => a.Requires.Contains(original.Id) && Unique(a) &&
                ShortOutcome(a) && Supported(a.Add[0]) && producers[a.Add[0]].Count() == 1 &&
                CopyLabel().IsMatch(a.Label) && (a.To == null || a.To == page.Id)).ToArray();
            // The common excerpt, including case and punctuation in the source,
            // is all the copy can establish. Text beyond it is never inferred.
            var excerpts = copies.Where(a => Transcription().IsMatch(a.Label))
                .SelectMany(a => Statements(a.Passage))
                .Where(s => s.Text.Length >= 16 && page.Passage.Contains(s.Text, StringComparison.OrdinalIgnoreCase))
                .DistinctBy(s => s.Text, StringComparer.OrdinalIgnoreCase).Take(2).ToArray();
            if (excerpts is not [var excerpt]) continue;
            var offset = page.Passage.IndexOf(excerpt.Text, StringComparison.OrdinalIgnoreCase);
            var wording = page.Passage.Substring(offset, excerpt.Text.Length);
            if (copies.Any(c => Transcription().IsMatch(c.Label) &&
                !c.Passage.Contains(wording, StringComparison.OrdinalIgnoreCase))) continue;
            foreach (var (scene, action) in origins)
                documents[(scene.Id, action.Id)] = new("original", original.Id, action.Passage)
                    { Name = original.Label, Topic = original.Label, Text = wording };
            foreach (var copy in copies)
            {
                var id = copy.Add[0];
                documents[(page.Id, copy.Id)] = new("copy", id, copy.Passage)
                    { Name = facts[id].Label, SourceId = original.Id };
                foreach (var (scene, send) in consumers[id])
                {
                    if (scene.ViewpointId != page.ViewpointId || !CanBind(scene) || !ShortOutcome(send) ||
                        !Unique(send) || !Supported(send.Add[0]) || !SendLabel().IsMatch(send.Label) ||
                        producers[send.Add[0]].Count() != 1 || facts[send.Add[0]].Kind != "witness") continue;
                    var recipient = source.Characters.Where(person => person.Id != scene.ViewpointId &&
                        person.Aliases.Prepend(person.Name).Any(name => name.Length > 1 &&
                            Mentions(send.Label, name) && Mentions(facts[send.Add[0]].Label, name))).Take(2).ToArray();
                    if (recipient is [var to])
                        documents[(scene.Id,send.Id)] = new("send", send.Add[0], send.Passage)
                            { Name = StoryEnvironment.French(source) ? "Copie reçue" : "Received copy", SourceId = id, RecipientId = to.Id };
                }
            }
        }
    }

    private static bool Mentions(string text, string name) =>
        (" " + StoryEngine.MatchText(text) + " ").Contains(" " + StoryEngine.MatchText(name) + " ", StringComparison.Ordinal);

    internal bool EnrichInteractions(string file, JsonObject node)
    {
        var scene = source.FindScene(node["id"]!.GetValue<string>())!;
        if (!Playable(scene) || node["actions"] is not JsonArray actions) return false;
        int previous = citations.Count;
        var windows = new List<OpportunityWindow>();
        var contexts = new List<ContextDemand>();
        bool Speaks(StoryAction action) => action.Speech.Any(s => s.CharacterId == scene.ViewpointId) ||
            action.Speech.Count == 0 && SpokenRequest().IsMatch(action.Label) &&
            action.Passage.StartsWith('“') && action.Passage.Contains('”');
        var backup = scene.Actions.FirstOrDefault(a => Fallback(a) && !Speaks(a) && !Availability().IsMatch(a.Label));
        var world = node["world"]?.AsObject();
        var guards = world?["requirements"]?.AsArray().Select(rule => rule!["actionId"]!.GetValue<string>())
            .ToHashSet(StringComparer.Ordinal);
        bool hasFallback = scene.World == null && backup != null && guards?.Contains(backup.Id) != true &&
            world?["laws"] == null && world?["body"] == null;
        foreach (var item in actions)
        {
            var action = scene.Actions.Single(a => a.Id == item!["id"]!.GetValue<string>());
            var data = item!.AsObject();
            Citation Cite(string kind, string target, string field, string text, string basis, int start = 0) =>
                new(file,scene.Id,field,action.Id,start,text.Length,Digest(text),kind,basis,target);
            if (documents.TryGetValue((scene.Id,action.Id),out var document))
            {
                data["document"] = JsonSerializer.SerializeToNode(document, Json);
                citations.Add(Cite("document-" + document.Kind,document.Id,"action.passage",action.Passage,"authored"));
                if (document.Text is { } text)
                {
                    var location = source.FindScene(action.To!)!;
                    citations.Add(new(file,location.Id,"passage",null,location.Passage.IndexOf(text,StringComparison.Ordinal),
                        text.Length,Digest(text),"document-excerpt","authored",document.Id));
                }
            }
            if (action.Episode == null && action.Passage.Length <= 2000 &&
                (action.To == null || source.FindScene(action.To)?.ViewpointId == scene.ViewpointId))
            {
                var first = Statements(action.Passage).FirstOrDefault();
                if (first is { Text.Length: <= 240 } && Purpose().Match(first.Text) is { Success: true } purpose)
                {
                    var reason = purpose.Groups["purpose"].Value;
                    var intent = new EpisodeIntent(reason, first.Text);
                    data["episode"] = JsonSerializer.SerializeToNode(intent, Json);
                    citations.Add(Cite("episode-purpose",action.Id,"action.passage",first.Text,"inferred",first.Offset));
                }
            }
            var alternatives = scene.Actions.Where(a => a != action && Fallback(a)).Select(a => a.Id).Take(4).ToArray();
            if (hasFallback && action != backup && action.Label.Length <= 120 && windows.Count < 8 &&
                Availability().Match(action.Label) is { Success: true } offer)
            {
                // With no stated duration, an explicit wait relinquishes the
                // current offer. Never infer a precise cutoff from scene time.
                windows.Add(new(action.Id,action.Label,offer.Value) { UntilWait = true, Alternatives = alternatives });
                citations.Add(Cite("opportunity",action.Id,"label",offer.Value,"inferred",offer.Index));
            }
            if (hasFallback && action != backup && Speaks(action) && contexts.Count < 16 &&
                action.Label.Length is >= 3 and <= 120 && CharacterDialogue.CanQuote(scene,scene.ViewpointId))
            {
                contexts.Add(new(action.Id,action.Label) { NeedsSpeech = true, Alternatives = alternatives });
                citations.Add(Cite("speech-context",action.Id,"label",action.Label,
                    action.Speech.Count == 0 ? "inferred" : "authored"));
            }
            // These signals need an editor to decide intent and stakes. Keep
            // them outside the reader. A repeated action alone proves neither.
            if (review.Count < 1024 && action.WitnessSummary is { } summary && scene.People.Any(p => p.ObservesActions))
                review.Add(Cite("prediction-feedback",action.Id,"witnessSummary",summary,"review"));
            if (review.Count < 1024 && action.Account is { Basis: "reported" or "mistaken" })
                review.Add(Cite("audience-account",action.Id,"action.passage",action.Passage,"review"));
        }
        if (windows.Count + contexts.Count > 0)
        {
            if (world == null) node["world"] = world = new JsonObject();
            if (windows.Count > 0) world["opportunities"] = JsonSerializer.SerializeToNode(windows, Json);
            if (contexts.Count > 0) world["contexts"] = JsonSerializer.SerializeToNode(contexts, Json);
        }
        if (citations.Count == previous) return false;
        changed.Add(scene.Id);
        return true;
    }

    private sealed record InteractionCheck(string Scene, string Action, string Probe, string Result,
        string? Scenario = null, string[]? Steps = null);

    // Exercise new rules in pairs from real scenario starts. The virtual readers
    // cover the long routes. This pass specifically tries detours they may miss.
    internal void CompareInteractions(StoryPackage original, StoryPackage candidate, CancellationToken token)
    {
        var book = candidate.Book;
        var targets = citations.Where(c => c.ActionId != null && c.Feature is
            "opportunity" or "document-original" or "document-copy" or "document-send" or "episode-purpose" or "speech-context")
            .OrderBy(c => c.Feature switch { "opportunity" => 0, "document-send" => 1, "document-copy" => 2, _ => 3 })
            .DistinctBy(c => (c.Scene,c.ActionId,c.Feature)).Take(64).ToArray();
        if (targets.Length == 0) return;
        var pending = targets.ToHashSet();
        var incoming = book.Scenes.SelectMany(s => s.Actions.Where(a => a.To != null && a.To != s.Id)
            .Select(a => (From:s.Id, To:a.To!))).ToLookup(e => e.To, e => e.From);
        var distance = targets.Select(c => c.Scene).Distinct().ToDictionary(id => id, _ => 0);
        var frontier = new Queue<string>(distance.Keys);
        while (frontier.TryDequeue(out var here))
        {
            if (distance[here] == 24) continue;
            foreach (var from in incoming[here])
                if (distance.TryAdd(from, distance[here] + 1)) frontier.Enqueue(from);
        }
        var queue = new Queue<(Reading Prior, Reading Candidate)>();
        void Start(string? scenario) => queue.Enqueue((original.StartReading(scenario), candidate.StartReading(scenario)));
        Start(null);
        foreach (var scenario in book.Scenarios.Where(s => distance.ContainsKey(s.Scene))
            .OrderBy(s => distance[s.Scene]).Take(24)) Start(scenario.Id);
        var visited = new HashSet<(string Scene, string Facts)>();
        var relevant = targets.SelectMany(c => book.FindScene(c.Scene)!.Actions
            .Where(a => a.Id == c.ActionId).SelectMany(a => a.Requires.Concat(a.Forbids))).ToHashSet();
        int steps = 0;
        while (pending.Count > 0 && steps < 768 && queue.TryDequeue(out var pair))
        {
            token.ThrowIfCancellationRequested();
            var (prior, current) = pair;
            var id = current.SceneId;
            if (current.Revision > 24 || !distance.ContainsKey(id) ||
                !visited.Add((id, string.Join(" ", current.Facts.Where(relevant.Contains))))) continue;
            var scene = book.FindScene(id)!;
            var allowed = StoryEngine.Available(book,current);
            var existing = StoryEngine.Available(original.Book,prior).Select(a => a.Id).ToHashSet();
            foreach (var target in pending.Where(c => c.Scene == id && existing.Contains(c.ActionId!)).ToArray())
            {
                var action = allowed.FirstOrDefault(a => a.Id == target.ActionId);
                if (action == null)
                    throw new InvalidDataException($"An enriched action disappeared before its first use in '{id}'.");
                var result = "same route";
                if (target.Feature == "opportunity")
                {
                    var left = PhysicalItems.Wait(original.Book,prior,"wait 24 hours");
                    var right = PhysicalItems.Wait(book,current,"wait 24 hours");
                    if (left == null || right == null) continue;
                    bool offered = StoryEngine.Available(original.Book,left.Value.State).Any(a => a.Id == action.Id);
                    var later = StoryEngine.Available(book,right.Value.State);
                    if (later.Count == 0 || later.Any(a => a.Id == action.Id) ||
                        OpportunityWindows.Status(scene,right.Value.State,action.Id) != OpportunityStatus.Withdrawn)
                        throw new InvalidDataException($"The time-limited choice in '{id}' did not close safely.");
                    result = offered ? "available before enrichment, withdrawn after waiting" : "unavailable in both";
                }
                else
                {
                    var before = StoryEngine.Apply(original.Book,prior,action.Id);
                    var after = StoryEngine.Apply(book,current,action.Id);
                    if (after.SceneId != before.SceneId || after.Minute != before.Minute ||
                        !after.Facts.SequenceEqual(before.Facts))
                        throw new InvalidDataException($"An inferred rule changed the outcome of '{id}.{action.Id}'.");
                    if (action.Document is { } document)
                    {
                        if (!after.SocialHistory.Any(s => s.Document?.Id == document.Id))
                            throw new InvalidDataException($"The document in '{id}' was not recorded.");
                        result = "independent document recorded";
                    }
                    if (action.Episode != null && ReaderIntentions.Available(book.FindScene(after.SceneId)!,after) &&
                        EpisodeMemory.Find(book,after,action.Label).Any(e => e.Revision == after.Revision && e.Purpose != null))
                        result = "purpose recalled";
                }
                comparisons.Add(new(id,action.Id,target.Feature,result,current.ScenarioId,
                    current.Turns.Select(t => t.ActionId).ToArray()));
                pending.Remove(target);
            }
            foreach (var action in scene.Actions.Where(a => existing.Contains(a.Id) && allowed.Any(b => b.Id == a.Id)))
            {
                if (steps >= 768 || current.Revision == 24) break;
                if (action.To == null || action.To == id)
                {
                    if (!action.Add.Any(f => relevant.Contains(f) && !current.Facts.Contains(f))) continue;
                }
                else if (!distance.ContainsKey(action.To)) continue;
                steps++;
                queue.Enqueue((StoryEngine.Apply(original.Book,prior,action.Id), StoryEngine.Apply(book,current,action.Id)));
            }
        }
        foreach (var target in targets.Where(pending.Contains))
            comparisons.Add(new(target.Scene, target.ActionId!, target.Feature, "not reached within probe budget"));
    }

    [GeneratedRegex(@"^(?:ask (?:why|whether|when|who|where|what|how)|say|tell|demander|dire)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SpokenRequest();
    [GeneratedRegex(@"\b(letter|note|document|message|report|lettre|billet|rapport)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DocumentName();
    [GeneratedRegex(@"^(?:take (?:a |an )?(?:private )?(?:photo|photograph)|photograph|copy|transcribe|copier|recopier|photographier)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CopyLabel();
    [GeneratedRegex(@"^(?:copy|transcribe|copier|recopier)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Transcription();
    [GeneratedRegex(@"^(?:send|forward|envoyer|transmettre)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SendLabel();
    [GeneratedRegex(@"\b(?:while (?:a |an |the )?[^.,?!]{1,48} (?:is|remains) available|tant qu[e’']? [^.,?!]{1,48} est disponible)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Availability();
    [GeneratedRegex(@"^(?:I|He|She|Je|Il|Elle) .{2,145}? (?:so that |so |in order to |pour que )(?<purpose>(?:(?:they|I|he|she|it|the \w+|we) (?:could|would|will|can|won.t|wouldn.t)|only |to )[^.?!]{3,110})\.$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex Purpose();
}
