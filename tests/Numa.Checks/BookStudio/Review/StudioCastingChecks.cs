using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class StudioCastingChecks
{
    internal static async Task RunAsync()
    {
        var offline = FullBookCompiler.CreateDraft(new("bridge.pdf","offline",1,[new(1,"The bridge",[
            new("child",1,1,"The 9-year-old Kit asked briskly, “Where is the man?”"),
            new("reply",1,1,"“Under the bridge,” whispered Ollie.")
        ])],[]), new("The bridge","Test","",["Kit"]));
        Check.That(offline.Cast.Single(c => c.Name == "Kit").ReadingVoice?.Profile is
            { Age:"child", Range:"unknown", Delivery:"brisk" } &&
            offline.Cast.Single(c => c.Name == "Ollie").ReadingVoice?.Profile.Delivery == "gentle",
            "an explicit age and either placement of a speech tag work offline without borrowing a quoted person's voice");
        var source = new ImportedBook("ferry.pdf", "voices", 1, [new(1, "Le bac", [
            new("p1",1,1,"La petite fille Léa répondit doucement avec son accent québécois. « Encore ? »"),
            new("p2",1,1,"Le vieil homme Noé dit : « Venez à Paris ! »"),
            new("p3",1,1,"Sam murmura : « Une dernière fois. »"),
            new("p4",1,1,"Miro dit : « Le garçon attend. »"),
            new("p5",1,1,"Elle dit que les enfants montaient dans le bac.")
        ])], []);
        var request = new StudioRequest("Le bac","Test","",["Léa"]);
        var initial = FullBookCompiler.CreateDraft(source, request);
        Check.That(initial.Cast.Single(p => p.Name == "Sam").ReadingVoice?.Profile.Delivery == "gentle" &&
            initial.Cast.Single(p => p.Name == "Miro").ReadingVoice is null &&
            initial.Cast.All(p => p.Name != "Elle"), "offline casting uses the named speaker's tag, not a quoted third party");

        var scratch = Directory.CreateTempSubdirectory("numa-casting-");
        try
        {
            var provider = new CastProvider();
            var draft = await FullCastProfiles.EnrichAsync(initial,provider,scratch.FullName);
            var lead = draft.Cast.Single(p => p.Name == "Léa");
            Check.That(lead.ReadingVoice is
                { Profile: { Range:"feminine", Age:"child", Delivery:"gentle", Locale:"fr-CA" }, Evidence.ParagraphId:"p1" }
                && draft.Cast.Single(p => p.Name == "Noé").ReadingVoice is { Profile: { Age:"older", Locale:null } }
                && draft.Cast.Single(p => p.Name == "Miro").ReadingVoice is null &&
                draft.Cast.Single(p => p.Name == "Sam").ReadingVoice?.Profile.Delivery == "gentle",
                "a valid accent is retained, unsupported accents and invented cues are ignored and invalid profiles fall back locally");
            var resumed = await FullCastProfiles.EnrichAsync(initial,provider,scratch.FullName);
            Check.That(provider.Calls == 1 && resumed.Cast.Single(p => p.Id == lead.Id).ReadingVoice == lead.ReadingVoice,
                "voice casting shares the existing dossier call and survives a cache round trip");
            var output = Path.Combine(scratch.FullName,"edition");
            EditionCompiler.Write(output,"le-bac","1.0",request.Title,request.Author,draft,source,[lead.Id]);
            var book = StoryPackage.Load(output).Book;
            var speakers = JsonSerializer.Serialize(book.Characters);
            Check.That(book.FormatVersion == 5 && book.Characters.Single(p => p.Id == lead.Id).ReadingVoice == lead.ReadingVoice!.Profile &&
                !speakers.Contains("ParagraphId") && !speakers.Contains("accent") && !speakers.Contains("private direction"),
                "the public cast contains only bounded voice values, keeping evidence and authoring directions private");
            var fabricated = lead with { ReadingVoice=lead.ReadingVoice! with { Evidence=new("p1","invented clue") } };
            Check.That(EditionCompiler.Check(draft with { Cast=[..draft.Cast.Select(p => p == lead ? fabricated : p)] },source,[lead.Id])
                .Any(p => p.Contains("Read-aloud voice")), "studio revalidates the evidence when publishing an edited voice");
        }
        finally { scratch.Delete(true); }
        Console.WriteLine("Passed Studio voice casting, dialogue evidence, offline fallback, caching and publication.");
    }

    private sealed class CastProvider : IStoryProvider
    {
        public int Calls { get; private set; }
        public bool Enabled => true;
        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,CancellationToken cancellationToken=default)
        {
            Calls++;
            Check.That(instruction.Contains("readingVoice"), "the dossier prompt requests optional evidence-based casting");
            var people = JsonSerializer.SerializeToElement(input).GetProperty("people").EnumerateArray().Select(p => new
            {
                id = p.GetProperty("id").GetString(), motivation="", profile="private direction", phases=Array.Empty<object>(),
                readingVoice = Suggestion(p.GetProperty("name").GetString())
            });
            return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(new { people }));
        }

        private static object Suggestion(string? name) => name switch
        {
            "Léa" => new { range="feminine", age="child", delivery="gentle", cue="petite fille", locale="fr-CA", accentCue="accent québécois" },
            "Noé" => new { range="masculine", age="older", cue="vieil homme", locale="fr-FR", accentCue="à Paris" },
            "Sam" => new { delivery="private direction", cue="murmura" },
            _ => new { age="teen", cue="invented description" }
        };
    }
}
