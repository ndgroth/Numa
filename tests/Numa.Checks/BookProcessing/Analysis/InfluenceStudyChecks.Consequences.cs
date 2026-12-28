using Numa.BookStudio;
using Numa.Web.Services;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Numa.Checks;

internal static partial class InfluenceStudyChecks
{
    private static async Task CheckConsequencesAsync(string root,ImportedBook source,StudioDraft draft,StudioDraft original,
        IReadOnlyDictionary<string,string> ids)
    {
        var reading = draft.Literary!;
        var unassigned = reading.Observations.Select(o => o.Chapter == 4 ? o with { Observer=null } : o).ToArray();
        var input = draft with { Literary=reading with { Observations=unassigned } };
        StudioDraft Rehash(StudioDraft copy,InfluenceStudy study)
        {
            var hash = study.Version == 1 ?
                ManuscriptCast.Hash(new { sourceHash=source.Sha256,study.Version,study.Considered,study.Incomplete,study.Episodes }) :
                ManuscriptCast.Hash(new { sourceHash=source.Sha256,study.Version,study.Considered,study.Incomplete,study.Episodes,study.FollowUp });
            return copy with { Literary=copy.Literary! with { Influence=study with { EvidenceHash=hash } } };
        }
        Check.That(CharacterStudies.Problems(Rehash(original,original.Literary!.Influence! with { Version=1 }),source).Count == 0,
            "a v1 social study retains its earlier source and selection rules");

        async Task<StudioDraft> ReadAsync(string key,IStoryProvider provider,CancellationToken token=default)
        {
            var result = await CharacterStudies.EnrichAsync(input,source,provider,Path.Combine(root,key),null,token);
            Check.That(CharacterStudies.Problems(result,source).Count == 0,"reopen evidence of indirect consequences");
            return result;
        }
        var editor = new GapEditor();
        var result = await ReadAsync("consequences",editor);
        var study = result.Literary!.Influence!;
        var episode = study.Episodes.Single();
        Check.That(editor is { Reads:1, Checks:1 } && episode.Steps.Count == 7 && study.FollowUp == new ConsequenceCoverage(2,2,2) &&
            episode.Steps[2] is { Kind:"benefit", Witness:"narrated" } gain && gain.ActorId == ids["Tavi"] &&
            episode.Steps[4] is { Kind:"trust", Value:"fell", Witness:null } &&
            result.Literary.Observations.Single(o => o.Chapter == 4).Observer == null &&
            result.Cast.Single(c => c.Name == "Tavi").Study?.Findings.All(f => !f.ActorObserved) != false,
            "a concrete narrated gain gives nobody knowledge and independently cited wording recovers a trust change");
        var offline = await ReadAsync("consequences",StudioModelCalls.CacheOnly);
        Check.That(episode.Steps.SequenceEqual(offline.Literary!.Influence!.Episodes.Single().Steps),
            "the independent answers replay offline in manuscript order");

        void Reject(IEnumerable<InfluenceStep> steps)
        {
            var altered = study with { Episodes=[episode with { Steps=steps.ToArray() }] };
            Check.That(CharacterStudies.Problems(Rehash(result,altered),source).Count != 0,
                "neither an unsupported attribution nor a gain without its earlier accepted claim survives revalidation");
        }
        Reject(episode.Steps.Where(s => s.Value != "accepted"));
        Reject(episode.Steps.Select(s => s.Witness == "narrated" ? s with { Witness=null } : s));
        Reject(episode.Steps.Select(s => s.Witness == "narrated" ? s with { ActorId=ids["Niko"] } : s));
        Reject(episode.Steps.Select(s => s.Kind == "response" ? s with { Witness="conduct" } : s));

        var dissent = await ReadAsync("dissent",new GapEditor(disagree:true));
        Check.That(dissent.Literary!.Influence!.Episodes.Single().Steps.All(s => s.Kind is not ("trust" or "benefit")),
            "a contrary second decision or a proof from a different passage grants no evidence");
        var reordered = await ReadAsync("renumbered",new GapEditor(reorder:true));
        Check.That(reordered.Literary!.Influence!.Episodes.Single().Steps.SequenceEqual(episode.Steps),
            "a unique complete quote can correct a shifted number in the same episode");
        var fragment = await ReadAsync("fragment",new GapEditor(reorder:true,fragment:true));
        Check.That(fragment.Literary!.Influence!.Episodes.Single().Steps.All(s => s.Kind is not ("trust" or "benefit")),
            "a quotation fragment cannot reassign a decision to another passage");
        var actions = Lines.ToArray();
        actions[5] = actions[5] with
        {
            Text="Before the glass ferry incident, Niko accepted Mara's seal alone. Now he required a second signature.",
            Cue="required a second signature"
        };
        var (actionSource,actionDraft) = Crossing(actions);
        var conductInput = actionDraft with { Literary=actionDraft.Literary! with
            { Observations=actionDraft.Literary!.Observations.Select(o => o.Chapter == 4 ? o with { Observer=null } :
                o.Chapter == 6 ? o with { Kind="choice" } : o).ToArray() } };
        var conduct = await CharacterStudies.EnrichAsync(conductInput,actionSource,new GapEditor(actions:actions),
            Path.Combine(root,"conduct"),null,default);
        Check.That(CharacterStudies.Problems(conduct,actionSource).Count == 0,"valid evidence of changed reliance");
        var conductEpisode = conduct.Literary!.Influence!.Episodes.Single();
        Check.That(conductEpisode.Steps.Any(s => s is { Kind:"trust", Witness:"conduct" }),
            "changed reliance retains its private basis");
        var citation = conductEpisode.Steps.Single(s => s.Kind == "trust").Citation;
        var scene = new AdaptedScene(601,6,ids["Niko"],"Later","Harbour",citation.Evidence.Quote,
            [ids["Mara"]],[],[citation.Evidence],[],[]) { SourceContext=citation.Evidence.Quote };
        var projection = EditionCompiler.PerspectiveBindings(conduct with { Scenes=[scene] },[ids["Niko"]],
            conduct.Cast.ToDictionary(c => c.Id));
        Check.That(projection.Count == 0,"inferred trust cannot become a reader observation or dialogue rule");

        using var cancel = new CancellationTokenSource();
        await Check.ThrowsAsync<OperationCanceledException>(() => ReadAsync("partial",new GapEditor(stop:cancel),cancel.Token),
            "cancellation in the independent check propagates");
        var resume = new GapEditor();
        var resumed = await ReadAsync("partial",resume);
        Check.That(resume is { Reads:0, Checks:1 } && resumed.Literary!.Influence!.Episodes.Single().Steps.Count == 7,
            "resuming only repeats the interrupted check");
        Console.WriteLine("Passed narrated gains, private trust inferences, two independent readings and v1 reopening.");
    }

    private sealed class GapEditor(Line[]? actions=null,bool disagree=false,CancellationTokenSource? stop=null,
        bool reorder=false,bool fragment=false) : IStoryProvider
    {
        private readonly Editor primary = new(Review.Complete,lines:actions);
        internal int Reads,Checks;
        private string? first;
        public bool Enabled => true;

        public async Task<JsonElement?> AskAsync(StoryTask task,string prompt,object input,int maxTokens,CancellationToken token=default)
        {
            if (!prompt.Contains("NUMA_INFLUENCE_CONSEQUENCE"))
            {
                var response = await primary.AskAsync(task,prompt,input,maxTokens,token);
                if (!prompt.Contains("NUMA_INFLUENCE_STUDY")) return response;
                var value = JsonNode.Parse(response!.Value.GetRawText())!;
                var rows = value["steps"]!.AsArray();
                Check.That(rows.Count == 6,"a narrator's account never travels as somebody's personal observation");
                rows.Single(r => r!["kind"]!.GetValue<string>() == "trust")!["cue"] = "trusted less after the incident";
                return JsonSerializer.SerializeToElement(value);
            }

            var data = JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
            var review = prompt.Contains("CONSEQUENCE_CHECK");
            if (review)
            {
                Checks++;
                Check.That(first == null || data.GetRawText() == first,"the second reader sees the whole batch without proposed answers");
                stop?.Cancel();
                token.ThrowIfCancellationRequested();
            }
            else { Reads++; first=data.GetRawText(); }
            var passages = data.GetProperty("passages").EnumerateArray().ToArray();
            Check.That(passages.Length == 2 && !data.ToString().Contains(Private) &&
                passages[0].GetProperty("acceptance").GetString() == Lines[2].Text &&
                passages[0].GetProperty("person").GetString() == "Tavi","only unresolved observations are revisited");
            if (review && reorder)
                return JsonSerializer.SerializeToElement(new { rows=new[] {
                    new { number=2,value="gained",evidence=fragment ? Lines[3].Text[..^1] : Lines[3].Text },
                    new { number=1,value="fell",evidence=fragment ? Lines[5].Text[..^1] : Lines[5].Text }
                } });
            var rowsOut = new[] {
                new { number=1,value="gained",evidence=review && disagree ? "the wrong source" : "took the last seat" },
                new { number=2,value=review && disagree ? "rose" : actions != null ? "relies-less" : "fell",
                    evidence=actions?[5].Cue ?? Lines[5].Cue }
            };
            return JsonSerializer.SerializeToElement(new { rows=rowsOut });
        }
    }
}
