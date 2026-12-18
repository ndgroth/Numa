using System.Numerics;

namespace Numa.Core;

internal static class StoryReachability
{
    private const int MaximumStates = 150_000;
    private sealed record Transition(string To, BigInteger Requires, BigInteger Forbids,
        BigInteger Add, BigInteger Remove, string? SharedRule);

    internal static HashSet<string> DynamicFacts(BookEdition book)
    {
        var effects = book.EventRules.SelectMany(r => r.Add.Concat(r.Remove)
            .Concat(r.Add.SelectMany(id => book.ExclusiveFacts.GetValueOrDefault(id,[])))).ToHashSet(StringComparer.Ordinal);
        // Partial work may survive an interruption in the original scene.
        foreach (var action in book.Scenes.SelectMany(s => s.Actions).Concat(book.Rules.Select(r => r.Action)))
            if (action.Timing is { } timing)
                foreach (var phase in timing.Phases)
                    effects.UnionWith(phase.Add.Concat(phase.Removals(book)));
        if (book.Volumes is { Previous: not null } links)
            effects.UnionWith(links.Facts.SelectMany(id => book.ExclusiveFacts.GetValueOrDefault(id,[]).Append(id)));
        return effects;
    }

    internal static void Validate(BookEdition book, IReadOnlyDictionary<string, Scene> scenes)
    {
        // Only facts or scene visits referenced by a guard can distinguish two decision states.
        // Irrelevant inventory, prose, clock and repeated turns cannot multiply the search.
        var actions = scenes.Values.SelectMany(s => s.Actions).Concat(book.Rules.Select(r => r.Action));
        var eventEffects = DynamicFacts(book);
        var barriers = scenes.Values.SelectMany(s=>s.World?.Routes ?? []).Select(r=>r.RequiresFact).OfType<string>();
        var factBits = Bits(actions.SelectMany(a => a.Requires.Concat(a.Forbids))
            .Concat(actions.Select(a => a.Inspection?.Fact).OfType<string>())
            .Concat(barriers).Where(id => !eventEffects.Contains(id)), 0);
        var visitBits = Bits(book.Rules.SelectMany(r => r.Visited.Concat(r.Unvisited)), factBits.Count);
        Transition Compile(Scene scene, StoryAction action, ActionRule? rule)
        {
            var to = action.To ?? scene.Id;
            var barrier = scene.World?.Routes.FirstOrDefault(r=>r.ActionId==action.Id)?.RequiresFact;
            return new Transition(to,
                Mask(action.Requires, factBits) | Mask(rule?.Visited ?? [], visitBits) |
                    (barrier == null ? BigInteger.Zero : factBits.GetValueOrDefault(barrier)),
                Mask(action.Forbids, factBits) | Mask(rule?.Unvisited ?? [], visitBits),
                Mask(action.Add, factBits) | visitBits.GetValueOrDefault(to),
                Mask(action.EffectiveRemovals, factBits), rule?.Action.Id);
        }

        IEnumerable<Transition> Routes(Scene scene,StoryAction action)
        {
            var original = Compile(scene,action,null);
            if (action.Inspection is not { FoundTo: { } target } test)
            {
                yield return original;
                yield break;
            }
            var guard = factBits.GetValueOrDefault(test.Fact);
            yield return original with { Forbids=original.Forbids | guard };
            yield return original with { Requires=original.Requires | guard, To=target,
                Add=original.Add | visitBits.GetValueOrDefault(target) };
        }

        var transitions = scenes.Values.ToDictionary(s => s.Id, s => s.Actions.SelectMany(a => Routes(s, a))
            .Concat(book.Rules.Where(r => r.AppliesTo(s)).Select(r => Compile(s, r.Action, r))).ToArray());
        // A purely local optional choice can lock itself after use. If no
        // other guard reads any bit it changes, and this scene always has
        // another way forward, taking it cannot reach a new scene, enable a
        // shared rule or strand a reader. Keep all effects in the real save.
        if (book.FormatVersion>=22)
        {
            BigInteger read=0, shared=0;
            foreach (var edge in transitions.Values.SelectMany(edges=>edges))
            {
                var mask=edge.Requires|edge.Forbids;
                shared|=read & mask;
                read|=mask;
            }
            foreach (var site in scenes.Keys)
            {
                var edges=transitions[site];
                if (!edges.Any(e=>e.To!=site && e.Requires.IsZero && e.Forbids.IsZero)) continue;
                transitions[site]=edges.Where(e=>e.SharedRule!=null || e.To!=site ||
                    !(((e.Add|e.Remove) & ~visitBits.GetValueOrDefault(site)) &
                        (shared | (read & ~(e.Requires|e.Forbids)))).IsZero).ToArray();
            }
        }
        var guaranteedChoice = scenes.Values.All(s => s.Ending ||
            transitions[s.Id].Any(t => t.Requires.IsZero && t.Forbids.IsZero));
        if (guaranteedChoice && scenes.Count > 150 && FindShortWitnesses()) return;

        // A novel with many playable viewpoints can have exponentially many legitimate
        // combinations of private memories. If no scene can dead-end, one real path to
        // each scene and each rule proves validity. Try short detours from reachable
        // scenes before exploring the full state space. Failure falls through to the
        // exhaustive validator, so this optimization cannot accept an impossible rule.
        bool FindShortWitnesses()
        {
            var witnesses = new Dictionary<string, BigInteger>(StringComparer.Ordinal);
            var ruleWitnesses = new HashSet<string>(StringComparer.Ordinal);
            var queue = new Queue<string>();
            void Reach(string id, BigInteger flags)
            {
                if (witnesses.TryAdd(id,flags)) queue.Enqueue(id);
            }
            if (!book.Scenarios.Any(s=>s.Scene==book.StartScene))
                Reach(book.StartScene,visitBits.GetValueOrDefault(book.StartScene));
            foreach(var scenario in book.Scenarios)
                Reach(scenario.Scene,Mask(scenario.InitialFacts,factBits)|visitBits.GetValueOrDefault(scenario.Scene));
            while(queue.TryDequeue(out var id))
            {
                var flags=witnesses[id];
                foreach(var edge in transitions[id].Where(e=>Permits(e,flags)))
                {
                    if(edge.SharedRule is not null) ruleWitnesses.Add(edge.SharedRule);
                    Reach(edge.To,Step(edge,flags));
                }
            }
            if(witnesses.Count!=scenes.Count) return false;
            if(ruleWitnesses.Count==book.Rules.Count) return true;
            foreach(var (id, flags) in witnesses)
            foreach(var first in transitions[id].Where(e=>Permits(e,flags)))
            {
                var afterFirst=Step(first,flags);
                foreach(var second in transitions[first.To].Where(e=>Permits(e,afterFirst)))
                {
                    if(second.SharedRule is not null) ruleWitnesses.Add(second.SharedRule);
                    var afterSecond=Step(second,afterFirst);
                    foreach(var target in transitions[second.To])
                        if(target.SharedRule is not null && Permits(target,afterSecond)) ruleWitnesses.Add(target.SharedRule);
                }
                if(ruleWitnesses.Count==book.Rules.Count) return true;
            }
            return FindDelayedWitnesses(transitions, witnesses, ruleWitnesses, book.Rules.Count);
        }
        // After the book leaves a scene, independent details can be forgotten by the
        // validator once no reachable guard can consult them. The real save keeps them.
        var live = transitions.ToDictionary(pair => pair.Key,
            pair => pair.Value.Aggregate(BigInteger.Zero, (mask, t) => mask | t.Requires | t.Forbids));
        bool changed;
        do
        {
            changed = false;
            foreach (var (scene, edges) in transitions)
            {
                var needed = edges.Aggregate(live[scene], (mask, t) => mask | live[t.To]);
                if (needed == live[scene]) continue;
                live[scene] = needed;
                changed = true;
            }
        } while (changed);
        var validatedRules = new HashSet<string>(StringComparer.Ordinal);
        var reachedScenes = new HashSet<string>(StringComparer.Ordinal);
        var visited = new HashSet<(string Scene, BigInteger Flags)>();
        var pending = new Queue<(string Scene, BigInteger Flags)>();

        void Visit(string sceneId, BigInteger flags)
        {
            flags &= live[sceneId];
            if (!visited.Add((sceneId, flags))) return;
            if (visited.Count > MaximumStates)
                throw new BookValidationException("Validation exceeded 150,000 distinct reachable scene/guard states. Reduce independent gating facts or simplify the scene decisions.");
            reachedScenes.Add(sceneId);
            pending.Enqueue((sceneId, flags));
        }
        if (!book.Scenarios.Any(s => s.Scene == book.StartScene))
            Visit(book.StartScene, visitBits.GetValueOrDefault(book.StartScene));
        foreach (var scenario in book.Scenarios)
            Visit(scenario.Scene, Mask(scenario.InitialFacts, factBits) | visitBits.GetValueOrDefault(scenario.Scene));
        while (pending.TryDequeue(out var state))
        {
            if (guaranteedChoice && reachedScenes.Count == scenes.Count && validatedRules.Count == book.Rules.Count)
                return;
            if (scenes[state.Scene].Ending) continue;
            var hasAction = false;
            foreach (var option in transitions[state.Scene])
            {
                if ((state.Flags & option.Requires) != option.Requires || (state.Flags & option.Forbids) != 0)
                    continue;
                hasAction = true;
                if (option.SharedRule is not null) validatedRules.Add(option.SharedRule);
                Visit(option.To, (state.Flags & ~option.Remove) | option.Add);
            }
            if (!hasAction)
                throw new BookValidationException($"Reachable scene '{state.Scene}' can leave the reader without an action or ending.");
        }
        var missing = scenes.Keys.Except(reachedScenes).ToList();
        if (missing.Count > 0)
            throw new BookValidationException($"No entry point reaches: {string.Join(", ", missing)}.");
        var unused = book.Rules.Select(r => r.Action.Id).Except(validatedRules).ToList();
        if (unused.Count > 0)
            throw new BookValidationException($"No reachable state permits edition-wide rules: {string.Join(", ", unused)}.");
    }

    private static bool Permits(Transition edge, BigInteger flags) =>
        (flags & edge.Requires) == edge.Requires && (flags & edge.Forbids).IsZero;

    private static BigInteger Step(Transition edge, BigInteger flags) => (flags & ~edge.Remove) | edge.Add;

    private static bool FindDelayedWitnesses(Dictionary<string, Transition[]> transitions,
        Dictionary<string, BigInteger> witnesses, HashSet<string> ruleWitnesses, int ruleCount)
    {
        // A discovery can pay off hundreds of scenes later. Search for each outstanding
        // rule separately, so independent books, letters and conversations do not multiply.
        // Queue entries always carry the full flags of one actual path. The smaller key
        // only decides which paths to try. A missed path goes to the exhaustive validator.
        var goals = transitions.Values.SelectMany(edges => edges)
            .Where(e => e.SharedRule is not null && !ruleWitnesses.Contains(e.SharedRule))
            .DistinctBy(e => e.SharedRule).ToArray();
        var movementGuards = BigInteger.Zero;
        foreach (var (scene, edges) in transitions)
        foreach (var edge in edges)
            if (edge.To != scene) movementGuards |= edge.Requires | edge.Forbids;

        var budget = MaximumStates;
        foreach (var goal in goals)
        {
            if (ruleWitnesses.Contains(goal.SharedRule!)) continue;
            var guard = goal.Requires | goal.Forbids;
            var keyMask = guard | movementGuards;
            var seen = new HashSet<(string, BigInteger)>();
            var pending = new Queue<(string Scene, BigInteger Flags)>();
            void Enqueue(string scene, BigInteger flags)
            {
                if (seen.Add((scene, flags & keyMask))) pending.Enqueue((scene, flags));
            }

            // Start immediately after a reachable action that changes this rule's guard.
            foreach (var (scene, flags) in witnesses)
            foreach (var edge in transitions[scene])
            {
                if (((edge.Add | edge.Remove) & guard).IsZero || !Permits(edge, flags)) continue;
                var next = Step(edge, flags);
                if (!((flags ^ next) & guard).IsZero) Enqueue(edge.To, next);
            }
            while (!ruleWitnesses.Contains(goal.SharedRule!) && pending.TryDequeue(out var state))
            {
                if (--budget < 0) return false;
                foreach (var edge in transitions[state.Scene])
                {
                    if (!Permits(edge, state.Flags)) continue;
                    if (edge.SharedRule is not null) ruleWitnesses.Add(edge.SharedRule);
                    Enqueue(edge.To, Step(edge, state.Flags));
                }
            }
            if (!ruleWitnesses.Contains(goal.SharedRule!)) return false;
        }
        return ruleWitnesses.Count == ruleCount;
    }

    private static Dictionary<string, BigInteger> Bits(IEnumerable<string> names, int start) =>
        names.Distinct(StringComparer.Ordinal).Select((id, i) => (id, mask: BigInteger.One << (start + i)))
            .ToDictionary(item => item.id, item => item.mask, StringComparer.Ordinal);

    private static BigInteger Mask(IEnumerable<string> ids, Dictionary<string, BigInteger> bits) =>
        ids.Aggregate(BigInteger.Zero, (mask, id) => mask | bits.GetValueOrDefault(id));
}
