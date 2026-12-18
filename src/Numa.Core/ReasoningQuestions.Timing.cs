using System.Text.RegularExpressions;

namespace Numa.Core;

public static partial class ReasoningQuestions
{
    [GeneratedRegex(@"^(?:what can i (?:fit in|do in|finish in)|which choices fit in|what fits in) (?<amount>\d{1,6}|a|an|one|two|three|four|five|six|seven|eight|nine|ten|fifteen|twenty|thirty|forty five) (?<unit>minute|hour|day|min)s?$",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex TimeBudget();

    private sealed partial class Review
    {
        private Answer? TimingAnswer(string text)
        {
            var budget = TimeBudget().Match(text);
            if (budget.Success)
            {
                long minutes = Interval(budget);
                if (minutes is <1 or >525600 || state.Minute + minutes > int.MaxValue)
                    return new("Choose a shorter positive interval.");
                return Within(new(book,scene,state),(int)minutes,false);
            }
            if (text is "what can i do before my next deadline" or "what fits before my deadline" or
                "which choices fit before my next deadline" or "what can i finish before my deadline")
            {
                var plan = new ChoiceSchedule(book,scene,state);
                return plan.NextDeadline is int due ? Within(plan,due-state.Minute,true) :
                    new("I have no upcoming commitment with a known deadline.");
            }
            const string unknown = "I can't match that to a single available choice. Try its full wording.";
            foreach (var prefix in new[] { "which is faster ", "which is quicker ", "which takes less time ",
                "what is faster ", "what s quicker " })
            {
                if (!text.StartsWith(prefix,StringComparison.Ordinal)) continue;
                var pair = text[prefix.Length..].Split(" or ",StringSplitOptions.None);
                if (pair.Length != 2) return new(unknown);
                var plan = new ChoiceSchedule(book,scene,state);
                if (Named(plan,pair[0]) is not { } a || Named(plan,pair[1]) is not { } b) return new(unknown);
                if (a.Action.Id == b.Action.Id) return new("Both descriptions refer to the same choice.");
                string difference = a.Minutes == b.Minutes ? "Both take the same amount of story time." :
                    $"{(a.Minutes < b.Minutes ? a : b).Action.Label} saves {Math.Abs(a.Minutes-b.Minutes)} min.";
                return new(Join([difference,Describe(a),Describe(b)],unknown));
            }
            foreach (string prefix in new[] { "how long would it take to ", "how long does it take to ",
                "how long will it take to ", "when would i finish if i ", "what would i miss if i ",
                "what could expire if i ", "what would expire if i ", "would i miss anything if i " })
            {
                if (!text.StartsWith(prefix,StringComparison.Ordinal)) continue;
                var choice = Named(new(book,scene,state),text[prefix.Length..]);
                if (choice == null) return new(unknown);
                if (prefix.StartsWith("how ",StringComparison.Ordinal) || prefix.StartsWith("when ",StringComparison.Ordinal))
                    return new(Describe(choice));
                var notices = choice.Notices.DefaultIfEmpty("I know of no approaching deadline or change in availability for this choice.");
                return new(Join(notices.Prepend(Describe(choice)),unknown));
            }
            return null;
        }

        private ChoiceTiming? Named(ChoiceSchedule plan, string words)
        {
            if (StoryEngine.MatchAction(available,words) is not { } id ||
                available.FirstOrDefault(a => a.Id == id && !a.IsReaderControl) is not { } action) return null;
            return plan.Inspect(action);
        }

        private static string Describe(ChoiceTiming timing) => $"{timing.Action.Label} · {timing.Estimate}";

        private Answer Within(ChoiceSchedule plan, int minutes, bool before)
        {
            if (before && minutes == 0) return new("The deadline is now. There is no time left before it.");
            var fits = available.Where(a => !a.IsIncidental && !ReadingControls.Utility(a) &&
                    (before ? WorldRules.Duration(scene,a) < minutes : WorldRules.Duration(scene,a) <= minutes))
                // Use the time allowance to surface timed work first. Zero-time
                // decisions can otherwise fill all four places in a large scene.
                .OrderBy(a => WorldRules.Duration(scene,a) == 0).ThenBy(a => WorldRules.Duration(scene,a)).Take(32)
                .Select(plan.Inspect).OfType<ChoiceTiming>().Where(t => t.Stop == null)
                .DistinctBy(t => StoryEngine.MatchText(t.Action.Label)).Take(4).ToArray();
            if (fits.Length == 0) return new("I can't identify an available choice that fits without a scheduled pause.");
            var heading = before ? $"Your next deadline is in {minutes} min. These choices finish earlier on the current schedule." :
                $"These choices fit within {minutes} min on the current schedule.";
            return new(Join([heading,..fits.Select(t => Describe(t) + (t.Caution == null ? "" : $" · {t.Caution}"))],Unknown));
        }
    }
}
