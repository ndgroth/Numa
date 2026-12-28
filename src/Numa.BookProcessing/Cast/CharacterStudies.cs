using System.Text.Json;
using System.Text.Json.Serialization;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.BookStudio;

// Private editorial evidence. Toward is directional and an earlier citation identifies the moment
// reinterpreted here. Neither a disclosure nor a belief grants another character any knowledge.
public sealed record CharacterFinding(int Chapter, string Aspect, string Basis, string Statement,
    string? Toward, bool ActorObserved, StudioEvidence Evidence, StudioEvidence? Earlier)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? Aim { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public CharacterPerspective? Perspective { get; init; }
}
public sealed record CharacterStudy(int Version, int AvailableMoments, int ReadMoments,
    IReadOnlyList<CharacterFinding> Findings)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public CharacterDebate? Debate { get; init; }
}

internal static partial class CharacterStudies
{
    private const int PolicyVersion = 2;
    internal const int PerspectiveVersion = 3;
    internal const int DebateVersion = 4;
    internal const int CausalVersion = 5;
    private const int MomentLimit = 24;
    internal const int FindingLimit = 18;
    // Reserve room in the independent review for all 18 proposed findings, including escaped script.
    private const int EvidenceBytes = 46 * 1024;
    private sealed record Counterpart(string Id, string Name);
    private sealed record Moment(LiteraryObservation Observation, int Order, int Offset, bool Observed, Counterpart[] Others,
        string Context)
    {
        internal object Input(int number) => new
        {
            source = number, Observation.Chapter, Observation.Kind, Observation.Basis,
            Observation.Evidence.Quote, Context, Observed, Others
        };
    }
    private sealed record Timeline(CastProfile Actor, int Available, Moment[] Moments, int Bytes, Moment[] Witnessed,
        Moment[] Narrated,OutlookPassage[] Additional)
    {
        internal LiteraryObservation[] Direct { get; } = Witnessed.Select(m => m.Observation).ToArray();
    }
    private sealed record Claim(string Actor, int Source, string Aspect, string Basis, string Statement,
        string? Toward = null,
        [property:JsonConverter(typeof(OptionalStudyField<int?>))] int? Earlier = null,
        [property:JsonConverter(typeof(OptionalStudyField<string>))] string? Aim = null)
    {
        [JsonConverter(typeof(OptionalStudyField<CharacterPerspective>)), JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
        public CharacterPerspective? Perspective { get; init; }
    }
    private sealed record Analysis([property:JsonConverter(typeof(LiteraryRows<Claim>))] List<Claim?> Findings);
    private sealed record Review(List<int> Accepted,List<int> Uncertain,
        [property:JsonConverter(typeof(PerspectiveApprovals))] List<int>? Perspectives = null);

    internal static async Task<StudioDraft> EnrichAsync(StudioDraft draft, ImportedBook? source, IStoryProvider provider,
        string cache, IProgress<StudioProgress>? progress, CancellationToken token)
    {
        // Even a retained cast profile can have a newly disclosed relationship elsewhere in the book.
        // Recreate its input from this revision rather than trusting its old private findings.
        var studies = new Dictionary<string, CharacterStudy>(StringComparer.Ordinal);
        InfluenceStudy? influence = null;
        OutlookStudy? outlook = null;
        if (source != null && draft.Literary is { Observations.Count: > 0 })
        {
            var timelines = Timelines(draft, source, token);
            var directory = Directory.CreateDirectory(Path.Combine(cache,"studies-v2")).FullName;
            var calls = new StudioModelCalls(StudioWorkspace.PreparationWriter(provider), directory);
            var critic = new StudioModelCalls(LiteraryAnalysis.Critic(provider), directory);
            var gaps = new List<Focus>();
            var fresh = new List<Timeline>();
            var declined = new HashSet<(string Actor,StudioEvidence Evidence)>();
            var citations = EditionCompiler.UnambiguousSources(draft.Literary).Select(o => o.Evidence).ToHashSet();
            var completed = 0;
            foreach (var group in Batches(timelines.Values))
            {
                token.ThrowIfCancellationRequested();
                progress?.Report(new("Examining character changes", completed, timelines.Count,
                    "Checking intentions, relationships and who learned what at each encounter."));
                var input = group.Select(t => new
                {
                    actor = t.Actor.Id, t.Actor.Name,
                    moments = t.Moments.Select((m,i) => m.Input(i+1)).ToArray()
                }).ToArray();
                var active = group.ToDictionary(t => t.Actor.Id);
                try
                {
                    const string stage = "character interpretation";
                    bool legacy = calls.HasCheckpoint(stage,StoryTask.Reasoning,Interpret,input);
                    var analysis = await ReadProposalsAsync(calls,stage,input,active,citations,legacy,token);
                    var proposals = analysis?.Findings.OfType<Claim>().ToArray() ?? [];
                    var count = proposals.Length;
                    var prompt = legacy ? Critique : PerspectiveReview;
                    object review = legacy ? new { people=input, Findings=proposals } :
                        new { people=input, findings=proposals.Select((c,i) => new
                        {
                            number=i+1,c.Actor,c.Source,c.Aspect,c.Basis,c.Statement,c.Toward,c.Earlier,c.Aim,c.Perspective,
                            quote=active[c.Actor].Moments[c.Source-1].Observation.Evidence.Quote
                        }).ToArray() };
                    var verdict = count == 0 ? new Review([], []) :
                        await critic.ReadAsync<Review>("character evidence review", StoryTask.Reasoning,
                            prompt, review, value =>
                            {
                                StudioSource.Require(value.Accepted != null && value.Uncertain != null &&
                                    value.Accepted.Count + value.Uncertain.Count <= count,
                                    "List accepted and uncertain row numbers.");
                                var rows = value.Accepted!.Concat(value.Uncertain!).ToArray();
                                StudioSource.Require(rows.Distinct().Count() == rows.Length &&
                                    rows.All(n => n > 0 && n <= count), "Use distinct, one-based row numbers.");
                            }, token, maxTokens: 700,structured:!legacy);
                    var approved = ApprovedPerspectives(verdict);
                    foreach (var (index,claim) in proposals.Index())
                        if (!verdict.Accepted.Contains(index+1) && OutlookAspect(claim.Aspect))
                            declined.Add((claim.Actor,active[claim.Actor].Moments[claim.Source-1].Observation.Evidence));
                    var findings = verdict.Accepted.Concat(verdict.Uncertain).Select(i =>
                    {
                        var claim = proposals[i-1];
                        if (verdict.Uncertain.Contains(i)) return claim with { Basis = "hypothesis", Aim = null, Perspective = null };
                        return approved.Contains(i) ? claim : claim with { Perspective=null };
                    }).ToLookup(c => c.Actor);
                    foreach (var timeline in group)
                    {
                        if (!legacy) fresh.Add(timeline);
                        var rows = findings[timeline.Actor.Id].OrderBy(c => c.Source)
                            .Select(c => Resolve(timeline, c)).ToArray();
                        var version = rows.Any(r => r.Perspective != null) ? PerspectiveVersion : PolicyVersion;
                        if (analysis != null)
                            studies.Add(timeline.Actor.Id, new(version, timeline.Available, timeline.Moments.Length, rows));
                        if (!legacy && rows.Length < FindingLimit &&
                            Missing(timeline,proposals,verdict,citations) is { } focus) gaps.Add(focus);
                    }
                }
                catch (InvalidDataException)
                {
                    // A missing or malformed interpretation or review cannot replace the existing
                    // source profile. Payment, cancellation and transport failures still propagate.
                }
                completed += group.Length;
            }
            if (draft.IncludesCompleteSource && (gaps.Count>ActorLimit || gaps.Any(g=>g.Eligible.Length>PassageLimit)))
            {
                // A short book already gets every eligible reread. When the
                // budget binds, prefer recurring characters still missing a
                // reading at the beginning or end of their own timeline.
                var examined=draft with { Cast=draft.Cast.Select(c=>c with {Study=studies.GetValueOrDefault(c.Id)}).ToList() };
                var network=CastNetwork.Build(examined,source,token);
                var neglected=network.Priorities.ToLookup(p=>p.RoleId,StringComparer.Ordinal);
                gaps=gaps.Select(g=>Prioritize(g,neglected)).ToList();
            }
            await RevisitAsync(studies,gaps,new StudioModelCalls(LiteraryAnalysis.Extractor(provider),directory),
                critic,progress,token);
            await ChallengeAsync(studies,fresh,citations,source.Sha256,calls,critic,progress,token);
            influence = await InfluenceAsync(studies,timelines,fresh,citations,draft.Literary,source.Sha256,
                calls,critic,progress,token);
            outlook = await OutlookAsync(studies,fresh,citations,declined,source.Sha256,calls,critic,progress,token,
                draft.Literary.WholeBook?.Hierarchy?.Depth??"standard");
            progress?.Report(new("Character evidence checked", completed, timelines.Count,
                $"{studies.Count} studies completed. {completed-studies.Count} use the source profiles alone."));
        }
        if (studies.Count == 0 && draft.Cast.All(c => c.Study == null) &&
            draft.Literary?.Influence == null && draft.Literary?.Outlook == null && outlook == null) return draft;
        return draft with
        {
            Cast = draft.Cast.Select(c => c with { Study = studies.GetValueOrDefault(c.Id) }).ToList(),
            Literary = draft.Literary == null ? null : draft.Literary with { Influence=influence,Outlook=outlook }
        };
    }

    // A malformed general analysis leaves no decisions to revisit or veto.
    // Keep an explicit checkpoint for that outcome. Never use this fallback
    // for a failed critic, or replace an older study when resuming offline.
    private static async Task<Analysis?> ReadProposalsAsync(StudioModelCalls calls,string stage,object input,
        IReadOnlyDictionary<string,Timeline> active,IReadOnlySet<StudioEvidence> citations,bool legacy,CancellationToken token)
    {
        if (!legacy && !calls.HasCheckpoint(stage,StoryTask.Reasoning,PerspectivePrompt,input) &&
            await calls.ReadRejectionAsync(stage,StoryTask.Reasoning,PerspectivePrompt,input,token) != null)
            return null;
        try
        {
            return await calls.ReadAsync<Analysis>(stage,StoryTask.Reasoning,
                legacy ? Interpret : PerspectivePrompt,input,
                value => CheckProposals(value,active,legacy),token,structured:!legacy,
                hasFocusedFallback:legacy ? null : () => ReciprocalExchange(active,citations));
        }
        catch (InvalidDataException ex) when (!legacy && StudioModelCalls.IsInvalidReply(ex,includeEmpty:true))
        {
            await calls.SaveRejectionAsync(stage,StoryTask.Reasoning,PerspectivePrompt,input,
                "The character study did not yield valid proposals.",token);
            return null;
        }
    }

    private static IEnumerable<Timeline[]> Batches(IEnumerable<Timeline> timelines)
    {
        // A major character has a dedicated review. Brief encounters share each round trip.
        var group = new List<Timeline>();
        var count = 0;
        var bytes = 0;
        foreach (var timeline in timelines.OrderBy(t => t.Actor.Id, StringComparer.Ordinal))
        {
            if (group.Count == 4 || count + timeline.Moments.Length > MomentLimit || bytes + timeline.Bytes > EvidenceBytes)
            {
                yield return [.. group];
                group.Clear();
                count = 0;
                bytes = 0;
            }
            group.Add(timeline);
            count += timeline.Moments.Length;
            bytes += timeline.Bytes;
        }
        if (group.Count > 0) yield return [.. group];
    }

    private static Dictionary<string, Timeline> Timelines(StudioDraft draft, ImportedBook source, CancellationToken token)
    {
        var cast = draft.Cast.Where(c => c.Id != FullBookCompiler.BaselineId).ToArray();
        var names = ManuscriptCast.UniqueNames(cast);
        var byActor = new Dictionary<string, List<Moment>>(StringComparer.Ordinal);
        var paragraphs = source.Chapters.SelectMany(c => c.Paragraphs.Select(p => (c.Number,p)))
            .Select((v,i) => (v.Number, v.p, Order:i)).ToDictionary(v => v.p.Id);
        foreach (var item in draft.Literary!.Observations)
        {
            token.ThrowIfCancellationRequested();
            if (item?.Evidence?.ParagraphId is not { Length: > 0 } id || item.People == null ||
                item.Basis is not ("source" or "inference" or "hypothesis") ||
                !paragraphs.TryGetValue(id, out var paragraph) || paragraph.Number != item.Chapter ||
                !StudioSource.Short(item.Evidence.Quote,240)) continue;
            var offset = paragraph.p.Text.IndexOf(item.Evidence.Quote, StringComparison.Ordinal);
            if (offset < 0 || offset != paragraph.p.Text.LastIndexOf(item.Evidence.Quote, StringComparison.Ordinal)) continue;
            var observer = item.Observer == null ? null : names.GetValueOrDefault(StudioSource.Key(item.Observer))?.Id;
            var people = item.People.Where(n => n != null)
                .Select(n => names.GetValueOrDefault(StudioSource.Key(n)) is { } p ? new Counterpart(p.Id,n) : null)
                .OfType<Counterpart>().DistinctBy(p => p.Id).ToArray();
            var context = LiteraryAnalysis.Context(paragraph.p.Text,offset,item.Evidence.Quote.Length);
            foreach (var actor in people.Select(p => p.Id))
            {
                if (!byActor.TryGetValue(actor, out var entries)) byActor[actor] = entries = [];
                entries.Add(new(item, paragraph.Order, offset, observer == actor, people.Where(p => p.Id != actor).ToArray(),context));
            }
        }
        var timelines = new Dictionary<string, Timeline>(StringComparer.Ordinal);
        var castOnly = AdditionalOutlook(draft.Literary,cast);
        foreach (var person in cast)
        {
            if (!byActor.TryGetValue(person.Id, out var entries)) continue;
            var moments = entries.OrderBy(m => m.Order).ThenBy(m => m.Offset)
                .ThenByDescending(m => m.Observed).ThenByDescending(m => m.Observation.Importance)
                .DistinctBy(m => m.Observation.Evidence).ToArray();
            // Keep both ends of a reviewed link together. Include the opening, intervening changes
            // and ending even with hundreds of encounters, then prioritize distinctive moments.
            var available = moments.ToDictionary(m => m.Observation.Evidence);
            var linked = (draft.Literary.Reviews ?? []).Where(r => r?.Decision is "accept" or "arc" &&
                    r.Earlier != null && r.Later != null && available.ContainsKey(r.Earlier) && available.ContainsKey(r.Later))
                .Take(4).SelectMany(r => new[] { available[r.Earlier],available[r.Later] });
            var ranked = moments.OrderByDescending(m => m.Observation.Importance)
                .ThenByDescending(m => m.Observation.Kind is "revelation" or "belief" or "relationship" or "motive")
                .ThenByDescending(m => m.Observed).ToArray();
            var chosen = new List<Moment>();
            var bytes = 0;
            foreach (var m in linked.Concat(StudioSource.Sample(moments, 6))
                .Concat(ranked.DistinctBy(m => m.Observation.Kind)).Concat(ranked)
                .DistinctBy(m => m.Observation.Evidence).Take(MomentLimit))
            {
                var size = JsonSerializer.SerializeToUtf8Bytes(m.Input(MomentLimit),JsonSerializerOptions.Web).Length;
                if (bytes + size > EvidenceBytes) break;
                bytes += size;
                chosen.Add(m);
            }
            if (chosen.Count != 0)
                timelines[person.Id] = new(person,moments.Length,chosen.OrderBy(m => m.Order).ThenBy(m => m.Offset).ToArray(),
                    bytes,moments.Where(m => m.Observed && m.Observation.Basis == "source").ToArray(),
                    moments.Where(m => m.Observation is { Observer:null,Basis:"source" } &&
                        m.Observation.People.Any(n => n != null && names.GetValueOrDefault(StudioSource.Key(n))?.Id == person.Id &&
                            BookProjectImporter.ContainsPhrase(m.Observation.Evidence.Quote,n))).ToArray(),
                    castOnly[person.Id].Select(e =>
                        paragraphs.TryGetValue(e.ParagraphId,out var p) && LiteraryCue.Anchored(p.p.Text,e.Quote)
                            ? new OutlookPassage(p.Number,e,[],2) : null).OfType<OutlookPassage>().ToArray());
        }
        return timelines;
    }

    // Drop unusable proposals before assigning critic numbers. Keep the
    // original slots in the checkpoint, so resuming performs the same review.
    // Approved studies still have to validate in their entirety.
    private static void CheckProposals(Analysis value,IReadOnlyDictionary<string,Timeline> active,bool legacy)
    {
        if (value.Findings is not { Count: <= FindingLimit }) throw new InvalidDataException("Supply up to 18 findings.");
        var counts = value.Findings.OfType<Claim>().CountBy(c => (c.Actor,c.Source,c.Aspect,c.Toward)).ToDictionary();
        for (int i = 0; i < value.Findings.Count; i++)
        {
            if (value.Findings[i] is not { } claim) continue;
            if (!active.TryGetValue(claim.Actor,out var timeline) ||
                counts[(claim.Actor,claim.Source,claim.Aspect,claim.Toward)] != 1)
            {
                value.Findings[i] = null;
                continue;
            }
            try
            {
                if (claim.Aim != null && !SupportsAim(timeline,claim))
                    value.Findings[i] = claim = claim with { Aim=null };
                var resolved = Resolve(timeline,claim);
                if (legacy || resolved.Perspective == null) value.Findings[i] = claim with { Perspective=null };
            }
            catch (InvalidDataException) { value.Findings[i] = null; }
        }
        if (value.Findings.Count != 0 && value.Findings.All(c => c == null))
            throw new InvalidDataException("Supply findings with valid actor, source, direction and basis or an empty list.");
    }

    private static void Validate(IReadOnlyList<Claim> findings,IReadOnlyDictionary<string,Timeline> active)
    {
        var unique = new HashSet<(string Actor, int Source, string Aspect, string? Toward)>();
        foreach (var claim in findings)
        {
            if (claim?.Actor == null || !active.TryGetValue(claim.Actor, out var timeline) ||
                !unique.Add((claim.Actor,claim.Source,claim.Aspect,claim.Toward)))
                throw new InvalidDataException("Use each actor, source, aspect and direction combination once.");
            _ = Resolve(timeline,claim);
        }
    }

    private static bool SupportsAim(Timeline timeline,Claim claim) =>
        ResponsePolicy.ValidAim(claim.Aim) && claim.Toward != null && claim.Basis != "hypothesis" &&
        claim.Source > 0 && claim.Source <= timeline.Moments.Length &&
        timeline.Moments[claim.Source-1].Observation.Basis == "source" && claim.Earlier == null &&
        claim.Aspect is not ("knowledge" or "belief" or "disclosure");

    private static CharacterFinding Resolve(Timeline timeline, Claim claim)
    {
        if (claim.Source < 1 || claim.Source > timeline.Moments.Length || !StudioSource.Short(claim.Statement,240) ||
            claim.Aspect is not ("desire" or "fear" or "boundary" or "intention" or "loyalty" or "trigger" or
                "attitude" or "manipulate" or "deceive" or "help" or "interfere" or "change" or
                "belief" or "knowledge" or "disclosure" or "conflict" or "value" or "insecurity" or "coping" or
                "prejudice" or "history" or "vulnerability" or "pressure" or "contradiction" or "ambition"))
            throw new InvalidDataException("Check the actor's source number, aspect and short statement.");
        var moment = timeline.Moments[claim.Source-1];
        var cited = moment.Observation;
        bool Supported(string basis) => claim.Basis switch
        {
            "source" => basis == "source",
            "inference" => basis is "source" or "inference",
            "hypothesis" => true,
            _ => false
        };
        if (!Supported(cited.Basis))
            throw new InvalidDataException("An interpretation cannot be more certain than its evidence.");
        if (claim.Aspect is "belief" or "knowledge" && !moment.Observed ||
            claim.Aspect == "knowledge" && (cited.Basis != "source" || cited.Kind == "belief"))
            throw new InvalidDataException("Use the observing character for a belief. Knowledge requires direct evidence.");
        if (claim.Toward != null ? !moment.Others.Any(p => p.Id == claim.Toward) :
            claim.Aspect is "attitude" or "manipulate" or "deceive" or "help" or "interfere" or "disclosure")
            throw new InvalidDataException("A directed interaction needs a counterpart listed in this moment.");
        StudioEvidence? earlier = null;
        if (claim.Earlier is int prior)
        {
            if (prior < 1 || prior >= claim.Source) throw new InvalidDataException("Compare with an earlier source.");
            var before = timeline.Moments[prior-1];
            // A private observation can be disclosed to a person who was
            // absent at the time. This does not imply they received it.
            bool privateOrigin = claim.Aspect == "disclosure" && before.Observed && moment.Observed &&
                before.Observation.Basis == "source" && cited.Basis == "source";
            if (before.Order == moment.Order && before.Offset + before.Observation.Evidence.Quote.Length > moment.Offset ||
                claim.Toward != null && !privateOrigin && !before.Others.Any(p => p.Id == claim.Toward) ||
                !Supported(before.Observation.Basis))
                throw new InvalidDataException("Compare distinct moments involving the same people.");
            earlier = before.Observation.Evidence;
        }
        else if (claim.Aspect is "change" or "conflict" or "contradiction" or "coping" or "prejudice")
            throw new InvalidDataException("Cite the earlier moment for a change or conflict.");
        if (claim.Aim != null && !SupportsAim(timeline,claim))
            throw new InvalidDataException("A response aim needs a supported direction at a single directly cited encounter.");
        return new(cited.Chapter,claim.Aspect,claim.Basis,claim.Statement,claim.Toward,moment.Observed,cited.Evidence,earlier)
            { Aim=claim.Aim, Perspective=Projection(timeline,claim,moment) };
    }
}
