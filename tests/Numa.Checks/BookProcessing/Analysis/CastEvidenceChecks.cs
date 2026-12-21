using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class CastEvidenceChecks
{
    internal static async Task RunAsync()
    {
        var source = new ImportedBook("Crossing.pdf","voices",2,[
            new(1, "The pier", [
                new("p1",1,1,"Rin's ethnicity was Arven. Rin was 12 years old. Rin spoke only Sundial."),
                new("p2",1,1,"Mica was a dog. Mica could not speak. Mica understood no languages. Mica always barked in reply."),
                new("p3",1,1,"Rin asked Mica to wait. Mica barked in reply. Mica understood Sundial.")]),
            new(2, "The shore", [
                new("p4",2,2,"Rin was 18 years old. Rin waved to Mica, and Mica nodded to Rin.")])
        ],[]);
        var draft = FullBookCompiler.CreateDraft(source, new("Crossing","Author","",["Rin"]));
        var lead = draft.Cast.Single(p => p.Name == "Rin");
        var partner = draft.Cast.Single(p => p.Name == "Mica");
        Check.That(lead.CharacterDetails.Where(t => t.Label == "Age").Select(t => t.Value).SequenceEqual(["12 years old", "18 years old"]) &&
            lead.CharacterDetails.Any(t => t.Label == "ethnicity" && t.Value == "Arven" && t.Evidence.ParagraphId == "p1") &&
            partner.CharacterDetails.Any(t => t.Value == "a dog") && partner.CharacterDetails.All(t => t.Label != "ethnicity"),
            "private character details use the manuscript's own expressions, keep changes and do not infer missing attributes");
        var temp = Directory.CreateTempSubdirectory("numa-cast-evidence-");
        try
        {
            var directory = Path.Combine(temp.FullName, "edition");
            EditionCompiler.Write(directory, "crossing", "1.0", "Crossing","Author", draft, source, [lead.Id]);
            var package = StoryPackage.Load(directory);
            var first = package.Book.Scenes.Single(s => s.Id == $"role.{lead.Id}.1");
            var later = package.Book.Scenes.Single(s => s.Id == $"role.{lead.Id}.2");
            Check.That(package.Book.FormatVersion == 6 && package.Book.Characters.All(c => c.Communication is null) &&
                first.Communication?[lead.Id].Speaks is ["Sundial"] &&
                first.Communication?[partner.Id] is { Speaks:[], Understands:[], Signal:"barked" } &&
                later.Communication?[partner.Id] is { Speaks:[], Understands:["Sundial"], Signal:"barked" },
                "communication changes are directional and do not reach earlier scenes in the same paragraph");
            Check.That(first.People.Any(p => p.Id == partner.Id && p.CanConverse),
                "a direct address and a previously established signaling habit make the contact available");
            Check.That(later.People.Any(p => p.Id == partner.Id && p.CanConverse && p.ObservesActions && !p.HearsSpeech),
                "the later scene's visible exchange establishes a contact without implying that speech occurred");
            var start = package.StartReading("as-" + lead.Id);
            Check.That(!CharacterDialogue.Partners(first).Any(p => p.Id == partner.Id) &&
                CharacterDialogue.Modes(first,partner.Id) is [{ Signal:true }] &&
                CharacterDialogue.Modes(later,partner.Id).Any(m => m.Language == "Sundial"),
                "only the later acquired comprehension makes the partner eligible for that language");
            Check.Throws<InvalidOperationException>(
                () => CharacterDialogue.Speak(package.Book,start,partner.Id,"One more mile.",null,"speech:Sundial"),
                "an authored signal cannot be used to bypass a language barrier");
            var firstTurn = CharacterDialogue.Speak(package.Book,start,partner.Id,"points down the pier.",null,"signal");
            Check.That(firstTurn.Action.Passage.Contains("Mica barked.") && firstTurn.Action.Speech.Count == 0 &&
                !firstTurn.State.CharacterMemories.Any(m => m.Item.Contains("mile")),
                "an explicit gesture can still elicit an authored nonverbal response");
            var forged = lead with { CharacterDetails = [new("Age","42",lead.Evidence[0])],
                Communication = [new(new() { Speaks = ["Ember"] },lead.Evidence[0])] };
            var errors = EditionCompiler.Check(draft with { Cast = draft.Cast.Select(c => c == lead ? forged : c).ToList() },source,[lead.Id]);
            Check.That(errors.Any(e => e.Contains("Character details")) && errors.Any(e => e.Contains("Communication")),
                "unsubstantiated edits to character details or language lists are rejected at publication");
            var speciesOnly = partner with { Communication = [
                new(new() { Speaks = [] }, new("p2","Mica was a dog.")),
                new(new() { Understands = [] }, new("p2","Mica was a dog."))] };
            Check.That(EditionCompiler.Check(draft with { Cast = draft.Cast.Select(c => c == partner ? speciesOnly : c).ToList() }, source, [lead.Id])
                .Any(e => e.Contains("Communication")), "a species label alone cannot establish inability to speak or understand");

            var encounter = new ImportedBook("Lane.pdf","lane",4,[
                new(1, "The bend", [new("e1",1,1,"Lysa called to Pip; Pip barked in reply. Lysa asked Pip to follow the lane to the other side of the hill.")]),
                new(2, "The turn", [new("e2",2,2,"Pip did not understand Sundial. Lysa asked Pip to wait.")]),
                new(3, "The shelter", [new("e3",3,3,"Pip understood Sundial. Lysa told Pip about the rain.")]),
                new(4, "The crossing", [new("e4",4,4,"Pip no longer understood Sundial. Lysa waved to Pip.")])],[]);
            var lane = FullBookCompiler.CreateDraft(encounter, new("Lane","Author","",["Lysa"]));
            var pip = lane.Cast.Single(p => p.Name == "Pip");
            var lysa = lane.Cast.Single(p => p.Name == "Lysa");
            var route = Path.Combine(temp.FullName, "lane");
            EditionCompiler.Write(route,"lane","1.0","Lane","Author",lane,encounter,[lysa.Id]);
            var station = StoryPackage.Load(route);
            var atBend = station.StartReading("as-" + lysa.Id);
            var response = CharacterDialogue.Speak(station.Book,atBend,pip.Id,"points down the lane.",null,"signal");
            CommunicationProfile? At(int i) => station.Book.Scenes.Single(s => s.Id == $"role.{lysa.Id}.{i}").Communication?.GetValueOrDefault(pip.Id);
            Check.That(response.Action.Passage.Contains("Pip barked.") && At(2)?.Signal is null,
                "one directly attributed signal supports a response without creating a permanent limitation");
            Check.That(At(2) is { DoesNotUnderstand:["Sundial"], Understands:null } &&
                At(3) is { DoesNotUnderstand:null, Understands:["Sundial"] } &&
                At(4) is { DoesNotUnderstand:["Sundial"], Understands:null },
                "a named barrier preserves unknown languages and a later change supersedes only the relevant assertion");

            var unusual = new ImportedBook("Chorus.pdf","notes",1,[new(1, "Overture", [
                new("c1",1,1,"Kivo answered in Aurora as a member of the Third Chorus.")])],[]);
            var role = FullBookCompiler.CreateDraft(unusual,new("Chorus","Author","",["Kivo"]));
            var provider = new Dossier();
            var generated = await FullCastProfiles.EnrichAsync(role,provider,temp.FullName);
            var singer = generated.Cast.Single(p => p.Name == "Kivo");
            Check.That(singer.CharacterDetails is [{ Label:"Chorus", Value:"Third Chorus", Evidence.ParagraphId:"c1" }] &&
                singer.Communication is [{Profile.Speaks:["Aurora"]}],
                "the dossier accepts a book-defined category and language, dropping unsupported metadata independently");
            var resumed = await FullCastProfiles.EnrichAsync(role,provider,temp.FullName);
            Check.That(provider.Calls == 1 && resumed.Cast.Single(p => p.Name == "Kivo").CharacterDetails.SequenceEqual(singer.CharacterDetails),
                "cited character observations survive resumption in the existing dossier cache");
        }
        finally { temp.Delete(true); }
        Console.WriteLine("Passed cited attributes, directional language history and nonverbal encounters from full imports.");
    }

    private sealed class Dossier : IStoryProvider
    {
        public bool Enabled => true;
        public int Calls { get; private set; }
        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,CancellationToken cancellationToken=default)
        {
            Calls++;
            Check.That(instruction.Contains("characterDetails") && instruction.Contains("communication"),
                "existing dossier call requests both explicit identity and communication observations");
            var p = JsonSerializer.SerializeToElement(input).GetProperty("people")[0];
            var cue = p.GetProperty("observations")[0].GetProperty("evidence").GetString();
            var person = new
            {
                id = p.GetProperty("id").GetString(), motivation="", profile="", phases = Array.Empty<object>(),
                characterDetails = new[] { new {label="Chorus", value="Third Chorus", cue}, new {label="Age", value="32", cue} },
                communication = new[] { new {speaks=new[]{"Aurora"}, cue}, new {speaks=new[]{"Ember"}, cue}, new {speaks=Array.Empty<string>(), cue} }
            };
            return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(new { people = new[]{person} }));
        }
    }
}
