using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class BookStudioAnalysisChecks
{
    public static async Task RunAsync()
    {
        await StudioStoryThreadChecks.RunAsync();
        var source = new ImportedBook("Crossing.pdf", "fixture-sha", 2, [
            new(1, "The toll", [new("p1", 1, 1, "Agnès lifted the rushlight. Prince Nikolai Belin waited at the gate.")]),
            new(2, "The road", [new("p2", 2, 2, "Agnès of Elm unbarred the gate after the bell. Prince Alexei Belin entered.")])], []);
        var request = new StudioRequest("Crossing", "A. Writer", "Medieval", ["Agnes"]);
        var cache = Directory.CreateTempSubdirectory("numa-studio-check-");
        try
        {
            var model = new SourceReader();
            var analysis = new StudioAnalysis(model);
            var draft = await analysis.GenerateAsync(source, request, cache.FullName);
            var person = draft.Cast.Single(p => p.Aliases.Contains("Agnès"));
            Check.That(draft.Cast.Count(p => p.Aliases.Contains("Belin")) == 2 &&
                draft.Scenes[0].Present.Except(draft.Scenes[^1].Present).Count() == 1,
                "two supporting nobles sharing a rank and bare surname retain independent profiles and scene presence");
            Check.That(draft.Cast.Where(p => p.Aliases.Contains("Belin")).All(p =>
                p.ReadingVoice is { Profile.Range:"masculine", Profile.Age:"unknown" } casting &&
                casting.Evidence.Quote == p.Name),
                "selected-section analysis casts supporting speakers with distinct original citations");
            Check.That(person.Name == "Agnès of Elm" && draft.Scenes.All(s => s.Viewpoint == person.Id) && draft.Scenes.Count == 3,
                "source aliases resolve one requested viewpoint across separate chapters");
            Check.That(person.Evidence.All(e => !e.Quote.StartsWith("q", StringComparison.Ordinal)) &&
                draft.Scenes[0].Traits.Single() != draft.Scenes[^1].Traits.Single() &&
                draft.Scenes.All(s => s.Details.All(d => d.Basis == "inferred")), "psychology evolves and invented observations retain their basis");
            Check.That(model.RejectedBadCitation && model.RejectedAnachronism && model.AuditedRevision,
                "invalid evidence, an excluded prop and a coherence objection led to corrected drafts");
            Check.That(EditionCompiler.Check(draft, source, [person.Id]).Count == 0, "source analysis produces compiler-ready records");
            var response = draft.Scenes[0].Choices.Single().EmotionalReaction;
            Check.That(response is not null && response.Evidence.ParagraphId=="p1" && response.Evidence.Quote.Contains("Prince Nikolai Belin") &&
                draft.Scenes[0].Present.Contains(response.Effect.CharacterId),"selected-section adaptation resolves emotional evidence and direct contact");
            Check.That(draft.Scenes[0].Speech.Single() == new SpokenQuote(response!.Effect.CharacterId, "“Before dusk.”"),
                "selected-section writing preserves an optional speaker label and ignores malformed hints");
            var count = model.Calls;
            await analysis.GenerateAsync(source, request, cache.FullName);
            Check.That(model.Calls == count, "resuming reuses validated extraction, profiles, scenes and coherence replies");
            var condensed = await analysis.GenerateAsync(source, request with { KeyScenesOnly = true }, cache.FullName);
            Check.That(condensed.Scenes.Count == 2 && condensed.Scenes[0].Order == 2 && condensed.Scenes[^1].Chapter == 2 && model.Extractions == 3,
                "key scenes retain the major episode in each chapter and reuse the complete source extraction");
            var difficult = new StudioAnalysis(new SourceReader(failFirstChapter: true));
            var flagged = await difficult.GenerateAsync(source, request with { KeyScenesOnly = true }, Path.Combine(cache.FullName,"flagged"));
            Check.That(flagged.Scenes[0].ReviewFindings.Count > 0 && flagged.Scenes[^1].ReviewFindings.Count == 0 &&
                EditionCompiler.Check(flagged, source, [person.Id]).Count > 0, "a rejected scene is available for editing and blocks publication without losing later scenes");
            var malformed = await new StudioAnalysis(new SourceReader(invalidFirstChoice: true)).GenerateAsync(source,
                request with { KeyScenesOnly = true }, Path.Combine(cache.FullName, "malformed"));
            Check.That(malformed.Scenes[0].ReviewFindings.Any(s => s.Contains("relationshipTo")) &&
                malformed.Scenes[0].Evidence.All(e => source.Chapters[0].Paragraphs.Any(p => p.Id == e.ParagraphId && p.Text.Contains(e.Quote))) &&
                malformed.Scenes[^1].ReviewFindings.Count == 0, "a malformed episode leaves a source-grounded editorial scaffold and later episodes still complete");
            await Check.ThrowsAsync<InvalidDataException>(() => analysis.GenerateAsync(source, request with { Viewpoints = ["Missing character"] }, cache.FullName),
                "an absent viewpoint cannot silently become another character");
            var essay = new ImportedBook("Tides.pdf","tide-chart",1,[new(1,"Tides",[new("t1",1,1,"The tide height varies with the phase of the moon.")])],[]);
            var selection = await analysis.GenerateAsync(essay,new("The tide table","R. Finch","",[])
                { Voice=ManuscriptVoiceAnalysis.Measure(essay).Voice, Threads=[] },cache.FullName);
            Check.That(selection.Cast.Single().Id==FullBookCompiler.BaselineId && selection.Scenes.Single().Traits.Count==0 &&
                EditionCompiler.Check(selection,essay,[FullBookCompiler.BaselineId]).Count==0,
                "selected-section analysis preserves a passage with no participating person as a playable narrator route");
        }
        finally { cache.Delete(true); }
        Console.WriteLine("Passed source analysis, evidence and era repairs, identity and viewpoint development, coherence review and resume.");
    }

    private sealed class SourceReader(bool failFirstChapter = false, bool invalidFirstChoice = false) : IStoryProvider
    {
        public bool Enabled => true;
        public int Calls { get; private set; }
        public int Extractions { get; private set; }
        public bool RejectedBadCitation { get; private set; }
        public bool RejectedAnachronism { get; private set; }
        public bool AuditedRevision { get; private set; }
        private int reviews;
        private int writings;
        public Task<JsonElement?> AskAsync(StoryTask task, string instruction, object input, int maxTokens, CancellationToken cancellationToken = default)
        {
            Calls++;
            if (instruction.Contains("STUDIO_STORY_THREADS",StringComparison.Ordinal))
                return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(new { threads=Array.Empty<ManuscriptThread>() }));
            if (task == StoryTask.VoiceAnalysis)
                return Task.FromResult<JsonElement?>(VoiceAnalysisChecks.Answer(instruction,input));
            var json = JsonSerializer.SerializeToElement(input, JsonSerializerOptions.Web);
            if (instruction.Contains("STUDIO_EXTRACT",StringComparison.Ordinal) && json.GetProperty("title").GetString()=="The tide table")
                return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(new { people=Array.Empty<object>(),setting=Array.Empty<object>(),beats=Array.Empty<object>() }));
            var first = new StudioEvidence("p1","lifted the rushlight");
            var second = new StudioEvidence("p2","unbarred the gate");
            object reply;
            if (instruction.Contains("STUDIO_EXTRACT", StringComparison.Ordinal))
            {
                Extractions++;
                var opening = json.GetProperty("chapter").GetInt32() == 1;
                var name = opening ? "Agnès" : "Agnès of Elm";
                var guest = opening ? "Prince Nikolai Belin" : "Prince Alexei Belin";
                var evidence = opening ? new StudioEvidence("p1", "AGNES LIFTED THE RUSHLIGHT") : new StudioEvidence("p2", "q1");
                if (Extractions == 1) evidence = new("p1","quote that is absent");
                if (instruction.Contains("Correct this validation failure", StringComparison.Ordinal)) RejectedBadCitation = true;
                reply = new
                {
                    people = new object[]{new {name, aliases=new[]{"Agnès"}, publicDescription="She tends the gate.",
                            psychology=opening?"She hesitates.":"She decides.", evidence, readingVoice="malformed"},
                        new {name=guest, aliases=new[]{"Prince", "Belin"}, publicDescription="A visitor at the gate.", psychology="His intentions are uncertain.",
                            readingVoice=new { range="masculine", cue="Prince" },
                            evidence=new StudioEvidence(opening ? "p1" : "p2", guest)}},
                    setting = new[]{new { observation="The gate is lit by rushlight.", evidence }},
                    beats = (opening ? new[] {1,3} : [3]).Select(score => new { title=score == 1 ? "Arrival" : "At the gate", significance=score,
                        summary="She attends to the gate.", location="Toll gate", viewpoints=new[]{"Agnès"}, present=new[]{name,guest}, evidence=new[]{evidence} })
                };
            }
            else if (instruction.Contains("STUDIO_SETTING", StringComparison.Ordinal))
                reply = new SettingProfile("Medieval", "A toll gate", ["Use objects available to a gatekeeper."], ["smartphone"], [first]);
            else if (instruction.Contains("STUDIO_PROFILE", StringComparison.Ordinal))
                reply = new {publicDescription="A gatekeeper.", motivation="She hopes to do the work herself.", privateProfile="Her hesitation gives way to resolve.", evidence=new[]{first,second}};
            else if (instruction.Contains("STUDIO_SCENE", StringComparison.Ordinal))
            {
                var opening = json.GetProperty("context").GetProperty("chapter").GetInt32() == 1;
                if (instruction.Contains("Correct this validation failure", StringComparison.Ordinal)) RejectedAnachronism = true;
                var correcting = json.GetProperty("corrections").GetArrayLength() > 0;
                if (correcting) AuditedRevision = true;
                var evidence = opening ? first : second;
                var name = opening ? "Prince Nikolai Belin" : "Prince Alexei Belin";
                var contact = $"Agnès asked {name} where he wished to cross.";
                var otherId = json.GetProperty("context").GetProperty("present").EnumerateArray()
                    .Single(p=>p.GetProperty("name").GetString()==name).GetProperty("id").GetString()!;
                reply = new
                {
                    title="At the gate", location="Gate", passage=writings++ == 0 ? "She examined the smartphone." :
                        correcting ? "She lifted the rushlight inside the toll gate." : "She paused beside the gate.",
                    speech=new object[]{new {characterId=otherId,quote="“Before dusk.”"},new {characterId=7,quote="malformed"}},
                    traits=new[]{opening?"Cautious about the crossing.":"Resolved to open the crossing."}, evidence=new[]{new StudioEvidence(evidence.ParagraphId,"q1")},
                    details=new[]{new SceneDetail("lore","The hinge","The hinge creaks under its weight.","inferred",[evidence])},
                    choices=new[]{new SceneChoice("Ask about the crossing",contact + " “Before dusk.”","",
                        opening && invalidFirstChoice ? "absent-character" : null, null,"","")
                        { EmotionalReaction=new CitedEmotionalReaction(new(otherId,"relief","She asked me where I needed to cross.",
                            "He let her finish speaking.","Ask about the earlier question","He repeated the question in her own words."),
                            new(opening?"p1":"p2","q1"),contact) }}
                };
            }
            else
                reply = reviews++ == 0 || failFirstChapter && json.GetProperty("context").GetProperty("chapter").GetInt32() == 1
                    ? new { accept=false,problems=new[]{"Keep the first chapter's viewpoint within the gate."} }
                    : new { accept=true,problems=Array.Empty<string>() };
            return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(reply, JsonSerializerOptions.Web));
        }
    }
}
