using System.Globalization;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Numa.Core;

// A proposed action describes the subject of an agreement. It cannot grant an
// ability, move a prop, change an account or establish that a claim is true.
public sealed record Agreement(int Origin,string Debtor,string Creditor,string Terms,int? Deadline,string Status)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ResultFact { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? MessageId { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DelegatedBy { get; init; }
    public string? Proposer { get; init; }
    public int? Replaces { get; init; }
    public string[] Audience { get; init; }=[];
    public int Created { get; init; }
}

public static partial class Negotiations
{
    internal static bool Open(Agreement p)=>p.Status is "offered" or "countered" or "accepted" or "claimed" or "disputed";

    private static IEnumerable<Agreement> Latest(Reading state,string? viewer=null)
    {
        HashSet<int>? seen=null;
        for(int i=state.SocialHistory.Count-1;i>=0;i--)
        {
            if(state.SocialHistory[i].Revision > state.Revision || state.SocialHistory[i].Minute > state.Minute ||
                state.SocialHistory[i].Promise is not { } promise ||
                viewer!=null && !promise.Audience.Contains(viewer))continue;
            if((seen??=[]).Add(promise.Origin))yield return promise;
        }
    }

    public static IReadOnlyList<Agreement> Known(Reading state,string viewer)=>
        Latest(state,viewer).Where(p=>p.Debtor==viewer || p.Creditor==viewer)
            .Select(p=>p with {Audience=[],Status=KnownStatus(state,viewer,p)}).ToArray();

    internal static Agreement? ReplyAgreement(Reading state, SocialChange cause, string status) =>
        Latest(state).FirstOrDefault(p => p.Created == cause.Revision && p.Status == status &&
            p.Proposer == cause.SubjectId && p.Debtor == cause.SubjectId && p.Creditor == cause.ActorId &&
            Actionable(state,p));

    // A replacement may be answered only while its original obligation is in force.
    internal static bool Actionable(Reading state, Agreement offer) =>
        offer.Audience.Contains(offer.Debtor) && offer.Audience.Contains(offer.Creditor) &&
        !(offer.Deadline < state.Minute) && (offer.Replaces is not int prior ||
            Latest(state).Any(p => p.Origin == prior && p.Debtor == offer.Debtor && p.Creditor == offer.Creditor &&
                p.Status is "accepted" or "claimed" or "disputed" && !(p.Deadline < state.Minute)));

    internal static bool CurrentReply(Reading state, Agreement expected) =>
        Actionable(state,expected) && Latest(state).FirstOrDefault(p => p.Origin == expected.Origin) == expected;

    private static string KnownStatus(Reading state,string viewer,Agreement duty) =>
        duty.MessageId == null ? duty.Status : ReadingReview.PublicStatus(state,viewer,duty);

    public static IReadOnlyList<string> Visible(BookEdition book,Scene scene,Reading state)
    {
        if(scene.Id!=state.SceneId || !ReaderIntentions.Available(scene,state))return [];
        var viewer=scene.ViewpointId;
        var lines=new List<string>();
        var recent=Known(state,viewer).Where(p=>ReadingReview.VisibleTerms(book,scene,state,p))
            .Select(p=>p with { Status=ReadingReview.PublicStatus(state,viewer,p) }).ToArray();
        foreach(var p in recent.Where(Open).Concat(recent.Where(p=>!Open(p)).Take(3)))
        {
            var other=viewer==p.Debtor?p.Creditor:p.Debtor;
            var name=ReadingReview.Person(book,scene,state,other);
            var role=viewer==p.Debtor ? "My undertaking" : "Their undertaking";
            var when=p.Deadline is int due ? $" · due minute {due}" : "";
            var status=Open(p) && p.Deadline<state.Minute ? "past deadline, unverified" : p.Status;
            string label=$"{role}{(name==null?"":" · "+name)} · {p.Terms} · {status}{when}";
            if(PassageSafety.Allows(book,scene,state,label))lines.Add(label);
            if(lines.Count==8) break;
        }
        return lines;
    }

    public static int? NextDeadline(Scene scene,Reading state)=>NextDeadline(null,scene,state);

    internal static int? NextDeadline(BookEdition? book,Scene scene,Reading state)=>
        scene.Id==state.SceneId && ReaderIntentions.Available(scene,state)
        ? Latest(state,scene.ViewpointId).Where(p=>Open(p) && p.Deadline>state.Minute &&
            ReadingReview.VisibleTerms(book,scene,state,p)).Min(p=>p.Deadline)
        : null;

    // Both editions must explicitly transfer these participants. Agreement
    // references from an earlier volume use a disjoint, negative key range.
    public static Reading Carry(Reading prior,Reading opening,IReadOnlySet<string> actors)
    {
        var kept=Latest(prior).Where(p=>Open(p) && actors.Contains(p.Debtor) && actors.Contains(p.Creditor) &&
            p.Audience.Contains(p.Debtor) && p.Audience.Contains(p.Creditor) &&
            (p.Deadline==null || p.Deadline>=prior.Minute)).Take(32).ToList();
        var keys=kept.Select((p,i)=>(p.Origin,id:-i-1)).ToDictionary(x=>x.Origin,x=>x.id);
        foreach(var promise in kept.AsEnumerable().Reverse())
        {
            if(promise.Replaces is int old && !keys.ContainsKey(old))continue;
            var deadline=promise.Deadline is int due
                ? (int?)Math.Min(int.MaxValue,(long)opening.Minute+due-prior.Minute) : null;
            opening=Record(opening,opening.SceneId,promise with {Origin=keys[promise.Origin],Created=0,Deadline=deadline,
                MessageId=null,ResultFact=null,DelegatedBy=null,
                Audience=[promise.Debtor,promise.Creditor],
                Replaces=promise.Replaces is int replaced ? keys[replaced] : null});
        }
        return opening;
    }

    [GeneratedRegex(@"^(?:(?<offer>i (?:promise|agree|undertake|offer) to|i will|i['’]ll|je (?:promets|propose|m['’]engage) de|je m['’]engage à|je vais)|(?<counter>only if you|i counter with|my counteroffer is|i propose instead|seulement si tu|seulement si vous|je propose plutôt))\s+(?<terms>.+)$",RegexOptions.CultureInvariant|RegexOptions.IgnoreCase|RegexOptions.NonBacktracking)]
    private static partial Regex Pledge();

    [GeneratedRegex(@"^(?<body>.+?)\s+(?:(?:by minute|avant la minute|à la minute)\s+(?<by>\d{1,9})|(?:within|in|dans|d['’]ici)\s+(?<delay>\d{1,6})\s+(?<unit>minutes?|hours?|heures?|days?|jours?)|(?<day>tomorrow|demain))$",RegexOptions.CultureInvariant|RegexOptions.IgnoreCase|RegexOptions.NonBacktracking)]
    private static partial Regex Timing();

    [GeneratedRegex(@"\b(?:not|never|might|could|maybe|if|unless|probably|perhaps|or|and then|try|hope|possibly|wish|ne|pas|jamais|peut-être|si|sauf|ou|puis|probablement|essayer|tenter)\b",RegexOptions.CultureInvariant|RegexOptions.IgnoreCase)]
    private static partial Regex Uncertain();

    [GeneratedRegex(@"^(?<body>.+?)\s+(?:by minute\s+(?<by>[0-9]{1,9})|(?:within|in)\s+(?<delay>[0-9]{1,6}|[a-z]+(?:[ -][a-z]+){0,4})\s+(?<unit>minutes?|hours?|days?)|by (?:the )?end of (?<end>today|tomorrow)|(?<day>tomorrow))$",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.NonBacktracking)]
    private static partial Regex EnglishTiming();

    // Test the task after removing one recognized deadline. A second time
    // phrase, an unsupported deadline or a conditional must not become a job.
    [GeneratedRegex(@"\b(?:and|but|provided|when|assuming|depending|won['’]t|can['’]t|cannot|would|instead of|as long as|by|within|today|tonight|tomorrow|in\s+[-+]?[0-9]+|in\s+(?:[a-z-]+\s+){0,4}(?:minutes?|hours?|days?|weeks?|months?))\b",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.NonBacktracking)]
    private static partial Regex AmbiguousTask();

    private static int Delay(string value)
    {
        var count = value.ToLowerInvariant();
        if (count is "a" or "an") return 1;
        return StatementMeaning.Numbers(count.Split(' ', '-')).ToArray() is [var number] &&
            int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out int result) ? result : 0;
    }

    private static (string Terms,int? Due)? ParseTerms(int day, int minute, string text, bool english)
    {
        if(text.Length is <2 or >200 || text.Any(char.IsControl) ||
            text.IndexOfAny(['"','“','”','«','»',';','!','?',':'])>=0 || Uncertain().IsMatch(text))return null;
        var time = (english ? EnglishTiming() : Timing()).Match(text);
        var terms = time.Success ? time.Groups["body"].Value.Trim() : text;
        if (terms.Length < 2 || !terms.Any(char.IsLetter) || english && AmbiguousTask().IsMatch(terms)) return null;
        if (!time.Success) return (terms, null);
        var unit=time.Groups["unit"].Value.ToLowerInvariant();
        int scale=unit is "hour" or "hours" or "heure" or "heures" ? 60 :
            unit is "day" or "days" or "jour" or "jours" ? day : 1;
        long due;
        if (english && time.Groups["end"].Success)
        {
            // A deadline is inclusive. The last minute belongs to the named day.
            if (day <= 0) return null;
            long days = time.Groups["end"].Value.Equals("today", StringComparison.OrdinalIgnoreCase) ? 1 : 2;
            due = (minute / day + days) * day - 1;
        }
        else if(time.Groups["day"].Success) due=(long)minute+day;
        else if(int.TryParse(time.Groups["by"].Value,NumberStyles.None,CultureInfo.InvariantCulture,out int absolute))due=absolute;
        else due = minute + (long)Delay(time.Groups["delay"].Value) * scale;
        if(due<=minute || due>int.MaxValue || due-minute>525600)return null;
        return (terms,(int)due);
    }

    private static (string Terms, int? Due, bool Counter)? ParsePledge(string text, StoryCalendar? calendar, int minute)
    {
        if (text.Length > 255) return null;
        var line = text.Trim();
        bool english = line.StartsWith("I", StringComparison.OrdinalIgnoreCase) ||
            line.StartsWith("only if you ", StringComparison.OrdinalIgnoreCase) ||
            line.StartsWith("my counteroffer is ", StringComparison.OrdinalIgnoreCase);
        if (english)
        {
            if (line[^1] is '.' or '!' or ',') line = line[..^1].TrimEnd();
            if (line.IndexOfAny(['.', ',', '…', '—']) >= 0) return null;
        }
        else line = line.TrimEnd('.', '!').TrimEnd();
        var match = Pledge().Match(line);
        if (!match.Success || ParseTerms(calendar?.MinutesPerDay ?? 1440, minute, match.Groups["terms"].Value, english) is not { } parsed ||
            line.StartsWith("je vais ", StringComparison.OrdinalIgnoreCase) && !parsed.Terms.Split(' ')[0].EndsWith('r')) return null;
        return (parsed.Terms, parsed.Due, match.Groups["counter"].Success);
    }

    // Studio checks the shape of the offer. Play resolves it against the current minute.
    internal static bool IsReplyOffer(string text, StoryCalendar? calendar) =>
        text.TrimStart().StartsWith("I", StringComparison.OrdinalIgnoreCase) &&
        ParsePledge(text, calendar, 0) is { Counter: false };

    internal static bool CompletionClaim(string normalized) =>
        normalized is "i kept my promise" or "i have kept my promise" or "j ai tenu ma promesse";

    internal static bool CounterMatches(BookEdition book, int minute, string words, Agreement counter) =>
        ParsePledge(words, book.Calendar, minute) is { Counter: true } parsed &&
        parsed.Terms == counter.Terms && parsed.Due == counter.Deadline;

    private static Reading Record(Reading state,string sceneId,Agreement promise)
    {
        var receipt=new SocialChange(state.Revision,sceneId,"agreement-"+promise.Origin.ToString(CultureInfo.InvariantCulture),
            promise.Debtor,promise.Creditor,"agreement"){Minute=state.Minute,Promise=promise,Response=promise.Status};
        return state with {SocialHistory=[..state.SocialHistory,receipt]};
    }

    // A live respondent may answer only an offer made to them on this turn.
    // No earlier, third-party or undisclosed terms belong in the prompt.
    public static Agreement? OfferedNow(Scene scene,Reading state,string respondent)
    {
        var current=state.SocialHistory.TakeLast(32).LastOrDefault(s=>s.Revision==state.Revision &&
            s.SceneId==scene.Id && s.Promise?.Audience.Contains(respondent)==true &&
            s.Promise.Audience.Contains(scene.ViewpointId))?.Promise;
        return current is {Status:"offered" or "countered"} && current.Proposer==scene.ViewpointId &&
            current.Creditor==respondent && current.Debtor==scene.ViewpointId &&
            state.CharacterMemories.Any(m=>m.CharacterId==respondent && m.Kind=="heard-from" &&
                m.SubjectId==scene.ViewpointId && m.Revision==state.Revision && m.Item.Contains(current.Terms,StringComparison.Ordinal))
            ? current with {Audience=[]} : null;
    }

    public static Agreement? ReviewReply(BookEdition book,Scene scene,Reading state,string speaker,string line)
    {
        if(OfferedNow(scene,state,speaker) is not { } prior || !CharacterDialogue.CanConvey(scene,speaker,scene.ViewpointId))
            return null;
        var checkedState=Hear(book,scene,state,speaker,scene.ViewpointId,line);
        var updated=checkedState.SocialHistory.LastOrDefault()?.Promise;
        return updated!=null && updated.Origin==prior.Origin && updated.Terms==prior.Terms &&
            (updated.Status is "accepted" or "declined" ||
                updated.Status=="countered" && updated.Proposer==speaker && updated.Deadline!=null &&
                updated.Deadline!=prior.Deadline) ? updated with {Audience=[]} : null;
    }

    private static Reading React(Reading state,string sceneId,Agreement promise,int delta,bool dispute=false)
    {
        var prior=SocialDynamics.Attitude(state,promise.Creditor,promise.Debtor);
        var receipt=new SocialChange(state.Revision,sceneId,"agreement-"+promise.Origin.ToString(CultureInfo.InvariantCulture),
            promise.Creditor,promise.Debtor,"reaction")
        {
            Minute=state.Minute,Response=promise.Status,
            Attitude=SocialDynamics.Adjust(prior,trust:delta,suspicion:dispute?1:0)
        };
        return state with {SocialHistory=[..state.SocialHistory,receipt]};
    }

    // Only the strictly addressed listener and speaker can negotiate. A
    // bystander may retain an overheard line, not a contractual relationship.
    internal static Reading Hear(BookEdition book,Scene scene,Reading state,string speaker,string listener,string words)
    {
        if(state.Branch!=null || ReadingWorld.Position(state)>=0 || scene.Interventions.Count!=0 ||
            speaker==listener || words.Length>255 || !CharacterDialogue.CanConvey(scene,speaker,listener))return state;
        var pair=Latest(state).Where(p=>p.Audience.Contains(speaker) && p.Audience.Contains(listener) &&
            ((p.Debtor==speaker && p.Creditor==listener) || (p.Debtor==listener && p.Creditor==speaker)));
        var pending=pair.FirstOrDefault(p=>p.Status is "offered" or "countered");
        if(pending!=null && !Actionable(state,pending))return state;
        var active=pair.FirstOrDefault(p=>p.Status is "accepted" or "claimed" or "disputed");
        var line=words.Trim().TrimEnd('.','!').TrimEnd();
        if(line.EndsWith('?'))return state;
        var key=StoryEngine.NormalizeWords(line);
        bool accept=key is "i accept" or "agreed" or "i agree" or "i accept your offer" or "we have a deal" or
            "j accepte" or "d accord" or "marché conclu";
        bool refuse=key is "i refuse" or "i decline" or "no deal" or "i decline your offer" or "je refuse" or "pas d accord";
        if(pending!=null && (accept || refuse) && pending.Proposer==listener)
        {
            if(accept && pending.Replaces is int prior)
            {
                if(active?.Origin!=prior)return state;
                state=Record(state,scene.Id,active with {Status="superseded"});
            }
            return Record(state,scene.Id,pending with {Status=accept?"accepted":"declined",Replaces=null});
        }
        if(pending?.Proposer==speaker && key is "i withdraw my offer" or "je retire mon offre")
            return Record(state,scene.Id,pending with {Status="withdrawn"});
        if(key is "i release you" or "i release you from the promise" or "je te libère de ta promesse")
        {
            var duty=Latest(state,speaker).FirstOrDefault(p=>p.Creditor==speaker && p.Debtor==listener &&
                p.Audience.Contains(listener) && p.Status is "accepted" or "claimed" or "disputed");
            if (duty==null || CharacterReality.Identity(state,listener,speaker) is { State:not "recognized" } ||
                CharacterReality.Identity(state,speaker,listener) is { State:not "recognized" }) return state;
            state=ReleaseRole(state,scene.Id,speaker,duty.Origin);
            return Cooperation.Withdraw(state,scene.Id,speaker,duty.Origin);
        }
        if(book.FormatVersion>=20 && active?.Debtor==speaker && active.Status=="accepted")
        {
            string? why=key switch
            {
                "i forgot" or "i forgot my promise" or "j ai oublié" => "forgotten",
                "i refuse" or "i refuse to do it" or "je refuse" => "refused",
                _ => null
            };
            if(why!=null) return Judge(state,scene.Id,active,why,true);
        }
        if(active!=null && active.Debtor==speaker && key is "i broke my promise" or "i cannot keep my promise" or "je ne peux pas tenir ma promesse")
        {
            var broken=active with {Status="broken"};
            return React(Record(state,scene.Id,broken),scene.Id,broken,-1);
        }
        if(CompletionClaim(key))
        {
            if(active is {Status:"accepted"} && active.Debtor==speaker)
                return Record(state,scene.Id,active with {Status="claimed"});
            // A claim contradicted by the speaker's own admission and heard
            // by the same listener can be disputed. Silence is never proof.
            var broken=pair.FirstOrDefault();
            if(book.FormatVersion>=20 && broken?.Debtor==speaker &&
                broken.Status is "forgotten" or "refused" or "prevented")
                return Judge(state,scene.Id,broken,"false-claim",true);
            if(broken is {Status:"broken"} && broken.Debtor==speaker)
            {
                var disputed=broken with {Status="contradicted"};
                return React(Record(state,scene.Id,disputed),scene.Id,disputed,-1,true);
            }
            return state;
        }
        if(active is {Status:"claimed"} && active.Creditor==speaker && key is "i dispute that" or "je le conteste")
            return Record(state,scene.Id,active with {Status="disputed"});
        if (ParsePledge(words, book.Calendar, state.Minute) is not { } parsed) return state;
        var counter = parsed.Counter;
        if(counter && (pending==null && active==null || pending?.Proposer==speaker))return state;
        if(!counter && pending!=null)return state;
        if(!counter && active!=null && active.Debtor!=speaker)return state;
        if(pending==null && Latest(state).Count(Open)>=32)return state;
        var debtor=counter?(pending??active)!.Debtor:speaker;
        var creditor=debtor==listener?speaker:listener;
        var term=parsed.Terms;
        if(!PassageSafety.Allows(book,scene,state,term))return state;
        // Distinct conversations can occur at different minutes within one
        // wait. Receipt position stays unique even when the revision matches.
        int origin=pending?.Origin ?? checked(state.SocialHistory.Count+1);
        return Record(state,scene.Id,new(origin,debtor,creditor,term,parsed.Due,counter?"countered":"offered")
            {Created=pending?.Created??state.Revision,Proposer=speaker,Replaces=active?.Origin,Audience=[debtor,creditor],
                ResultFact=book.FormatVersion>=20 ? ResultFor(book,scene,debtor,term) : null});
    }

    // The sender incurs an undertaking at transmission. On understanding,
    // the recipient learns just the original terms, never private progress.
    internal static Reading MessagePromise(Reading state,Scene scene,MessageRecord message,bool learned)
    {
        var duty=message.Commitment!;
        if (!learned)
        {
            int due=(int)Math.Min(int.MaxValue,(long)state.Minute+duty.WithinMinutes);
            return Record(state,scene.Id,new(state.SocialHistory.Count+1,message.Sender,message.Recipient,
                duty.Terms,due,"accepted") { Created=state.Revision, ResultFact=duty.ResultFact,
                    MessageId=message.Id, Audience=[message.Sender], Proposer=message.Sender });
        }
        var initial=state.SocialHistory.FirstOrDefault(c=>c.Promise?.MessageId==message.Id)?.Promise;
        if (initial == null) return state;
        var current=Latest(state).First(p=>p.Origin==initial.Origin);
        var shared=initial with { Audience=[message.Sender,message.Recipient] };
        if (current.Status=="accepted") return Record(state,scene.Id,shared);
        var known=shared with { Audience=[message.Recipient],
            Status=initial.Deadline<state.Minute ? "unverified" : "accepted" };
        return Record(Record(state,scene.Id,known),scene.Id,current);
    }

    internal static Reading Advance(BookEdition book,Scene origin,Reading state)
    {
        if(state.SocialHistory.Count==0 || state.Turns.Count==0)return state;
        var turn=state.Turns[^1];
        var current=Latest(state).Where(Open).ToArray();
        foreach(var promise in current)
        {
            bool bound=promise.Status is "accepted" or "claimed" or "disputed";
            bool timely=promise.Deadline==null || state.Minute<=promise.Deadline;
            bool debtor=promise.Debtor==origin.ViewpointId;
            bool witnessed=debtor && promise.Audience.Contains(promise.Creditor) &&
                origin.People.Any(p=>p.Id==promise.Creditor && WorldRules.Watches(origin,p));
            // Speaking a prepared reply is not performance of a job, even
            // when the action label happens to match the terms of a promise.
            if (book.FormatVersion >= ReplyConsequences.Format && origin.ReplyReturn != null ||
                book.FormatVersion >= ReplyHistory.SpokenFormat &&
                turn.ActionId.StartsWith(ReplyHistory.Prefix, StringComparison.Ordinal)) continue;
            if(bound && book.FormatVersion>=20 && promise.Created<state.Revision && timely && debtor)
            {
                if(ResolvedDuty(book,origin,state,promise,turn,witnessed) is { } recorded)
                {
                    state=recorded;
                    continue;
                }
                if(promise.ResultFact!=null) continue;
            }
            if(bound && timely && debtor && promise.Created<state.Revision && !ActionTiming.WasInterrupted(turn) &&
                turn.ActionId is not ("reader:instruction" or "reader-detour" or "speak-to-character") &&
                turn.Attempt?.Result is not ("failure" or "partial") && StoryEngine.MatchText(promise.Terms)==StoryEngine.MatchText(turn.Label))
            {
                var fulfilled=promise with {Status="fulfilled",Audience=witnessed?promise.Audience:[promise.Debtor]};
                state=Record(state,origin.Id,fulfilled);
                if(witnessed)state=React(state,origin.Id,fulfilled,1);
            }
        }
        return Expire(state,origin.Id,state.Minute,origin);
    }

    internal static Agreement? Duty(Reading state,string debtor,Fulfilment duty,int minute)=>
        Latest(state).FirstOrDefault(p=>p.Debtor==debtor && p.Creditor==duty.Creditor &&
            p.Status is "accepted" or "claimed" or "disputed" && !(p.Deadline<minute) &&
            StoryEngine.MatchText(p.Terms)==StoryEngine.MatchText(duty.Action));

    internal static Reading CompleteEvent(Reading state,Scene site,Agreement promise,int minute)
    {
        var fulfilled=promise with {Status="fulfilled"};
        var current=state.Minute;
        var recorded=Record(state with {Minute=minute},site.Id,fulfilled);
        return React(recorded,site.Id,fulfilled,1) with {Minute=current};
    }

    internal static Reading Expire(Reading state,string sceneId,int minute,Scene? observed=null)
    {
        if(state.SocialHistory.Count==0)return state;
        var entries=Latest(state).Where(Open).ToArray();
        foreach(var p in entries)
        {
            bool oldEnded=p.Replaces is int old && !entries.Any(a=>a.Origin==old &&
                a.Status is "accepted" or "claimed" or "disputed" && !(a.Deadline<minute));
            if(!oldEnded && !(p.Deadline<minute))continue;
            var status=p.Status is "offered" or "countered" ? "expired" : "overdue";
            var expired=p with {Status=status};
            state=Record(state,sceneId,expired);
            // Only a creditor who stayed with the debtor through the missed
            // deadline has direct evidence. Absence or a rumour is insufficient.
            if(status=="overdue" && observed!=null && observed.Id==state.SceneId &&
                observed.ViewpointId==p.Debtor && p.Deadline is int due &&
                (state.Turns.Count<=1 || state.Turns[^2].Minute<=due) &&
                p.Audience.Contains(p.Creditor) &&
                CharacterReality.ActorPresent(observed,state,p.Creditor) &&
                !CharacterReality.Masked(observed,state,p.Creditor) &&
                observed.People.Any(person=>person.Id==p.Creditor && WorldRules.Watches(observed,person)))
                state=React(state,sceneId,expired,-1);
        }
        return state;
    }
}
