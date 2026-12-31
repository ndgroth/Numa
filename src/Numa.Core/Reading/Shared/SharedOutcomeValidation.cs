using System.Numerics;

namespace Numa.Core;

internal static class SharedOutcomeValidation
{
    private const int MaximumStates = 100_000;

    private readonly record struct Branch(int Seat, int First, int Second, int Third, int Fourth);
    private readonly record struct Rule(int To, ulong Requires, ulong Forbids, ulong Add, ulong Remove, int LastSeat)
    {
        internal ulong Apply(ulong facts) => (facts & ~Remove) | Add;
    }

    private sealed record Decision(Rule[] Rules, ulong[][] Options)
    {
        internal ulong Matching(ulong facts)
        {
            ulong mask = 0;
            for (var index = 0; index < Rules.Length; index++)
                if ((facts & Rules[index].Requires) == Rules[index].Requires && (facts & Rules[index].Forbids) == 0)
                    mask |= 1UL << index;
            return mask;
        }
    }

    internal static int Check(PairedStory story)
    {
        var bits = (story.GroupFacts ?? []).Select((fact, index) => (fact, bit: 1UL << index))
            .ToDictionary(pair => pair.fact, pair => pair.bit, StringComparer.Ordinal);
        var arrivals = story.Sections.Select(_ => new HashSet<ulong>()).ToArray();
        var decisions = story.Sections.Select(Compile).ToArray();
        arrivals[0].Add(0);
        var budget = MaximumStates;
        for (var index = 0; index < story.Sections.Length; index++)
        {
            if (arrivals[index].Count == 0)
                throw new BookValidationException($"Shared section {index} cannot be reached by any choice sequence.");
            if (decisions[index] is not { } decision) continue;
            ulong reachedRules = 0;
            foreach (var facts in arrivals[index])
            {
                var visited = new HashSet<(int Seat, ulong Matching)>();
                Explore(0, decision.Matching(facts));

                void Explore(int seat, ulong candidates)
                {
                    if (!visited.Add((seat, candidates))) return;
                    CountState();
                    var first = BitOperations.TrailingZeroCount(candidates);
                    var rule = decision.Rules[first];
                    if (rule.LastSeat < seat)
                    {
                        reachedRules |= 1UL << first;
                        arrivals[rule.To].Add(rule.Apply(facts));
                        return;
                    }
                    foreach (var option in decision.Options[seat]) Explore(seat + 1, candidates & option);
                }
            }
            // The final unconditional rule may be redundant when other rules already cover every choice.
            for (var ruleIndex = 0; ruleIndex < decision.Rules.Length - 1; ruleIndex++)
                if ((reachedRules & (1UL << ruleIndex)) == 0)
                    throw new BookValidationException($"Rule {ruleIndex} in shared section {index} can never take effect.");
        }

        // Compare future reading behavior from the end back. A changed flag is only
        // consequential if it changes the next scene or how some later choices resolve.
        var continuations = story.Sections.Select(_ => new Dictionary<ulong, int>()).ToArray();
        var nextIdentity = 0;
        var effectiveSeats = 0;
        var jointDecisions = 0;
        for (var index = story.Sections.Length - 1; index >= 0; index--)
        {
            if (decisions[index] is not { } decision)
            {
                var ending = nextIdentity++;
                foreach (var facts in arrivals[index]) continuations[index].Add(facts, ending);
                continue;
            }
            var branches = new Dictionary<Branch, int>();
            var versions = new Dictionary<int, int>();
            // In v3 two routes can reach the same page but have different
            // witnessed consequences. Only actually changed, visible facts
            // count. A private flag or a repeated no-op is still insufficient.
            var observations = new Dictionary<(int Continuation,string Receipt),int>();
            var wording = new Dictionary<(int Seat,string Text),char>();
            var sharedDecision = false;
            foreach (var facts in arrivals[index])
            {
                var memo = new Dictionary<(int Seat, ulong Matching), int>();
                var contextSeats = 0;
                var root = Compare(0, decision.Matching(facts));
                if (!versions.TryGetValue(root, out var identity)) versions.Add(root, identity = nextIdentity++);
                continuations[index].Add(facts, identity);
                effectiveSeats |= contextSeats;
                sharedDecision |= BitOperations.PopCount((uint)contextSeats) >= 2;

                int Compare(int seat, ulong candidates)
                {
                    if (memo.TryGetValue((seat, candidates), out var cached)) return cached;
                    CountState();
                    var indexOfRule = BitOperations.TrailingZeroCount(candidates);
                    var rule = decision.Rules[indexOfRule];
                    int result;
                    if (rule.LastSeat < seat)
                    {
                        var after = rule.Apply(facts);
                        result = continuations[rule.To][after];
                        if (story.Version==3 && after!=facts &&
                            story.Sections[index].Rules![indexOfRule].Observations is { Length:>0 } lines)
                        {
                            // At most 48 rules with 48 lines each. Intern each
                            // displayed line once rather than copying all prose
                            // for every combination in the bounded state graph.
                            var shown = new List<char>();
                            foreach (var line in lines)
                            {
                                if (((after^facts)&bits[line.Fact])==0) continue;
                                var key=(line.Seat,line.Text);
                                if (!wording.TryGetValue(key,out char code))
                                    wording[key]=code=checked((char)(wording.Count+1));
                                shown.Add(code);
                            }
                            if (shown.Count>0)
                            {
                                var key=(result,new string(shown.ToArray()));
                                if (!observations.TryGetValue(key,out result))
                                    observations[key]=result=nextIdentity++;
                            }
                        }
                    }
                    else
                    {
                        Span<int> children = stackalloc int[StoryEngine.MaximumSuggestions];
                        children.Fill(-1);
                        var choices = decision.Options[seat];
                        for (var choice = 0; choice < choices.Length; choice++)
                            children[choice] = Compare(seat + 1, candidates & choices[choice]);
                        result = children[0];
                        if (children[..choices.Length].ContainsAnyExcept(result))
                        {
                            contextSeats |= 1 << seat;
                            var branch = new Branch(seat, children[0], children[1], children[2], children[3]);
                            if (!branches.TryGetValue(branch, out result)) branches.Add(branch, result = nextIdentity++);
                        }
                    }
                    memo.Add((seat, candidates), result);
                    return result;
                }
            }
            if (sharedDecision) jointDecisions++;
        }
        for (var seat = 0; seat < story.Roles.Length; seat++)
            if ((effectiveSeats & (1 << seat)) == 0)
                throw new BookValidationException($"Shared role '{story.Roles[seat]}' has no reachable choice that changes the outcome.");
        return jointDecisions;

        void CountState()
        {
            if (--budget < 0)
                throw new BookValidationException("Shared outcome validation exceeded its state limit. Simplify the rules or persistent facts.");
        }

        Decision? Compile(SharedSection section)
        {
            if (section.Ending) return null;
            var authored = section.Rules!;
            var rules = authored.Select(rule => new Rule(rule.To, Mask(rule.Requires), Mask(rule.Forbids),
                Mask(rule.Add), Mask(rule.Remove), (rule.Choices ?? []).Select(choice => choice.Seat).DefaultIfEmpty(-1).Max())).ToArray();
            var all = (1UL << rules.Length) - 1;
            var options = section.Views.Select(view => Enumerable.Repeat(all, Math.Max(1, view.Choices.Length)).ToArray()).ToArray();
            for (var ruleIndex = 0; ruleIndex < rules.Length; ruleIndex++)
                foreach (var condition in authored[ruleIndex].Choices ?? [])
                    for (var choice = 0; choice < options[condition.Seat].Length; choice++)
                        if (choice != condition.Choice) options[condition.Seat][choice] &= ~(1UL << ruleIndex);
            return new(rules, options);
        }

        ulong Mask(string[]? names)
        {
            ulong mask = 0;
            foreach (var name in names ?? []) mask |= bits[name];
            return mask;
        }
    }
}
