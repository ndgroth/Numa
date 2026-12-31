using System.Text.Json;
using System.Text.Json.Nodes;
using Numa.Web.Services;

namespace Numa.BookStudio;

public static partial class WorldPreparation
{
    internal const string PartialReview = "World review kept a partial plan: ";
    private const string SceneStage = "individual world preparation";
    private const string StudyInstructions = """

        For character scenes with worldContext, flag specific consequences needing rule analysis.
        Choose up to two studies with direct current evidence. Use physical for barriers, perception,
        exposure or travel, body for movement, development for skill or habits, laws for repeatable
        conditions, social for interactions and changing relationships, reality for clues and beliefs.
        Supply "studies":[{"kind":"physical","paragraphId":"...","quote":"q1"}] on the scene.
        Omit speculative studies. The selected rules will be analysed separately. Leave world absent.
        """;

    private static string SceneInstructions(AdaptedScene scene, bool situationsOnly, bool deferStudy)
    {
        var prompt = situationsOnly
            ? "NUMA_WORLD_PREPARATION. Return one scene with scene number, empty elements and any supported situations."
            : Instructions;
        if (scene.SituationEvidence is null) prompt += "\n" + SituationPreparation.Instructions;
        if (situationsOnly || scene.Viewpoint == FullBookCompiler.BaselineId) return prompt + IndividualInstructions;
        prompt += CapabilityPreparation.Instructions;
        if (deferStudy) prompt += DeferredStudyInstructions;
        if (scene.World is null) prompt += StudyInstructions + ReaderPhrase.Instructions + RuleCoverage.Instructions;
        return prompt + IndividualInstructions;
    }

    private static string RuleInstructions(JsonObject draft, Work item, List<string> kinds)
    {
        if (draft["studies"] is not JsonArray studies || item.Scene.Viewpoint == FullBookCompiler.BaselineId ||
            item.Scene.World != null || draft["world"] != null) return "";
        foreach (var study in studies.Take(2).OfType<JsonObject>())
        {
            if (study["kind"] is not JsonValue kind || !kind.TryGetValue<string>(out var topic) ||
                topic is not ("physical" or "body" or "development" or "laws" or "social" or "reality") ||
                study["paragraphId"] is not JsonValue paragraph || !paragraph.TryGetValue<string>(out var id) ||
                study["quote"] is not JsonValue quote || !quote.TryGetValue<string>(out var citation)) continue;
            try
            {
                var match = item.Source.Resolve(new(id, citation));
                if (!kinds.Contains(topic) && (match.Quote == citation || item.Source.Paragraphs.Any(p => p.Id == id && p.Spans.Any(s => s.Ref == citation))))
                    kinds.Add(topic);
            }
            catch (InvalidDataException) { /* An unsupported hint cannot request another model call. */ }
        }
        if (kinds.Count == 0) return "";
        var prompt = """
            NUMA_WORLD_PREPARATION. Study only the indicated rules for this encounter. The provided
            plan supplies local identities. Return {"scenes":[{"scene":0,"elements":[],"world":{}}]}
            with the supplied scene number. Omit world if the evidence supports no rule.
            """ + SceneWorldPreparation.Instructions;
        if (kinds.Contains("development")) prompt += CitedSceneWorld.DevelopmentInstructions;
        if (kinds.Contains("laws")) prompt += CitedSceneWorld.LawInstructions;
        if (kinds.Contains("body")) prompt += BodyInstructions;
        if (kinds.Contains("social")) prompt += CitedSceneWorld.SocialInstructions;
        if (kinds.Contains("reality")) prompt += CitedSceneWorld.RealityInstructions;
        return prompt;
    }
    private const string IndividualInstructions = """

        Work on this one scene. Use only its numbered evidence through the character's current moment.
        A q-reference in evidence.quote is expanded verbatim by the application before validation.
        For quantities, stages and replacements copy the precise literal clause. For source-narrator
        use the section samples for situations. Identity entries are candidates for reuse only.
        Reconstruct the present instant before proposing an interaction. Distinguish an arrival from a
        remembered place. Check exits, privacy, distance, visibility and audible speech for this viewpoint.
        Mention, testimony and recollection establish neither presence nor permission. A listener may hear
        without seeing or believing. Check what is held, merely visible, out of reach or behind a barrier.
        Prefer an opportunity that serves an evidenced immediate aim. Preserve the cost of disclosure,
        the chance to abstain and any expiring condition. Never infer a new route from an apparent exit.
        First establish place, surfaces, props and custody. Next check actions against reach and storage.
        Separately check changing conditions, other people and later effects of existing choices.
        Prefer a specific interaction with a supported effect. Mark plausible everyday additions invented.
        Inventions can enrich ordinary exploration but cannot establish secrets, ownership or restrictions.
        Return only the supplied scene number. Give a brief reason if no addition is warranted.
        """;
    private const string IndividualReview = """

        Check each element independently, including whether omitted restrictions would make a retained
        action unsafe or impossible. Reject impossible sightlines, distant or blocked speech, unsupported
        possession and future knowledge. Check whether a claimed witness was physically present when the
        event occurred. Distinguish grounded mundane invention from invented plot evidence.
        On rejection include "issues":[{"field":"elements","index":0}] for the offending parts only.
        Fields are elements, situations, itemUses, phrasings (zero-based index), capabilities, world,
        or world.social (omit index). Omit issues only if the entire proposal is unsuitable.
        """;
    private const string RepairInstructions = """

        Repair only the failed parts listed in corrections. Return one scene with only replacement
        entries in their original fields. Use an empty elements list if no physical detail needs repair.
        The retained entries are read-only. Do not repeat them. Omit an unsupported replacement.
        """;
    private sealed record ProblemPart(string Field, int? Index = null);
    private sealed record SceneResult(Plan? Plan, string? Note);
    private sealed record Correction(string Field, JsonNode? Value, string Reason);

    private static AdaptedScene Retain(AdaptedScene scene, string reason) => scene with
    {
        WorldPrepared = true,
        SituationEvidence = scene.SituationEvidence ?? [],
        WorldPreparationNote = string.Join(" ", new[] { SourceFallback + reason, scene.WorldPreparationNote }
            .Where(note => !string.IsNullOrWhiteSpace(note)))
    };

    private static StudioCitations CurrentEvidence(AdaptedScene scene, ImportedChapter chapter, Dictionary<string,int> indices)
    {
        var anchor = scene.Evidence.First(e => indices.ContainsKey(e.ParagraphId));
        return StudioCitations.ThroughFocus(scene, chapter.Paragraphs[indices[anchor.ParagraphId]]);
    }

    private static Identity[] LocalIdentities(Work item, IEnumerable<Identity> known)
    {
        var scene = item.Scene;
        var here = scene.Possessions.Select(p => p.Id).Append(scene.PlaceId)
            .Concat(scene.Details.Select(d => d.PlacedItemId)).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var text = string.Join(" ", item.Source.Paragraphs.SelectMany(p => p.Spans.Select(s => s.Text)));
        bool Relevant(Identity entry) => entry.Kind switch
        {
            "place" => entry.Name.Equals(scene.Location, StringComparison.OrdinalIgnoreCase),
            "prop" => entry.Place == scene.Location,
            "held" => entry.Holder == scene.Viewpoint || scene.Present.Contains(entry.Holder!),
            _ => false
        };
        return known.Where(i => here.Contains(i.Id) || Relevant(i) && text.Contains(i.Name, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(i => here.Contains(i.Id)).Take(48).ToArray();
    }

    private static async Task<SceneResult> PrepareSceneAsync(StudioModelCalls calls, IStoryProvider provider,
        Work item, object input, string instructions, Action<Plan> validate, bool situationsOnly, CancellationToken token)
    {
        var fallback = await calls.ReadRejectionAsync(SceneStage, StoryTask.Reasoning, instructions, input, token);
        if (fallback != null) return new(null, fallback);

        async Task<SceneResult> RejectAsync(string reason)
        {
            reason = Clip(reason, 500);
            await calls.SaveRejectionAsync(SceneStage, StoryTask.Reasoning, instructions, input, reason, token);
            return new(null, reason);
        }

        try
        {
            var draft = await ReadSceneAsync(calls, SceneStage, instructions, input, item.Index, false, token);
            var corrections = new List<Correction>();
            var studies = new List<string>();
            var rules = situationsOnly ? "" : RuleInstructions(draft, item, studies);
            var plan = SelectParts(draft, item, validate, situationsOnly, corrections);
            if (rules.Length > 0)
            {
                var study = new { input, proposed = plan, studies };
                try
                {
                    var additions = await ReadSceneAsync(calls, "world rules", rules, study, item.Index, true, token);
                    if (additions["world"] is { } world)
                    {
                        draft["world"] = world.DeepClone();
                        corrections.Clear();
                        plan = SelectParts(draft, item, validate, situationsOnly, corrections);
                    }
                }
                catch (InvalidDataException ex) when (StudioModelCalls.IsInvalidReply(ex))
                {
                    corrections.Add(new("world", null, ex.Message));
                }
            }
            var repair = calls.WorldRepair();
            // The first repair uses the regular reasoning model. Only a second unresolved
            // correction can use the operator's separately budgeted deep model.
            int repairs = 0;
            string? omission = null;
            bool CanRepair() => repairs == 0 || repairs == 1 && repair != null;
            while (true)
            {
                token.ThrowIfCancellationRequested();
                if (corrections.Count > 0 && CanRepair())
                {
                    var model = repairs == 0 ? calls : repair!;
                    repairs++;
                    var request = new { input, proposed = plan, operation = "repair", corrections = corrections.Take(8).ToArray() };
                    var stage = repairs == 1 ? "world correction" : "deep world correction";
                    try
                    {
                        var repairPrompt = corrections.Any(c => c.Field.StartsWith("world", StringComparison.Ordinal))
                            ? instructions.Replace(StudyInstructions, "", StringComparison.Ordinal) + rules : instructions;
                        var replacement = await ReadSceneAsync(model, stage, repairPrompt + RepairInstructions,
                            request, item.Index, true, token);
                        var failures = new List<Correction>();
                        plan = SelectParts(replacement, item, validate, situationsOnly, failures, plan, corrections);
                        if (failures.Count == 0 && corrections.Any(c => c.Field != "scene") &&
                            corrections.GroupBy(c => c.Field).Any(g => ReplacementCount(replacement, g.Key) < g.Count()))
                            omission = corrections[0].Reason;
                        corrections = failures;
                    }
                    catch (InvalidDataException ex) when (StudioModelCalls.IsInvalidReply(ex))
                    {
                        // A failed repair cannot replace the locally valid subset.
                    }
                    continue;
                }

                if (plan is null) return await RejectAsync(corrections.FirstOrDefault()?.Reason ?? "No supported proposal.");
                validate(plan);
                var review = await ReviewAsync(calls, input, new([plan]), true, token);
                if (review.Accepted)
                {
                    plan = ApprovedMethods(new([plan]), review).Scenes[0];
                    var phrases = plan.Phrasings;
                    if (phrases != null)
                        phrases = review.PhraseVerdicts is { } verdicts && verdicts.Length == phrases.Count
                            ? phrases.Where((_, index) => verdicts[index]).ToList() : null;
                    omission ??= corrections.FirstOrDefault()?.Reason;
                    var note = omission is null ? null : PartialReview + Clip(omission, 350);
                    return new(plan with { Phrasings = phrases }, note);
                }

                var reason = Clip(review.Reason, 400);
                corrections.Clear();
                var retained = RemoveRejected(plan, review.Issues, reason, corrections);
                if (retained is null)
                {
                    if (!CanRepair()) return await RejectAsync(reason);
                    plan = null;
                    corrections.Add(new("scene", null, reason));
                }
                else
                {
                    plan = SelectParts(retained, item, validate, situationsOnly, corrections);
                    if (!CanRepair())
                    {
                        // Only the independently reviewed remainder may survive a rejection.
                        if (plan is null) return await RejectAsync(reason);
                        var final = await ReviewAsync(calls, input, new([plan]), true, token);
                        return final.Accepted ? new(ApprovedMethods(new([plan]), final).Scenes[0] with { Phrasings = null }, PartialReview + reason)
                            : await RejectAsync(final.Reason);
                    }
                }
            }
        }
        catch (InvalidDataException ex) when (provider.Enabled && StudioModelCalls.IsInvalidReply(ex))
        {
            return await RejectAsync(ex.Message);
        }
    }

    private static int ReplacementCount(JsonObject replacement, string field)
    {
        if (field == "world.social") return replacement["world"] is JsonObject world && world["social"] != null ? 1 : 0;
        return replacement[field] switch { JsonArray entries => entries.Count, null => 0, _ => 1 };
    }

    private static async Task<JsonObject> ReadSceneAsync(StudioModelCalls calls, string stage, string prompt,
        object input, int index, bool repair, CancellationToken token)
    {
        // Follow-ups nest the original scene under input. Keep the existing approval or
        // rejection when resuming, but show the actual scene number in new examples.
        if (repair && !calls.HasCheckpoint(stage, StoryTask.Reasoning, prompt, input) &&
            await calls.ReadRejectionAsync(stage, StoryTask.Reasoning, prompt, input, token) is null)
        {
            var number = index.ToString(System.Globalization.CultureInfo.InvariantCulture);
            prompt = prompt.Replace("\"scene\":0,", $"\"scene\":{number},", StringComparison.Ordinal) +
                "\nUse input.scenes[0].scene. Return exactly one entry in scenes with " +
                $"\"scene\":{number} and an elements array, even when it is empty.";
        }
        JsonObject? scene = null;
        await calls.ReadAsync<JsonElement>(stage, StoryTask.Reasoning, prompt, input, reply =>
        {
            if (reply.ValueKind != JsonValueKind.Object || !reply.TryGetProperty("scenes", out var scenes) ||
                scenes.ValueKind != JsonValueKind.Array || scenes.GetArrayLength() != 1 ||
                scenes[0].ValueKind != JsonValueKind.Object || !scenes[0].TryGetProperty("scene", out var id) ||
                id.ValueKind != JsonValueKind.Number || !id.TryGetInt32(out var number) || number != index)
                throw new InvalidDataException($"Return exactly one plan for scene {index}.");
            scene = JsonNode.Parse(scenes[0].GetRawText())!.AsObject();
            if (scene["elements"] is not JsonArray || scene.Any(p => p.Key is not
                ("scene" or "elements" or "reason" or "situations" or "world" or "capabilities" or "itemUses" or "methods" or "phrasings" or "studies")))
                throw new InvalidDataException("Use only supported plan fields and an elements array.");
        }, token, maxTokens:repair ? 1250 : 2250, singleAttempt:repair);
        return scene!;
    }
}
