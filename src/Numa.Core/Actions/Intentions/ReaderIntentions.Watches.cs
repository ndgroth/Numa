using System.Text.RegularExpressions;

namespace Numa.Core;

// A saved watch has no authority to take the requested action. It can stop
// waiting or interrupt an explicitly timed job and give its owner a reminder.
public sealed record WatchCondition(string Kind, string? Subject = null, int? Deadline = null)
{
    public int? SinceRevision { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<WatchCondition>? Alternatives { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public FollowUpPlan? Fallback { get; init; }
}

public static partial class ReaderIntentions
{
    [GeneratedRegex(@"^(?:(?<wait>wait (?:until|for))|(?<tell>tell me when|let me know when|notify me when)|keep (?<activity>[\p{L} '’-]{1,60}) until) (?<condition>.+?)(?:,? (?:but )?(?:for )?(?:up to|no longer than|at most) (?<count>[\w -]+) (?<unit>minutes?|hours?|min))?$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex WaitPattern();

    // Keep clock punctuation intact. A duration such as "1h30" and a
    // destination such as "jusqu'à 1h30" have different meanings.
    private const string ClockDigits = @"[0-9]{1,4}:[0-9]{2}";
    private const string EnglishHour = @"(?<hour>[0-9]{1,4}|[a-z]{3,})";
    private const string Period = @" *(?<period>[ap])\.?m";
    private const string EnglishClock = @"(?<time>noon|midnight|" + ClockDigits + @")|" +
        EnglishHour + @"(?::(?<minute>[0-9]{2}))?" + Period +
        @"|(?:(?:a )?quarter (?:(?<past>past)|(?<to>to))|(?<half>half past)) " +
        @"(?:(?<time>noon|midnight)|" + EnglishHour + @"(?:" + Period + @")?)";
    private const string FrenchClock = @"(?<time>" + ClockDigits + @")|(?<hour>[0-9]{1,4}) *h *(?<minute>[0-9]{2})|" +
        @"(?:(?<time>midi|minuit)|(?<hour>[0-9]{1,4}) *h|(?<hour>[0-9]{1,4}|[a-z]+(?:[ -][a-z]+){0,3}) heures?)" +
        @"(?: (?:(?<past>et quart)|(?<half>et demie?)|(?<to>moins le quart)))?";
    [GeneratedRegex(@"^(?:(?:i )?wait until (?:" + EnglishClock + @")|" +
        @"(?<fr>(?:j['’]attends|attends|attendre|attendez) jusqu['’][aà] )(?:" + FrenchClock + @"))$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex ClockWait();

    private static Match MatchClockWait(string input) =>
        ClockWait().Match(input.TrimEnd().Replace('\u00a0', ' ').Replace('\u202f', ' '));

    private static int ClockDeadline(BookEdition book, Reading state, Match clock, bool french)
    {
        var groups = clock.Groups;
        int offset = groups["past"].Success ? 15 : groups["half"].Success ? 30 : groups["to"].Success ? -15 : 0;
        if (groups["time"].Success)
            return Deadline(book, state, ClockMinute(book, groups["time"].Value), offset);

        string text = groups["hour"].Value;
        int hour = PhysicalItems.TimeCount(text, french);
        int minute = groups["minute"].Success ? int.Parse(groups["minute"].Value) : 0;
        if (minute >= 60 || hour == 0 && !char.IsAsciiDigit(text[0]))
            throw new InvalidOperationException(french ? "Choisissez une heure valide." : "Choose a valid clock time.");
        if (groups["period"].Success)
        {
            if (hour is < 1 or > 12 || (book.Calendar?.MinutesPerDay ?? 1440) != 1440)
                throw new InvalidOperationException("Use AM or PM only with hours 1 to 12 on a 24-hour story day.");
            hour = hour % 12 + (groups["period"].Value.Equals("p", StringComparison.OrdinalIgnoreCase) ? 12 : 0);
        }
        return Deadline(book, state, hour * 60 + minute, offset);
    }

    [GeneratedRegex(@"^if (?:nobody|no one) calls by (?<time>noon|midnight|\d{1,2}:\d\d),? remind me to (?<action>.+)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex AbsencePattern();

    private static (StoryAction Action,Reading State)? WatchRequest(BookEdition book,Scene scene,Reading state,
        string request,IReadOnlyList<StoryAction> pool)
    {
        if (request.Length is < 9 or > 400 || request.Any(char.IsControl)) return null;
        string input = request.Trim().TrimEnd('.', '!').TrimEnd();
        if (MatchClockWait(input) is { Success:true } clock)
        {
            bool french = clock.Groups["fr"].Success;
            int duration = ClockDeadline(book,state,clock,french) - state.Minute;
            // Deadlines recur tomorrow. Waiting for the time already shown
            // must not silently skip a whole story day.
            if (duration == (book.Calendar?.MinutesPerDay ?? 1440))
                throw new InvalidOperationException(french ? "Il est déjà cette heure." : "It is already that time.");
            if (duration > 1440)
                throw new InvalidOperationException(french ? "Attendez au maximum 1 440 minutes." :
                    "Choose a wait of at most 1,440 minutes.");
            return WaitUntil(book,scene,state,duration,french);
        }
        if (book.FormatVersion >= 20 && AdditionalWatch(book,scene,state,input,pool) is { } additional)
            return additional;
        var absent = AbsencePattern().Match(input);
        var match = WaitPattern().Match(input);
        if (!match.Success && !absent.Success) return null;
        WatchCondition condition;
        string label = input;
        if (absent.Success)
        {
            int deadline = Deadline(book,state,absent.Groups["time"].Value);
            var task = absent.Groups["action"].Value.Trim();
            if (task.Length is 0 or > 160 || !PassageSafety.Allows(book,scene,state,task))
                throw new InvalidOperationException("Choose a short reminder for an observable deadline.");
            condition = new("no-call",task,deadline);
        }
        else
        {
            string target = StoryEngine.MatchText(match.Groups["condition"].Value);
            if (target.Length > 120 || target.Length == 0) return null;
            if (ParseConditions(book,scene,state,target) is not { } parsed)
            {
                if (match.Groups["wait"].Value.Equals("wait for",StringComparison.OrdinalIgnoreCase) &&
                    !match.Groups["count"].Success) return null;
                if (match.Groups["tell"].Success) return null; // Could be a question addressed to a character.
                throw new InvalidOperationException("Specify a known reply, a call, an arrival or a visible opening or closing.");
            }
            condition = parsed;
            if (match.Groups["count"].Success)
            {
                var words = StoryEngine.MatchText(match.Groups["count"].Value).Split(' ');
                if (StatementMeaning.Numbers(words).Take(2).ToArray() is not [var number] ||
                    !int.TryParse(number,out int limit) || limit is < 1 or > 1440)
                    throw new InvalidOperationException("Choose a wait of 1 to 1,440 minutes.");
                if (match.Groups["unit"].Value.StartsWith("h",StringComparison.OrdinalIgnoreCase)) limit *= 60;
                if (limit is < 1 or > 1440 || limit > int.MaxValue - state.Minute)
                    throw new InvalidOperationException("Choose a wait of 1 to 1,440 minutes.");
                condition = condition with { Deadline = state.Minute + limit };
            }
            if (!match.Groups["tell"].Success)
            {
                CheckUnread(scene,state,pool,condition);
                if (match.Groups["activity"].Success)
                {
                    string activity = StoryEngine.MatchText(match.Groups["activity"].Value);
                    return WorkUntil(book,scene,state,pool,activity,condition,input);
                }
                int duration = condition.Deadline - state.Minute ?? 60;
                return WaitUntil(book,scene,state,duration,false,condition);
            }
        }
        return Arm(book,scene,state,condition,label);
    }

    private static (StoryAction Action,Reading State) Arm(BookEdition book,Scene scene,Reading state,WatchCondition condition,string label)
    {
        if (CapacityError(Pending(scene,state,book).Count()) is { } full)
            throw new InvalidOperationException(full);
        if (Pending(scene,state).Any(d => d.Watch is { } prior &&
            (prior with { SinceRevision=null, Alternatives=null }) == (condition with { Alternatives=null }) &&
            (prior.Alternatives ?? []).SequenceEqual(condition.Alternatives ?? [])))
            throw new InvalidOperationException("That reminder is already active.");
        var action = new StoryAction
        {
            Id="reader:instruction", Label="Set a reminder", IsReaderControl=true,
            Passage="The reminder is set.", Directive=new(state.Revision+1,scene.ViewpointId,"watch",label)
                { Watch=condition with { SinceRevision=state.Revision+1 } }
        };
        return (action,StoryEngine.ApplyResolved(book,state,action));
    }

    private static WatchCondition? ParseCondition(BookEdition book,Scene scene,Reading state,string text)
    {
        if (book.FormatVersion >= 20 && text is "the weather gets worse" or "weather gets worse" or
            "weather worsens" or "the weather worsens" or "a storm starts") return new("weather");
        if (text is "someone arrives" or "somebody arrives" or "anyone arrives" or "someone comes" or "someone enters")
            return new("arrival");
        if (text is "someone calls" or "somebody calls" or "a call" or "the phone rings") return new("call");
        if (text is "a reply" or "the reply" or "a response" or "a reply arrives" or "the reply arrives")
            return new("reply");
        foreach (var suffix in new[] {" replies"," responds"," answers"," s reply"," s response"," calls"," arrives"})
        {
            if (!text.EndsWith(suffix,StringComparison.Ordinal)) continue;
            var name = text[..^suffix.Length];
            if (name.Length == 0) return null;
            // Resolve names against known participants and actual contact
            // history. A hidden roster, address or message never grants a name.
            var known = new HashSet<string>();
            foreach (var person in scene.People.Where(p => !p.Masked))
                if (person.Aliases.Append(person.Name).Any(n => StoryEngine.MatchText(n) == name)) known.Add(person.Id);
            foreach (var memory in state.CharacterMemories.Where(m => m.CharacterId == scene.ViewpointId &&
                m.SubjectName != null && ReadingConcepts.Remembered(state,m) && StoryEngine.MatchText(m.SubjectName) == name))
                known.Add(memory.SubjectId);
            foreach (var change in state.SocialHistory.Where(c => c.Message != null && c.ActorId == scene.ViewpointId &&
                c.Message.Sender == c.ActorId && c.Message.SenderStatus == "sent"))
            {
                if (change.Revision < 1 || change.Revision > state.Turns.Count) continue;
                var named = " " + StoryEngine.MatchText(state.Turns[change.Revision-1].Label) + " ";
                if (named.Contains(" " + name + " ",StringComparison.Ordinal) &&
                    book.CastById?.GetValueOrDefault(change.Message!.Recipient) is { } contact &&
                    contact.Aliases.Append(contact.Name).Append(contact.Name.Split(' ')[0])
                        .Any(alias => StoryEngine.MatchText(alias) == name)) known.Add(contact.Id);
            }
            if (known.Count != 1) throw new InvalidOperationException("Name a single known contact.");
            return new(suffix switch { " arrives" => "arrival", " calls" => "call", _ => "reply" },known.Single());
        }
        foreach (var verb in new[] { " opens", " closes", " shuts", " is open", " is closed" })
        {
            if (!text.EndsWith(verb,StringComparison.Ordinal)) continue;
            var noun = text[..^verb.Length];
            if (noun.StartsWith("the ",StringComparison.Ordinal)) noun = noun[4..];
            if (noun.Length < 2 || !(" " + StoryEngine.MatchText(SceneContinuity.Passage(scene,state)) + " ")
                .Contains(" " + noun + " ",StringComparison.Ordinal)) return null;
            return new(verb.Contains("open",StringComparison.Ordinal) ? "open" : "closed",noun);
        }
        return null;
    }
}
