using System.Text.Json.Serialization;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.BookStudio;

internal static partial class CharacterStudies
{
    private const int ActorLimit = 6;
    private const int PassageLimit = 8;
    private sealed record Focus(Timeline Timeline,int[] Sources,int Priority,int[] Eligible);
    private sealed record Question(int Line,string Text,string[] Topics,string[] People);
    private sealed record Answer(int Line,string Kind,string Topic,string Cue,string? Other = null);
    private sealed record Response([property:JsonConverter(typeof(LiteraryRows<Answer>))] List<Answer?> Rows);
    private sealed record Assessment(List<int> Accepted);
    private sealed record Candidate(int Line,Claim Claim,CharacterFinding Finding,int? DependsOn);

    // When the broad call cannot produce an object at all, prefer the
    // existing, separately checked viewpoint questions for a two-way
    // exchange. A one-way report alone still gets the normal retry.
    private static bool ReciprocalExchange(IReadOnlyDictionary<string,Timeline> active,
        IReadOnlySet<StudioEvidence> citations)
    {
        var available = active.Values.Select(t => Missing(t,[],new([],[]),citations))
            .OfType<Focus>().ToArray();
        if (available.Length != 2) return false;
        bool Across(Focus speaker,Focus listener)
        {
            Moment[] Shared(Focus side,Focus peer) => side.Sources.Select(i => side.Timeline.Moments[i-1])
                .Where(m => m.Others.Any(p => p.Id == peer.Timeline.Actor.Id)).ToArray();
            var own = Shared(speaker,listener);
            var replies = Shared(listener,speaker);
            if (own.Length < 2 || replies.Length == 0) return false;
            var subjects = Topics(speaker.Timeline,own);
            for (int i=0;i<own.Length-1;i++)
            foreach (var topic in subjects[i])
            {
                var last = own.Last(m => m.Observation.Evidence.Quote.Contains(topic,StringComparison.Ordinal));
                if (replies.Any(m => Follows(m,own[i]) && Follows(last,m) &&
                    BookProjectImporter.ContainsPhrase(m.Observation.Evidence.Quote,topic))) return true;
            }
            return false;
        }
        return Across(available[0],available[1]) || Across(available[1],available[0]);
    }

    // Revisit omissions, never a veto. In particular a critic accepting a
    // private study but declining its reader projection is a decision.
    private static Focus? Missing(Timeline timeline,Claim[] proposed,Review review,IReadOnlySet<StudioEvidence> citations)
    {
        var eligible = timeline.Moments.Index().Where(pair =>
            pair.Item.Observed && pair.Item.Observation is { Basis:"source", Importance:>=2, Evidence.Quote.Length:>=8 } observation &&
            citations.Contains(observation.Evidence) && pair.Item.Others.Length <= 12).ToArray();
        if (eligible.Length < 2) return null;
        if (eligible.Length == 2)
        {
            // A brief exchange can give one character just two observations,
            // for instance a report and a later doubt about the same object.
            var pair = eligible.Select(p => p.Item).ToArray();
            if (pair.All(m => m.Others.Length == 0) || Topics(timeline,pair)[0].Length == 0) return null;
        }
        var accepted = review.Accepted.ToHashSet();
        var blocked = proposed.Index().Where(p => p.Item.Actor == timeline.Actor.Id &&
            (p.Item.Perspective != null || p.Item.Basis != "source" || !accepted.Contains(p.Index+1)))
            .Select(p => p.Item.Source).ToHashSet();
        var candidates = eligible.Where(p => !blocked.Contains(p.Index+1))
            .OrderByDescending(p => p.Item.Observation.Importance)
            .ThenByDescending(p => p.Item.Observation.Kind is "belief" or "revelation" or "motive" or "relationship")
            .ToArray();
        var missed=candidates.Take(PassageLimit).ToArray();
        return missed.Length == 0 ? null : new(timeline,missed.Select(p => p.Index+1).Order().ToArray(),
            missed.Sum(p => p.Item.Observation.Importance),candidates.Select(p=>p.Index+1).ToArray());
    }

    private static Focus Prioritize(Focus focus,ILookup<string,NetworkPriority> gaps)
    {
        var needs=gaps[focus.Timeline.Actor.Id].ToArray();
        if (needs.Length==0) return focus;
        int Weight(int index)
        {
            var moment=focus.Timeline.Moments[index-1].Observation;
            if (needs.Any(n=>n.Evidence.ParagraphId==moment.Evidence.ParagraphId)) return 2;
            return needs.Any(n=>n.Chapter==moment.Chapter) ? 1 : 0;
        }
        // Do not reopen a veto to fill a gap. Only rank those passages
        // already cleared for an independent second reading.
        var selected=focus.Eligible.OrderByDescending(Weight).Take(PassageLimit).Order().ToArray();
        return focus with { Sources=selected,Priority=focus.Priority+PassageLimit*3+selected.Sum(Weight) };
    }

    private static async Task RevisitAsync(Dictionary<string,CharacterStudy> studies,List<Focus> gaps,
        StudioModelCalls reader,StudioModelCalls critic,IProgress<StudioProgress>? progress,CancellationToken token)
    {
        var selected = gaps.OrderByDescending(g => g.Priority).ThenBy(g => g.Timeline.Actor.Id,StringComparer.Ordinal)
            .Take(ActorLimit).ToArray();
        int recovered = 0;
        foreach (var (index,focus) in selected.Index())
        {
            token.ThrowIfCancellationRequested();
            progress?.Report(new("Rereading character viewpoints",index,selected.Length,
                "Checking missed passages against one character's evidence."));
            var id = focus.Timeline.Actor.Id;
            try
            {
                var existing = studies.GetValueOrDefault(id) ??
                    new CharacterStudy(PolicyVersion,focus.Timeline.Available,focus.Timeline.Moments.Length,[]);
                var reviewed = await RevisitOneAsync(focus,existing,reader,critic,token);
                if (reviewed == existing) continue;
                recovered += reviewed.Findings.Count(f => f.Perspective != null) -
                    existing.Findings.Count(f => f.Perspective != null);
                studies[id] = reviewed;
            }
            catch (InvalidDataException)
            {
                // Invalid or unavailable optional evidence cannot erase a
                // completed first review. Transport and payment failures propagate.
            }
        }
        if (selected.Length != 0)
            progress?.Report(new("Character viewpoints reread",selected.Length,selected.Length,
                $"{recovered} further observations approved from {selected.Sum(f => f.Sources.Length)} passages."));
    }

    private static string[][] Topics(Timeline timeline,Moment[] moments) =>
        SourceRecurrences.Topics(moments.Select(m => m.Observation.Evidence.Quote).ToArray(),
            moments.SelectMany(m => m.Others.Select(p => p.Name)).Append(timeline.Actor.Name).Concat(timeline.Actor.Aliases));

    private static async Task<CharacterStudy> RevisitOneAsync(Focus focus,CharacterStudy study,
        StudioModelCalls reader,StudioModelCalls critic,CancellationToken token)
    {
        var timeline = focus.Timeline;
        var viewpoint = timeline.Actor.Name;
        var direct = timeline.Moments.Where(m => m.Observed && m.Observation.Basis == "source").ToArray();
        var phrases = Topics(timeline,direct);
        var questions = focus.Sources.Select((source,i) =>
        {
            var m = timeline.Moments[source-1];
            return new Question(i+1,m.Observation.Evidence.Quote,phrases[Array.IndexOf(direct,m)],
                m.Others.Select(p => p.Name).ToArray());
        }).ToArray();

        var answers = await reader.ReadAsync<Response>("perspective reread",StoryTask.Reasoning,RereadPrompt,
            new { viewpoint, passages=questions },r => StudioSource.Require(r.Rows is { Count:<=PassageLimit },
                "Return at most one answer per passage."),token,maxTokens:1200,singleAttempt:true,structured:true);
        var candidates = Propose(focus,study,questions,answers);
        if (candidates.Count == 0) return study;

        // Keep the original line numbers even when intervening answers were
        // unusable. Only the exact proposed binding goes to the second reader.
        var findings = candidates.Select(c => new
        {
            c.Line, c.Finding.Evidence.Quote, c.Finding.Perspective!.Kind, c.Finding.Perspective.Topic,
            c.Finding.Perspective.Cue, other=c.Claim.Toward == null ? "" :
                timeline.Moments[c.Claim.Source-1].Others.Single(o => o.Id == c.Claim.Toward).Name,
            earlier=c.Finding.Earlier?.Quote
        }).ToArray();
        var check = await critic.ReadAsync<Assessment>("perspective check",StoryTask.Reasoning,CheckPrompt,
            new { viewpoint,findings },v => StudioSource.Require(v.Accepted is { Count:<=PassageLimit } &&
                v.Accepted.Distinct().Count() == v.Accepted.Count && v.Accepted.All(n => candidates.Any(c => c.Line == n)),
                "Use distinct proposed line numbers."),token,maxTokens:280,singleAttempt:true,structured:true);
        return Merge(timeline,study,candidates,check.Accepted);
    }

    private static List<Candidate> Propose(Focus focus,CharacterStudy study,Question[] questions,Response response)
    {
        var timeline = focus.Timeline;
        var result = new List<Candidate>();
        foreach (var group in response.Rows.OfType<Answer>().GroupBy(r => r.Line).OrderBy(g => g.Key))
        {
            if (group.Key < 1 || group.Key > questions.Length || group.Count() != 1) continue;
            var row = group.First();
            if (Aspect(row.Kind) is not { } aspect) continue;
            var source = focus.Sources[row.Line-1];
            var moment = timeline.Moments[source-1];
            var quote = moment.Observation.Evidence.Quote;
            var peer = moment.Others.Where(o => o.Name == row.Other).ToArray();
            if (PerspectiveEvidence.Directed(row.Kind) ? peer.Length != 1 : !string.IsNullOrEmpty(row.Other)) continue;
            var toward = peer.FirstOrDefault()?.Id;

            // Prefer a whole recurring subject within a longer copied phrase
            // only when there is exactly one. The critic sees that precise choice.
            if (!PerspectiveEvidence.Valid(row.Kind,row.Topic,quote)) continue;
            var subjects = questions[row.Line-1].Topics.Where(t => row.Topic.Contains(t,StringComparison.Ordinal)).ToArray();
            var topic = subjects.Length == 1 ? subjects[0] : row.Topic;
            // Some readers copy the complete sentence into the subject
            // field. Only a verbatim copy and a single recurring subject
            // supply both pieces of evidence for the independent check.
            var cue = row.Cue.Length == 0 && row.Topic == quote && subjects.Length == 1 ? quote : row.Cue;
            var perspective = new CharacterPerspective(row.Kind,topic,cue);
            int? earlier = null;
            int? depends = null;
            if (row.Kind == "retracts")
            {
                var prior = study.Findings.Concat(result.Select(r => r.Finding))
                    .Where(f => f.Chapter < moment.Observation.Chapter && f.Perspective is { } p &&
                        StoryEngine.MatchText(p.Topic) == StoryEngine.MatchText(topic) &&
                        PerspectiveEvidence.Lane(p.Kind) == "conviction")
                    .OrderByDescending(f => f.Chapter).ToArray();
                if (prior.Length == 0 || prior[0].Perspective!.Kind == "retracts" ||
                    prior.Length > 1 && prior[1].Chapter == prior[0].Chapter) continue;
                earlier = Array.FindIndex(timeline.Moments,m => m.Observation.Evidence == prior[0].Evidence)+1;
                depends = result.Find(r => r.Finding == prior[0])?.Line;
            }
            var claim = new Claim(timeline.Actor.Id,source,aspect,"source",quote,toward,earlier) { Perspective=perspective };
            try
            {
                var finding = Resolve(timeline,claim);
                if (finding.Perspective != null) result.Add(new(row.Line,claim,finding,depends));
            }
            catch (InvalidDataException) { /* Another row can still have independent support. */ }
        }
        return result;
    }

    private static CharacterStudy Merge(Timeline timeline,CharacterStudy study,List<Candidate> candidates,List<int> accepted)
    {
        var rows = study.Findings.ToList();
        var applied = new HashSet<int>();
        foreach (var candidate in candidates)
        {
            if (!accepted.Contains(candidate.Line) || candidate.DependsOn is int prior && !applied.Contains(prior)) continue;
            var added = candidate.Finding;
            int slot = rows.FindIndex(f => f.Evidence == added.Evidence && f.Aspect == added.Aspect && f.Toward == added.Toward);
            if (slot >= 0)
            {
                var existing = rows[slot];
                if (existing.Perspective != null || existing.Basis != "source" || existing.Earlier != added.Earlier) continue;
                rows[slot] = existing with { Perspective=added.Perspective };
            }
            else if (rows.Count < FindingLimit) rows.Add(added);
            else continue;
            applied.Add(candidate.Line);
        }
        return applied.Count == 0 ? study : study with
        {
            Version=PerspectiveVersion,
            Findings=rows.OrderBy(r => Array.FindIndex(timeline.Moments,m => m.Observation.Evidence == r.Evidence)).ToArray()
        };
    }

    private const string RereadPrompt = """
        NUMA_PERSPECTIVE_REREAD. You are rereading a novel for one viewpoint. Classify EACH numbered passage in order. Only report an act or thought explicitly attributed to that viewpoint. Never assume a listener agreed with a report.
        Choose the single closest kind:
        knows = direct recognition or established knowledge
        estimates = thinks another person knows
        heard = receives information from another person
        tells = gives information to another person
        withholds = deliberately conceals information from someone
        pretends = deliberately acts falsely before someone
        believes = a conviction of their own
        suspects = doubt or suspicion
        intends = decides on or plans an action
        retracts = withdraws a prior position
        none = ambiguous or no explicit support.
        Use a short exact topic, preferably an exact phrase from topics. Copy the relevant verb into cue. Copy the other person's name when directed, otherwise leave it empty. Never paraphrase. Output JSON only, one row per line in order.
        Provide ALL line numbers in a single array, including none for an unclear line. If you have five lines, return five rows. Use exact words from each text, ideally just one word for cue.
        For example, for three lines the output might be:
        {"rows":[{"line":1,"kind":"knows","topic":"the mural","cue":"recognized","other":""},{"line":2,"kind":"estimates","topic":"the mural","cue":"thought","other":"Jo"},{"line":3,"kind":"none","topic":"","cue":"","other":""}]}
        """;

    private const string CheckPrompt = """
        NUMA_PERSPECTIVE_CHECK. Independently read the quote for each numbered finding.
        Return {"accepted":[]} listing only the original line numbers you approve.
        Verify that the exact cue and topic show this viewpoint person's stated thought or act.
        Verify the other person's identity and direction. An estimate is what the viewpoint thinks
        someone else knows. Hearing a statement is distinct from believing it. A private intent
        is distinct from acting. Require deliberate concealment or pretense and explicit evidence
        of withdrawal of the earlier position for retracts. Reject a wrong actor, a reversed
        exchange, mere presence or an inference about hidden motives. Omit doubtful readings.
        """;
}
