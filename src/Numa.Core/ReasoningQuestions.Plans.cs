namespace Numa.Core;

public static partial class ReasoningQuestions
{
    private sealed partial class Review
    {
        private Answer? ConversationAnswer(string text)
        {
            Func<ReviewedQuestion,bool>? match = text switch
            {
                "what questions do i need to answer" or "who is waiting for my answer" or "who s waiting for my answer" or
                    "what questions did i leave unanswered" => q => q.Incoming,
                "what questions are still open" or "which questions are unanswered" or "what questions are unanswered" or
                    "what am i waiting for an answer to" => q => !q.Incoming && q.Open,
                "which answers were incomplete" or "what got a partial answer" or
                    "which questions were partly answered" => q => !q.Incoming && q.Status == "partial",
                "who deferred a reply" or "which questions were deferred" => q => !q.Incoming && q.Status == "deferred",
                "which questions were answered" or "what questions have been answered" => q => !q.Incoming && q.Status == "answered",
                _ => null
            };
            if (match == null) return null;
            return new(Join(SocialDynamics.ReviewQuestions(book,scene,state).Where(match)
                .OrderByDescending(q => q.Revision).Select(q => q.Text),"I don't recall a matching question."));
        }

        private Answer? MailAnswer(string text)
        {
            if (text is "do i have any unread messages" or "how many unread messages do i have" or "any unread mail" or
                "is there any unread mail" or "what mail is unread")
            {
                var count = Correspondence.Unread(state,Actor);
                return new(count == 1 ? "I have one unread message." : count == 0 ? "I have no unread messages." :
                    $"I have {count} unread messages.");
            }
            var followUp = text switch
            {
                "which replies am i waiting for" or "when are replies due" or "when is my next reply due" =>
                    MailFollowUpKind.AwaitingReply,
                "what replies have i received" or "who wrote back" or "what replies did i get" => MailFollowUpKind.Reply,
                "were my messages understood" or "did they understand my messages" => MailFollowUpKind.Understanding,
                "which messages were corrected" or "what mail has been corrected" => MailFollowUpKind.Corrected,
                "which messages have expired" or "what mail has expired" => MailFollowUpKind.Expired,
                "which messages are confidential" or "what did i send in confidence" or "what was sent in confidence" =>
                    MailFollowUpKind.Confidential,
                _ => (MailFollowUpKind?)null
            };
            if (followUp.HasValue)
            {
                var matching = Correspondence.Review(book,scene,state)
                    .Where(m => m.FollowUps.Any(f => f.Kind == followUp) &&
                        (text != "what did i send in confidence" || m.Direction == "Sent"));
                if (text == "when is my next reply due")
                    return new(Join(matching.Where(m => m.ReplyDeadline >= state.Minute)
                        .OrderBy(m => m.ReplyDeadline).Take(1).Select(m => m.Summary),
                        "I have no upcoming reply with a known deadline."));
                if (followUp == MailFollowUpKind.AwaitingReply)
                    matching = matching.OrderBy(m => m.ReplyDeadline);
                return new(Join(matching.Select(m => m.Summary),followUp switch
                {
                    MailFollowUpKind.AwaitingReply => "I have no outstanding reply with a known deadline.",
                    MailFollowUpKind.Reply => "I have no replies I can connect to a message I sent.",
                    MailFollowUpKind.Understanding => "I can't verify how my messages were understood.",
                    MailFollowUpKind.Corrected => "I know of no corrections to these messages.",
                    MailFollowUpKind.Expired => "I know of no expired messages.",
                    _ => "I have no record of a request for confidentiality."
                }));
            }
            var filter = text switch
            {
                "what drafts do i have" or "what have i drafted" or "what messages have i not sent" => "Draft",
                "what did i send" or "what have i sent" or "show me my sent messages" => "Sent",
                "what messages have i received" or "what messages have i read" or "show me my received messages" => "Received",
                "which replies are overdue" or "who hasn t replied" or "which messages went unanswered" => "Unanswered",
                _ => null
            };
            if (filter == null) return null;
            var messages = Correspondence.Review(book,scene,state).Where(m => filter == "Unanswered" ?
                m is { Direction:"Sent", Status:"unanswered" } : m.Direction == filter);
            return new(Join(messages.Select(m => m.Summary), filter switch
            {
                "Draft" => "I have no unsent drafts.",
                "Unanswered" => "No reply deadline has passed without an answer I know of.",
                "Received" => "I have no received messages I can recall understanding.",
                _ => "I have no sent messages I can recall."
            }));
        }

        private Answer? CommitmentAnswer(string text)
        {
            bool? mine = text switch
            {
                "which offers need my answer" or "which offers should i answer" or "what offers need my answer" or
                    "which offers are waiting for my answer" or "which counteroffers need my answer" => true,
                "who still needs to answer my offer" or "which offers have i made" or
                    "who needs to answer my offer" or "which offers are waiting for their answer" => false,
                _ => null
            };
            if (mine is bool myAnswer)
                return new(Join(ReadingReview.Commitments(book,scene,state)
                    .Where(c => c.MyAnswer == myAnswer && (text != "which counteroffers need my answer" ||
                        c.Counteroffer)).Select(c => c.Text),
                    myAnswer ? "No offer needs my answer." : "None of my offers is waiting for an answer."));
            var kind = text switch
            {
                "what did i promise" or "what do i still owe" or "what have i committed to" or
                    "what have i promised" or "who do i owe" => CommitmentKind.Mine,
                "who owes me" or "who promised me something" or "what have i been promised" or
                    "what did others promise me" => CommitmentKind.Theirs,
                "what offers are pending" or "which offers are still open" or "what needs agreement" or
                    "which offers are waiting for an answer" or "which offers need an answer" => CommitmentKind.Offer,
                "what is overdue" or "what s overdue" or "which deadlines have passed" => CommitmentKind.Overdue,
                "what needs confirmation" or "which promises are disputed" or "what is still unconfirmed" => CommitmentKind.Unconfirmed,
                _ => (CommitmentKind?)null
            };
            if (kind == null) return null;
            var matches = ReadingReview.Commitments(book,scene,state)
                .Where(c => text == "which promises are disputed" ? c.Disputed :
                    c.Kind == kind || kind == CommitmentKind.Overdue && c.PastDue);
            var hint = kind == CommitmentKind.Mine ? Prompt("commitment")?.Answer : null;
            return new(Join(matches.Select(c => c.Text),hint ?? "I have no matching commitment I can verify."));
        }

        private IEnumerable<(int? Deadline,string Task,string Text)> Obligations()
        {
            var duties=ReadingReview.Duties(book,scene,state).Select(r=>(r.Deadline,r.Task));
            foreach (var (deadline,task) in duties.Distinct().OrderBy(d => d.Deadline ?? int.MaxValue))
            {
                var when=deadline is int due ? due>=state.Minute
                    ? $" · {due-state.Minute} min left" : " · overdue" : "";
                yield return (deadline,task,task+when);
            }
        }

        private long Interval(System.Text.RegularExpressions.Match match)
        {
            int day=book.Calendar?.MinutesPerDay ?? 1440;
            int amount=match.Groups["amount"].Value switch
            {
                "a" or "an" or "one"=>1,"two"=>2,"three"=>3,"four"=>4,"five"=>5,
                "six"=>6,"seven"=>7,"eight"=>8,"nine"=>9,"ten"=>10,"fifteen"=>15,"twenty"=>20,
                "thirty"=>30,"forty five"=>45,var value=>int.TryParse(value,out int n) ? n : 0
            };
            return match.Groups["day"].Success ? day : amount*(long)(match.Groups["unit"].Value switch
                { "hour"=>60,"day"=>day,_=>1 });
        }

        // Project only reported deadlines, known offer lifetimes and this
        // observer's evidence. Do not run a hidden event to answer a forecast.
        private Answer Forecast(System.Text.RegularExpressions.Match match)
        {
            long delay=Interval(match);
            if (delay is <1 or >525600 || state.Minute+delay>int.MaxValue)
                return new("Choose a shorter positive interval.");
            int then=state.Minute+(int)delay;
            var stop = StoryTime.WaitDuration(book,scene,state,(int)delay);
            var lines=new List<string> { stop < delay
                ? $"The next known stop is in {stop} min. If you continued for the full {delay} min, here is what would change."
                : $"Over the next {delay} min, these are the changes I can anticipate." };
            foreach (var offer in Negotiations.Known(state,scene.ViewpointId)
                .Where(p => p.Status is "offered" or "countered" && p.Deadline >= state.Minute &&
                    ReadingReview.VisibleTerms(book,scene,state,p)).OrderBy(p => p.Deadline).Take(2))
            {
                int deadline=offer.Deadline!.Value;
                var label=offer.Status=="countered" ? "Counteroffer" : "Offer";
                lines.Add($"{label} · {offer.Terms} · " + (deadline<then ? "would have expired." :
                    deadline==then ? "would still be open at its deadline." : $"would have {deadline-then} min left."));
            }
            foreach (var (due,label,_) in Obligations().Where(d => d.Deadline.HasValue).Take(4))
            {
                int deadline=due!.Value;
                lines.Add(deadline<then ? $"{label} would be {then-deadline} min past its deadline." :
                    $"{label} would have {deadline-then} min left.");
            }
            lines.AddRange(OpportunityWindows.Forecast(scene,state,then).Where(Safe).Take(3));
            foreach (var evidence in Findings().Where(e=>e.Expires<=then).Take(2))
                lines.Add("This would need fresh evidence. "+evidence.Detail);
            if (lines.Count==1) lines.Add("No known deadline or change in availability settles what would happen.");
            return new(Join(lines,Unknown));
        }

        private Answer Alternatives(string text)
        {
            if (book.FormatVersion>=23 && text.Length!=0 && (text.Contains("way to ") ||
                text.Contains("alternatives to ") || text.Contains("ways to ")))
            {
                var target=GoalPlanning.Next(book,state,text[(text.IndexOf(" to ",StringComparison.Ordinal)+4)..],available);
                return new(target==null ? "I can’t establish another route to that goal from here." :
                    Join([target.Reason,target.NextStep],Unknown));
            }
            var options=Actions().ToArray();
            var focus=state.Turns.TakeLast(12).Reverse().FirstOrDefault(t=>t.FromSceneId==scene.Id &&
                t.ActionId!=CharacterRecall.ActionId && scene.Actions.Any(a=>a.Id==t.ActionId));
            var words=Terms(text);
            words.ExceptWith(["another","way","other","any","else","alternative","alternatives","achieve",
                "goal","try","overlooking","missing","miss","missed","anything","can","there","possible"]);
            bool specific=words.Count>0;
            if (!specific && focus!=null) words=Terms(focus.Label);
            var matches=options.Where(a=>a.Id!=focus?.ActionId).Select(a=>
                (Action:a,Match:a.Aliases.Append(a.Label).Max(l=>Terms(l).Count(words.Contains))))
                .Where(m=>!specific || m.Match>0).OrderByDescending(m=>m.Match)
                .ThenBy(m=>WorldRules.Duration(scene,m.Action)).Select(m=>m.Action.Label).Distinct().Take(3).ToArray();
            if (matches.Length==0)
            {
                int split=text.IndexOf("way to ",StringComparison.Ordinal);
                if (split>=0 && GoalPlanning.Next(book,state,text[(split+7)..],available) is { } route)
                    return new(Join([route.Reason,route.NextStep],Unknown));
                return new("I can’t establish another route from what is known here.");
            }
            return new("Available next steps\n\n"+string.Join("\n",matches));
        }
    }
}
