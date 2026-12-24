namespace Numa.Core;

public enum NarrativeFreedom { Faithful, Guided, Free }

public sealed record ReaderDirective(int Revision,string ActorId,string Kind,string Text)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public PersonalIntention? Intention { get; init; }
    [System.Text.Json.Serialization.JsonInclude]
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    internal MemoryMatch? Connection { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ActivityState? Job { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public WatchCondition? Watch { get; init; }
    public string? Trigger { get; init; }
    public int? Reference { get; init; }
    public Guid? ItemId { get; init; }
    public DirectorCue? Event { get; init; }
}

public sealed record IntentionCard(int Id,string Label,string? ReadyAction,bool Order)
{
    public string? Cue { get; init; }
    public bool Related { get; init; }
}

public sealed class ClarificationNeeded(IReadOnlyList<string> options,
    string message="Which action do you mean? Choose one or add more detail.") :
    InvalidOperationException(message)
{
    public IReadOnlyList<string> Options { get; } = options;
}

public static partial class ReaderIntentions
{
    public const int MaximumIntentions = 8;
    public const int MaximumConditionLength = 140;
    public const int MaximumIntentionLength = 200;

    private static string? CapacityError(int count) => count >= MaximumIntentions
        ? "Finish or cancel an open intention to make room." : null;

    // Both the structured editor and the command parser use the same bounds.
    // A condition is one field, so it cannot contain the command separator.
    public static string? IntentionError(string text, string? trigger, int count)
    {
        if (CapacityError(count) is { } full) return full;
        if (trigger != null)
        {
            if (trigger.Length > MaximumConditionLength || trigger.Any(char.IsControl) ||
                StoryEngine.MatchText(trigger).Length == 0)
                return $"Name an observable condition in up to {MaximumConditionLength} characters.";
            if (trigger.Contains(" then ", StringComparison.OrdinalIgnoreCase) ||
                trigger.EndsWith(" then", StringComparison.OrdinalIgnoreCase))
                return "Put the action in the separate action field.";
        }
        return text.Length is 0 or > MaximumIntentionLength || text.Any(char.IsControl) ||
            StoryEngine.MatchText(text).Length == 0 || IsControl(text)
            ? $"Name one intention in up to {MaximumIntentionLength} characters." : null;
    }

    public static NarrativeFreedom Freedom(Reading state) =>
        state.Directives.FindLast(d => d.Kind == "freedom")?.Text switch
        {
            "faithful" => NarrativeFreedom.Faithful,
            "guided" => NarrativeFreedom.Guided,
            _ => NarrativeFreedom.Free
        };

    public static bool IsControl(string request) =>
        (request.StartsWith("if ",StringComparison.OrdinalIgnoreCase) ||
            request.StartsWith("when ",StringComparison.OrdinalIgnoreCase) && !request.EndsWith('?')) &&
            ConditionalRequest().IsMatch(request) ||
        new[] { "goal:","always:","when:","cancel intention ","carry out ","freedom:","direct:","recall:","notice:" }
            .Any(prefix => request.StartsWith(prefix,StringComparison.OrdinalIgnoreCase));

    public static bool Available(Scene scene,Reading state) => !scene.Ending && state.Branch == null &&
        ReadingWorld.Position(state) < 0 && scene.Id != "choose-viewpoint" && scene.Interventions.Count == 0 &&
        scene.ViewpointId != "source-narrator";

    // Clock and watch callers need only ordinary instructions. Include private
    // comparisons only when their original route and decision can be verified.
    private static IEnumerable<ReaderDirective> Pending(Scene scene,Reading state,BookEdition? book = null)
    {
        var closed = new HashSet<int>();
        for (int i = state.Directives.Count - 1; i >= 0; i--)
        {
            var instruction = state.Directives[i];
            if (instruction.ActorId != scene.ViewpointId) continue;
            if (instruction.Kind is "cancel" or "fulfilled" && instruction.Reference is int id) closed.Add(id);
            if (!closed.Contains(instruction.Revision) && (instruction.Kind is "goal" or "always" or "when" or "watch" ||
                instruction.Kind == "reflection" && book != null && RetainsDecision(state,instruction) &&
                SameHistory(book,scene,state,instruction)))
                yield return instruction;
        }
    }

    private static bool Triggered(BookEdition book,Scene scene,Reading state,ReaderDirective instruction)
    {
        if (instruction.Trigger == null) return true;
        var trigger = StoryEngine.MatchText(instruction.Trigger);
        if (trigger.StartsWith("minute ",StringComparison.Ordinal) && int.TryParse(trigger.AsSpan(7),out int minute))
            return state.Minute >= minute;
        // A condition refers to a disclosed report. Private IDs and undiscovered
        // event records are never a source of truth for a reader instruction.
        bool Match(string? label) => StoryEngine.MatchText(label) == trigger;
        return Match(scene.Location) || Match(state.Environment?.Title) ||
            ReadingConcepts.Visible(scene,state).Any(c=>Match(c.Label+" "+c.Value)) ||
            FactVisibility.ForPrompt(book,scene,state).Any(f => Match(f.Label)) ||
            Situations.Visible(book,scene,state).Any(Match) || StoryTime.Visible(book,scene,state).Any(Match) ||
            state.PersonalItems.Any(i => i.HolderId == scene.ViewpointId && !i.Consumed && Match(i.Name)) ||
            state.CharacterMemories.TakeLast(64).Any(m => m.CharacterId == scene.ViewpointId &&
                m.Kind == "event-observation" && ReadingConcepts.Remembered(state,m) && Match(m.Item));
    }

    public static IReadOnlyList<IntentionCard> Visible(BookEdition book,Scene scene,Reading state,IReadOnlyList<StoryAction>? pool=null)
    {
        if (state.Directives.Count == 0 || !Available(scene,state)) return [];
        var cards = new List<IntentionCard>();
        foreach (var instruction in Pending(scene,state,book))
        {
            if (instruction.Intention is { } intention)
            {
                if (!PassageSafety.Allows(book,scene,state,intention.Label))
                    continue;
                pool ??= StoryEngine.Available(book,state);
                var opportunity = pool.FirstOrDefault(a => a.FulfillsIntention == instruction.Revision);
                cards.Add(new(instruction.Revision,intention.Label,opportunity?.Id,false)
                    { Cue = intention.Cue, Related = opportunity?.Connection != null });
                continue;
            }
            if (instruction.Watch != null)
            {
                if (instruction.Watch.Fallback is { } follow && Ready(state,instruction))
                {
                    pool ??= StoryEngine.Available(book,state);
                    cards.Add(new(instruction.Revision,follow.Label,Confirmable(scene,state,pool,instruction),false));
                    continue;
                }
                cards.Add(new(instruction.Revision,instruction.Text,null,false));
                continue;
            }
            pool ??= StoryEngine.Available(book,state);
            var command = StoryEngine.MatchAction(pool,instruction.Text);
            var ready = command != null && Triggered(book,scene,state,instruction) &&
                !state.Directives.TakeLast(16).Any(d => d.Reference == instruction.Revision &&
                    d.Kind == "performed" && d.Revision == state.Revision);
            var prefix = instruction.Kind switch
            {
                "when" => $"When {instruction.Trigger}, ",
                "always" => "Whenever possible, ",
                _ => ""
            };
            cards.Add(new(instruction.Revision,prefix+instruction.Text,ready ? command : null,instruction.Kind != "goal"));
        }
        return cards;
    }

    // Preview and execution must agree, including after a standing order ran.
    internal static IntentionCard? NextOrder(Reading state, IReadOnlyList<IntentionCard> cards) =>
        cards.Where(c => c.Order && c.ReadyAction != null)
            .OrderBy(c => state.Directives.FindLast(d => d.Kind == "performed" && d.Reference == c.Id)?.Revision ?? 0)
            .ThenBy(c => c.Id).FirstOrDefault();

    internal static Reading Record(BookEdition book,Scene scene,Reading before,Reading next,StoryAction action)
    {
        var added = new List<ReaderDirective>();
        if (action.Directive is { } instruction) added.Add(instruction);
        if (action.ItemUpdate is { } item)
            added.Add(new(next.Revision,scene.ViewpointId,"focus",item.Name) { ItemId=item.Id });
        if (action.Directive == null && before.Directives.Count > 0 && Available(scene,before))
        {
            foreach (var order in Pending(scene,before,book))
            {
                if (order.Intention != null)
                {
                    if (action.FulfillsIntention == order.Revision)
                        added.Add(new(next.Revision,scene.ViewpointId,"fulfilled",action.Label)
                            { Reference=order.Revision, Connection=action.Connection });
                    continue;
                }
                if (Ready(before,order) && order.Watch?.Fallback is { Contact:null } &&
                    Confirmable(scene,before,[action],order) == action.Id)
                    added.Add(new(next.Revision,scene.ViewpointId,"fulfilled",action.Label) { Reference=order.Revision });
                if (order.Watch != null) continue;
                if (StoryEngine.MatchAction([action],order.Text) == null || !Triggered(book,scene,before,order)) continue;
                added.Add(new(next.Revision,scene.ViewpointId,order.Kind=="always" ? "performed" : "fulfilled",action.Label)
                    { Reference=order.Revision });
            }
        }
        return added.Count == 0 ? next : next with { Directives=[..next.Directives,..added] };
    }

    public static (StoryAction Action,Reading State)? Control(BookEdition book,Reading state,string request,
        IReadOnlyList<StoryAction> pool)
    {
        var scene = book.FindScene(state.SceneId)!.At(state);
        if (!Available(scene,state)) return null;
        if (book.FormatVersion>=22 && request.Equals("cancel plan",StringComparison.OrdinalIgnoreCase))
        {
            var cancel=new StoryAction
            {
                Id="reader:instruction", Label="Cancel plan", Passage="The remaining steps were set aside.",
                IsReaderControl=true, Directive=new(state.Revision+1,scene.ViewpointId,"cancel-plan","")
            };
            return (cancel,StoryEngine.ApplyResolved(book,state,cancel));
        }
        if (book.FormatVersion >= 21 && GoalPlanning.Schedule(book,state,request,pool) is { } advice)
        {
            if (advice.Options.Count==0) throw new InvalidOperationException(advice.Reason);
            throw new ClarificationNeeded(advice.Options,advice.Reason);
        }
        if (ActivityControl(book,scene,state,request,pool) is { } activity) return activity;
        if (WatchRequest(book,scene,state,ProspectiveOrder(book,request),pool) is { } watch) return watch;
        if (request.Equals("follow orders",StringComparison.OrdinalIgnoreCase))
        {
            var cards = Visible(book,scene,state,pool).Where(c => c.Order).ToArray();
            if (cards.Length == 0) throw new InvalidOperationException("Set a standing or conditional order first.");
            // Fair rotation. A newly eligible conditional order goes before a
            // standing instruction the actor has already carried out.
            var first = NextOrder(state, cards);
            if (first != null)
            {
                var action = pool.Single(a => a.Id == first.ReadyAction);
                return (action,StoryEngine.Apply(book,state,action.Id));
            }
            int minutes = DueMinute(scene,state) is int due ? Math.Min(1440,due-state.Minute) : 1;
            return PhysicalItems.Wait(book,state,$"wait {minutes} minutes");
        }
        if (request.Equals("stay silent",StringComparison.OrdinalIgnoreCase) ||
            request.Equals("remain silent",StringComparison.OrdinalIgnoreCase) ||
            request.Equals("wait",StringComparison.OrdinalIgnoreCase))
        {
            var silent = !request.Equals("wait",StringComparison.OrdinalIgnoreCase);
            var wait = new StoryAction
            {
                Id=silent ? "reader:silence" : "wait-in-place", Label=silent ? "Stay silent" : "Wait",
                Passage=silent ? "A minute passes without an answer." : "A minute passes.", Minutes=1,
                Quiet=true, IsReaderControl=true, WitnessSummary=silent ? "A minute passes without an answer." : null
            };
            return (wait,StoryEngine.ApplyResolved(book,state,wait));
        }
        if (!IsControl(request) || request.StartsWith("direct:",StringComparison.OrdinalIgnoreCase) ||
            request.StartsWith("notice:",StringComparison.OrdinalIgnoreCase)) return null;
        if (request.Any(char.IsControl) || request.Length > 400)
            throw new InvalidOperationException("Keep the instruction on one line of up to 400 characters.");
        var revision = state.Revision+1;
        var actor = scene.ViewpointId;
        ReaderDirective directive;
        string passage;
        if (request.StartsWith("cancel intention ",StringComparison.OrdinalIgnoreCase) ||
            request.StartsWith("carry out ",StringComparison.OrdinalIgnoreCase))
        {
            var id = int.TryParse(request[(request.LastIndexOf(' ')+1)..],out var number) ? number : -1;
            var card = Visible(book,scene,state,pool).SingleOrDefault(c => c.Id == id) ??
                throw new InvalidOperationException("That intention is unavailable for this viewpoint.");
            if (request.StartsWith("carry out ",StringComparison.OrdinalIgnoreCase))
            {
                if (card.ReadyAction == "reader:confirm-speech" &&
                    Pending(scene,state).Single(d => d.Revision == id).Watch?.Fallback is { Contact: { } actorId, Words: { } words })
                {
                    var spoken = CharacterDialogue.Speak(book,state,actorId,words,null);
                    return (spoken.Action,spoken.State with { Directives=[..spoken.State.Directives,
                        new(spoken.State.Revision,scene.ViewpointId,"fulfilled",card.Label) { Reference=id }] });
                }
                var action = pool.FirstOrDefault(a => a.Id == card.ReadyAction) ??
                    throw new InvalidOperationException("That intention cannot be carried out yet.");
                return (action,StoryEngine.Apply(book,state,action.Id));
            }
            directive = new(revision,actor,"cancel","") { Reference=id };
            passage = "The instruction was withdrawn.";
        }
        else
        {
            var separator = request.IndexOf(':');
            if (separator <= 0) throw new InvalidOperationException("Choose a supported condition and action.");
            var kind = request[..separator].ToLowerInvariant();
            var text = request[(separator+1)..].Trim();
            string? trigger = null;
            if (kind == "when")
            {
                int split = text.IndexOf(" then ",StringComparison.OrdinalIgnoreCase);
                if (split <= 0) throw new InvalidOperationException("Separate the condition and action with “then”.");
                trigger = text[..split].Trim();
                text = text[(split+6)..].Trim();
            }
            if (kind == "freedom")
            {
                text = text.ToLowerInvariant();
                if (text is not ("faithful" or "guided" or "free"))
                    throw new InvalidOperationException("Choose Faithful, Guided or Free.");
                passage = $"Narrative freedom is now {text}.";
            }
            else
            {
                if (IntentionError(text, trigger, Pending(scene,state,book).Count()) is { } error)
                    throw new InvalidOperationException(error);
                passage = "A personal intention was saved.";
            }
            directive = new(revision,actor,kind,text) { Trigger=trigger };
        }
        var control = new StoryAction
        {
            Id="reader:instruction", Label="Reading instructions", Passage=passage,
            Directive=directive, IsReaderControl=true
        };
        return (control,StoryEngine.ApplyResolved(book,state,control));
    }

    internal static Reading CompleteAmounts(BookEdition book,Scene scene,Reading state)
    {
        if(book.Situations.Count==0 || state.Directives.Count==0 || !Available(scene,state))return state;
        var completed=Pending(scene,state).Where(d=>d.Kind=="goal" &&
                GoalPlanning.Quantity(book,scene,state,d.Text) is {} requirement &&
                Situations.Meets(state,requirement,scene.ViewpointId))
            .Select(d=>new ReaderDirective(state.Revision,scene.ViewpointId,"fulfilled",d.Text){Reference=d.Revision}).ToArray();
        return completed.Length==0?state:state with {Directives=[..state.Directives,..completed]};
    }

    internal static int? DueMinute(Scene scene,Reading state)
    {
        int? first=null;
        foreach (var instruction in Pending(scene,state))
        {
            if (instruction.Watch?.Deadline is int limit && limit > state.Minute && (first == null || limit < first))
                first = limit;
            if (instruction.Trigger == null) continue;
            var condition=StoryEngine.MatchText(instruction.Trigger);
            if (condition.StartsWith("minute ",StringComparison.Ordinal) && int.TryParse(condition.AsSpan(7),out int due) &&
                due > state.Minute && (first == null || due < first)) first=due;
        }
        return first;
    }

    public static IEnumerable<string> VisibleEvents(Scene scene,Reading state) =>
        state.Directives.AsEnumerable().Reverse().Where(d => d.Event?.SceneId == scene.Id &&
            d.ActorId == scene.ViewpointId).Take(4).Select(d => d.Event!.Passage);

    internal static IEnumerable<StoryAction> Responses(BookEdition book,Scene scene,Reading state)
    {
        if (!Available(scene,state)) yield break;
        var closed = new HashSet<int>();
        foreach (var entry in state.Directives.AsEnumerable().Reverse())
        {
            if (entry.ActorId != scene.ViewpointId) continue;
            if (entry.Kind=="respond" && entry.Reference is int id) closed.Add(id);
            if (entry.Event is not { } cue || cue.SceneId != scene.Id || closed.Contains(entry.Revision) ||
                !PassageSafety.Allows(book,scene,state,cue.Response) || !PassageSafety.Allows(book,scene,state,cue.Outcome)) continue;
            yield return new StoryAction { Id=$"reader:respond:{entry.Revision}", Label=cue.Response, Passage=cue.Outcome,
                Directive=new(state.Revision+1,scene.ViewpointId,"respond",cue.Response) { Reference=entry.Revision },
                IsReaderControl=true };
        }
    }

    public static (StoryAction Action, Reading State) Direct(BookEdition book,Reading state,DirectorCue cue,string visible,bool reviewed)
    {
        var scene = book.FindScene(state.SceneId)!.At(state);
        var authored = book.Calendar?.Cues.Contains(cue) == true;
        if (!Available(scene,state) || scene.Id != cue.SceneId || !authored && (!reviewed || Freedom(state) == NarrativeFreedom.Faithful) ||
            !visible.Contains(cue.Evidence,StringComparison.Ordinal) || !cue.Evidence.Any(char.IsLetterOrDigit) ||
            state.Directives.Any(d => d.Event == cue) || StoryEngine.NamesPreparedAction(book,state,cue.Response) ||
            WorldLaws.NamesOperation(scene,cue.Response) || ReadingWorld.NamesInteraction(state,cue.Response) ||
            StoryEngine.MatchAction(StoryEngine.Available(book,state),cue.Response) != null ||
            new[]{cue.Label,cue.Passage,cue.Response,cue.Outcome}.Any(text =>
                !PassageSafety.Allows(book,scene,state,text,visiblePassage:visible)))
            throw new InvalidOperationException("That event cannot be introduced here.");
        var action = new StoryAction
        {
            Id="reader:direct", Label=cue.Label, Passage=cue.Passage, IsReaderControl=true,
            Directive=new(state.Revision+1,scene.ViewpointId,"direct",cue.Label) { Event=cue }
        };
        return (action,StoryEngine.ApplyResolved(book,state,action));
    }
}
