using System.Text.Json;
using Numa.BookStudio;
using Numa.Web.Services;

namespace Numa.Checks;

internal static partial class InfluenceStudyChecks
{
    private const string Private = "PRIVATE editorial speculation about a missing passenger.";
    private const string Topic = "glass ferry";
    private const string Goal = "the glass ferry was full";
    private const string Attempt = "Mara told Niko the glass ferry was full, pretending no seats remained.";
    private sealed record Line(string Observer,string Text,string Kind,string Value,string Cue);

    private static readonly Line[] Lines =
    [
        new("Mara",Attempt,"","","pretending"),
        new("Niko","Niko heard Mara say the glass ferry was full.","response","heard","heard Mara say"),
        new("Niko","Niko believed Mara and turned away from the glass ferry.","response","accepted","believed Mara"),
        new("Tavi","Tavi took the last seat on the glass ferry because Niko turned away.","benefit","gained","took the last seat"),
        new("Niko","Niko saw an empty bench and doubted Mara's story about the glass ferry.","response","doubted","doubted Mara's story"),
        new("Niko","Niko trusted Mara less after the glass ferry incident.","trust","fell","trusted Mara less"),
        new("Mara","Mara suspected Niko had seen through her lie about the glass ferry.","awareness","suspects","suspected Niko"),
        new("Mara","Mara changed the subject when Niko asked about the glass ferry again.","adaptation","deflects","changed the subject")
    ];

    private enum Review
    {
        Complete, Heard, Accepted, Unknown, NoAwareness, Refused, Pause, WrongActor,
        UnsupportedIntent, NoReply, InvalidReview, Disagreement, BroadQuote, Joined
    }

    private static (ImportedBook Source,StudioDraft Draft) Crossing(Line[]? example=null)
    {
        var lines = example ?? Lines;
        var actor = lines[0].Observer;
        var recipient = lines[1].Observer;
        var chapters = lines.Select((line,i) => new ImportedChapter(i+1,$"Day {i+1}",
            [new($"p{i+1}",i+1,i+1,line.Text)])).ToArray();
        var source = new ImportedBook("ferry.md",ManuscriptCast.Hash(chapters),chapters.Length,chapters,[]);
        var initial = FullBookCompiler.CreateDraft(source,new("The crossing","Writer","",lines.Select(l => l.Observer).Distinct().ToList()));
        var observations = lines.Select((line,i) => new LiteraryObservation(i+1,new($"p{i+1}",line.Text),
            line.Kind switch { "trust" => "relationship", "awareness" or "response" => "belief", _ => "event" },
            "source","At the crossing.",line.Observer == actor || line.Observer == recipient
                ? [actor,recipient] : [line.Observer,recipient],line.Observer,3)).ToArray();
        var windows = StudioSource.Windows(source).Count();
        var draft = initial with
        {
            Literary = new(1,source.Sha256,windows,windows,lines.Sum(l => (long)l.Text.Length),observations),
            Cast = initial.Cast.Select(c => c with { PrivateProfile=Private }).ToList()
        };

        return (source,draft);
    }

    internal static async Task RunAsync()
    {
        var (source,draft) = Crossing();
        var ids = draft.Cast.ToDictionary(c => c.Name,c => c.Id);
        var observations = draft.Literary!.Observations;
        var root = Directory.CreateTempSubdirectory("numa-influence-");
        try
        {
            async Task<StudioDraft> ReadAsync(Review version,IStoryProvider provider,CancellationToken token=default)
            {
                var result = await CharacterStudies.EnrichAsync(draft,source,provider,Path.Combine(root.FullName,version.ToString()),null,token);
                Check.That(CharacterStudies.Problems(result,source).Count == 0,"rebind the influence study to its source");
                return result;
            }

            var editor = new Editor(Review.Complete);
            var reviewed = await ReadAsync(Review.Complete,editor);
            var influence = reviewed.Literary!.Influence!;
            var episode = influence.Episodes.Single();
            Check.That(editor is { Searches:1, Reviews:1 } && influence is { Version:2, Considered:1, Incomplete:0 } &&
                episode.ActorId == ids["Mara"] && episode.RecipientId == ids["Niko"] &&
                episode.Topic == Topic && episode.IntendedBelief == Goal && episode.Outcome == "doubted" &&
                episode.Attempt.Evidence == observations[0].Evidence && episode.Steps.Count == Lines.Length-1,
                "one directed cover story has a later change in reception");
            foreach (var (index,step) in episode.Steps.Index())
            {
                var expected = Lines[index+1];
                Check.That(step.ActorId == ids[expected.Observer] && step.Kind == expected.Kind && step.Value == expected.Value &&
                    step.Citation.Chapter == index+2 && step.Citation.Evidence == observations[index+1].Evidence &&
                    step.Citation.Cue == expected.Cue,"each response, trust change, gain and reaction belongs to its own observer");
            }
            var replay = await ReadAsync(Review.Complete,StudioModelCalls.CacheOnly);
            Check.That(JsonSerializer.Serialize(replay.Literary!.Influence) == JsonSerializer.Serialize(influence),
                "offline resumption restores the approved evidence and chronology");

            async Task<InfluenceEpisode> PartialAsync(Review mode) =>
                (await ReadAsync(mode,new Editor(mode))).Literary!.Influence!.Episodes.Single();
            Check.That((await PartialAsync(Review.Heard)) is { Outcome:"heard", Steps:[{Value:"heard"}] } &&
                (await PartialAsync(Review.Accepted)) is { Outcome:"accepted" } &&
                (await PartialAsync(Review.Unknown)) is { Outcome:"unknown", Steps.Count:0 },
                "the speaker's goal, receipt and acceptance require different evidence");
            var withoutDiscovery = await PartialAsync(Review.NoAwareness);
            Check.That(withoutDiscovery.Steps.Any(s => s.Kind == "trust") &&
                withoutDiscovery.Steps.All(s => s.Kind is not ("awareness" or "adaptation")),
                "the recipient losing trust cannot tell the speaker that their deception was discovered");
            Check.That((await PartialAsync(Review.BroadQuote)).IntendedBelief == Goal,
                "separate a literal proposition from the following narration about the pretense");
            Check.That((await PartialAsync(Review.Joined)) is { IntendedBelief:Goal, Topic:"no seats remained" },
                "when two phrases are joined, submit only the claim repeated by the recipient and preserve the original topic");
            var disputed = await PartialAsync(Review.Disagreement);
            Check.That(disputed.Outcome == "heard" && disputed.Steps.Count == 5,
                "an opposing verdict or a proof copied from another passage cannot change the listener's beliefs");
            foreach (var mode in new[] { Review.Refused,Review.UnsupportedIntent })
            {
                var refusing = new Editor(mode);
                var rejected = await ReadAsync(mode,refusing);
                var again = await ReadAsync(mode,refusing);
                Check.That(refusing.Searches == 1 && refusing.Reviews == (mode == Review.Refused ? 1 : 0) &&
                    rejected.Literary!.Influence?.Episodes.Count is null or 0 &&
                    again.Literary!.Influence?.Episodes.Count is null or 0 &&
                    rejected.Cast.Single(c => c.Name == "Mara").Study!.Findings.Any(f => f.Perspective?.Kind == "pretends"),
                    "an unsupported or rejected intention is withheld on resume without losing the approved act");
            }
            var wrong = await ReadAsync(Review.WrongActor,new Editor(Review.WrongActor));
            var surviving = wrong.Literary!.Influence!.Episodes.Single();
            Check.That(surviving.Outcome == "doubted" && surviving.Steps.Any(s => s.Kind == "trust") &&
                surviving.Steps.All(s => s.Kind != "adaptation" &&
                    (s.Kind is not ("response" or "trust") || s.ActorId == ids["Niko"])),
                "wrong observers and premature reactions are removed without losing the recipient's supported doubt");

            foreach (var mode in new[] { Review.NoReply, Review.InvalidReview })
            {
                var failing = new Editor(mode);
                var result = await ReadAsync(mode,failing);
                var retried = await ReadAsync(mode,failing);
                Check.That(result.Literary!.Influence is { Incomplete:1, Episodes.Count:0 } &&
                    retried.Literary!.Influence is { Incomplete:1, Episodes.Count:0 } &&
                    failing is { Searches:1, Reviews:1 },
                    "an absent or invalid verdict grants no social evidence and resumption reuses the refusal");
            }

            using var stop = new CancellationTokenSource();
            await Check.ThrowsAsync<OperationCanceledException>(() => ReadAsync(Review.Pause,new Editor(Review.Pause,stop),stop.Token),
                "a cancelled independent review cannot masquerade as approval");
            var resume = new Editor(Review.Complete);
            var continued = await ReadAsync(Review.Pause,resume);
            Check.That(resume is { Searches:0, Reviews:1 } && continued.Literary!.Influence!.Episodes.Single().Outcome == "doubted",
                "only the incomplete review is requested on resume");

            void Reject(InfluenceEpisode changed)
            {
                var altered = reviewed with { Literary = reviewed.Literary! with { Influence=influence with { Episodes=[changed] } } };
                Check.That(CharacterStudies.Problems(altered,source).Count > 0,"a changed claim or recipient requires review");
            }
            Reject(episode with { RecipientId=ids["Tavi"] });
            Reject(episode with { IntendedBelief=Private });
            Reject(episode with { Steps=[..episode.Steps.Reverse()] });
            Reject(episode with { Steps=[episode.Steps[0] with { ActorId=ids["Tavi"] },..episode.Steps.Skip(1)] });
            Reject(episode with { Steps=[episode.Steps[0] with { Citation=episode.Attempt },..episode.Steps.Skip(1)] });

            var directory = Path.Combine(root.FullName,"edition");
            EditionCompiler.Write(directory,"crossing","1.0","The crossing","Writer",reviewed,source,
                [ids["Mara"],ids["Niko"],ids["Tavi"]]);
            var reopened = PerspectiveEvaluation.ReadDraft(File.ReadAllBytes(Path.Combine(directory,"authoring","adaptation.json")),source);
            Check.That(reopened.Literary!.Influence!.Episodes.Single().Steps.SequenceEqual(episode.Steps) &&
                CharacterStudies.Problems(reopened,source).Count == 0,"private authoring retains the approved chain");
            await CheckRolesAsync(root.FullName,source,reviewed,ids);
            await CheckConsequencesAsync(root.FullName,source,draft,reviewed,ids);
            foreach (var file in new[] { "catalog.json","world.json","book.json" })
            {
                var data = File.ReadAllText(Path.Combine(directory,file));
                Check.That(!data.Contains(Private) && !data.Contains("\"intendedBelief\"",StringComparison.OrdinalIgnoreCase) &&
                    !data.Contains("\"episodes\"",StringComparison.OrdinalIgnoreCase),"private social analysis stays out of public packages");
            }
            Console.WriteLine("Passed directed influence, conflicting responses, trust, benefits, awareness, resume and privacy.");
        }
        finally { root.Delete(true); }
    }

    private sealed class Editor(Review mode,CancellationTokenSource? stop=null,Line[]? lines=null) : IStoryProvider
    {
        public bool Enabled => true;
        internal int Searches,Reviews;

        public Task<JsonElement?> AskAsync(StoryTask task,string prompt,object input,int maxTokens,CancellationToken token=default)
        {
            var data = JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
            if (prompt.Contains("NUMA_CHARACTER_STUDIES"))
            {
                var actor = data.EnumerateArray().SingleOrDefault(p => p.GetProperty("name").GetString() == "Mara");
                if (actor.ValueKind == JsonValueKind.Undefined) return Reply(new { findings=Array.Empty<object>() });
                var first = actor.GetProperty("moments").EnumerateArray().Single(m => m.GetProperty("quote").GetString() == Attempt);
                var other = first.GetProperty("others").EnumerateArray().Single(p => p.GetProperty("name").GetString() == "Niko");
                return Reply(new { findings=new[] { new
                {
                    actor=actor.GetProperty("actor").GetString(),source=first.GetProperty("source").GetInt32(),
                    toward=other.GetProperty("id").GetString(),basis="source",aspect="deceive",statement=Private,
                    perspective=new { kind="pretends",topic=mode == Review.Joined ? "no seats remained" : Topic,cue="pretending" }
                } } });
            }
            if (prompt.Contains("NUMA_CHARACTER_EVIDENCE_REVIEW"))
                return Reply(new { accepted=new[] {1},uncertain=Array.Empty<int>(),perspectives=new[] {1} });
            if (prompt.Contains("NUMA_PERSPECTIVE_REREAD")) return Reply(new { rows=Array.Empty<object>() });
            if (prompt.Contains("NUMA_CHARACTER_OUTLOOK")) return Reply(new { rows=Array.Empty<object>() });
            if (prompt.Contains("NUMA_CHARACTER_CHALLENGE")) return Reply(new { challenges=Array.Empty<object>() });

            Check.That(task == StoryTask.Reasoning && !data.ToString().Contains(Private),
                "the social review receives no private profile or study statement");
            if (prompt.Contains("NUMA_INFLUENCE_STUDY"))
            {
                Searches++;
                Check.That(data.GetProperty("actor").GetString() == "Mara" && data.GetProperty("recipient").GetString() == "Niko" &&
                    data.GetProperty("topic").GetString() == (mode == Review.Joined ? "the glass ferry" : Topic) &&
                    data.GetProperty("attempt").GetProperty("quote").GetString() == Attempt,
                    "the question fixes the correct direction and original citation");
                var steps = data.GetProperty("passages").EnumerateArray().Select(p =>
                {
                    var item = (lines ?? Lines).Single(l => l.Text == p.GetProperty("quote").GetString());
                    Check.That(p.GetProperty("observer").GetString() == item.Observer,"every source has its own observer");
                    var kind = mode == Review.WrongActor ? item.Kind switch
                    {
                        "benefit" => "response", "awareness" => "adaptation", "adaptation" => "awareness", _ => item.Kind
                    } : item.Kind;
                    var value = mode == Review.WrongActor ? item.Kind switch
                    {
                        "benefit" => "accepted","awareness" => "deflects","adaptation" => "suspects",_ => item.Value
                    } : item.Value;
                    return new { source=p.GetProperty("source").GetInt32(),kind,value,cue=item.Cue };
                }).ToArray();
                var belief = mode switch
                {
                    Review.UnsupportedIntent => Private,
                    Review.BroadQuote => Goal + ", pretending no seats remained.",
                    Review.Joined => Goal + " and no seats remained",
                    _ => Goal
                };
                return Reply(new { intendedBelief=belief,steps });
            }
            Check.That(prompt.Contains("NUMA_INFLUENCE_REVIEW"),"unexpected social analysis stage");
            Reviews++;
            stop?.Cancel();
            token.ThrowIfCancellationRequested();
            if (mode == Review.NoReply) return Task.FromResult<JsonElement?>(null);
            if (mode == Review.InvalidReview) return Reply(new { intent=true,checks=new[] { new { number=999,value="heard",evidence=Goal } } });
            var proposals = data.GetProperty("steps").EnumerateArray().ToArray();
            Check.That(data.GetProperty("intendedBelief").GetString() == Goal,
                "the reviewer sees the proposition without the narrator's disclosure");
            Check.That(proposals.All(p => !p.TryGetProperty("cue",out _) && !p.TryGetProperty("value",out _)),
                "second reading is blind to the proposed answer and cue");
            if (mode == Review.WrongActor)
                Check.That(proposals.All(p => p.GetProperty("quote").GetString() != Lines[3].Text &&
                    p.GetProperty("quote").GetString() != Lines[6].Text),
                    "the critic never receives invalidly attributed steps");
            bool Supported(Line p) => mode switch
            {
                Review.Heard => p.Value == "heard",
                Review.Accepted => p.Value is "heard" or "accepted",
                Review.Unknown or Review.Refused => false,
                Review.NoAwareness => p.Kind != "awareness",
                _ => true
            };
            return Reply(new { intent=mode != Review.Refused,checks=proposals.Select(p =>
            {
                var line = (lines ?? Lines).Single(l => l.Text == p.GetProperty("quote").GetString());
                var value = Supported(line) ? line.Value : "unknown";
                var proof = Supported(line) ? line.Cue : null;
                if (mode == Review.Disagreement && line.Value == "accepted") value = "doubted";
                if (mode == Review.Disagreement && line.Value == "doubted") proof = Lines[2].Cue;
                return new { number=p.GetProperty("number").GetInt32(),value,evidence=proof };
            }) });
        }

        private static Task<JsonElement?> Reply(object value) =>
            Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(value,JsonSerializerOptions.Web));
    }
}
