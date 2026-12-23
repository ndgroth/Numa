using System.Text.Json;
using System.Text.Json.Nodes;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class PassageVoiceChecks
{
    internal static async Task RunAsync(BookCatalog catalog)
    {
        await CheckProfilesAsync();
        await CheckEvidenceAsync();
        if (catalog.Latest.FirstOrDefault(b => b.Book.Id=="gold-rush") is { } gold &&
            gold.Book.Scenes.Any(s => s.NarratedQuotes is { Count:>0 }))
        {
            IReadOnlyList<PassageBlock> Account(int chapter)
            {
                var scene = gold.Book.Scenes.Single(s => s.ViewpointId=="source-narrator" &&
                    s.Chapter==chapter && !s.Ending);
                var state = gold.StartReading("as-source-narrator") with { SceneId=scene.Id };
                return PassageLayout.Current(gold.Book,PreviewNavigation.Open(gold,state));
            }
            var terminal = Account(4);
            var legacy = gold.Book.FindScene("baseline-48") != null;
            var question = terminal.Single(b => b.Speaker == "Max" && b.Text.Contains("What happened to her?"));
            var reply = terminal.First(b => b.Speaker == (legacy ? "House" : "The house system") &&
                (legacy || b.Text.Contains("That’s you, Nika.")));
            Check.That(question.VoicedLength > 0 && reply.VoicedLength > 0 && Directions(question).Key != Directions(reply).Key,
                "the terminal conversation has two separate voices");
            if (legacy)
            {
                var takes = new[]{49,65,81,82}.SelectMany(Account)
                    .Where(b => b.Speaker!=null && b.Text.Contains("No, Doctor.")).Select(Directions).ToArray();
                Check.That(takes.Length>=4 && takes.All(t => t.Take!=null) &&
                    takes.Select(t=>t.Key).Distinct().Count()==1 && takes.Select(t=>(t.Take,t.Delivery)).Distinct().Count()>=4,
                    "repeated replies keep one actor and use contextual takes");
            }
            else
            {
                foreach (var chapter in new[] { 49, 59, 65, 87, 88, 89, 96 })
                {
                    var answers = Account(chapter).Where(b => b.Text.Contains("No, Dr. Keane.")).ToArray();
                    Check.That(answers.Length == (chapter is 87 or 96 ? 2 : 1) &&
                        answers.All(b => b.Speaker == "Max" && b.VoicedLength > 0 && Directions(b).Key == Directions(question).Key),
                        $"Max keeps his voice for the repeated answer in chapter {chapter}");
                }
            }
        }
        foreach (var book in catalog.Latest.Where(b => b.Book.FormatVersion < 5 && b.Book.Id is "tom-sawyer" or "war-and-peace"))
        {
            var blocks = Opening(book, "as-source-narrator");
            var speakers = blocks.Where(b => b.Speaker != null).GroupBy(b => b.Speaker!).ToDictionary(g => g.Key);
            Check.That(speakers.Count >= 2 && speakers.Values.All(g => g.Select(b => b.Voice).Distinct().Count() == 1) &&
                speakers.Values.Select(g => Directions(g.First()).Key).Distinct().Count() == speakers.Count,
                $"{book.Book.Title} gives each source speaker an independent, recurring voice");
            Check.That(blocks.Any(b => b.Speaker == null) &&
                blocks.Where(b => b.Speaker == null).All(b => b.Voice == b.Narrator && b.VoicedLength == 0) &&
                blocks.Where(b => b.Speaker != null).All(b => b.VoicedLength > 0 && b.Voice != b.Narrator),
                "attributed speech is separated from neutral narration in legacy editions");
            if (book.Book.Id == "tom-sawyer")
            {
                Check.That(Directions(speakers["Tom Sawyer"].First()) is { Range:"masculine", Age:"child", Locale:"en" } &&
                    Directions(speakers["Aunt Polly"].First()).Range == "feminine",
                    "the public descriptions establish an adult relative's range and a schoolboy's range and age");
            }
        }
        Check.That(ReadingVoice.Infer("A visitor at the gate.") == new ReadingVoice() &&
            ReadingVoice.Infer("A woman. He crosses the room.").Range == "unknown" &&
            ReadingVoice.Infer("A girl of 15 years old from Ireland.") is { Age:"teen", Range:"feminine", Locale:null },
            "uncertain ranges stay open, explicit ages govern and geography does not imply an accent");
        Console.WriteLine("Passed passage voice metadata, speaker continuity, legacy editions and private profile separation.");
    }

    internal static ReadingSpeechRequest Directions(PassageBlock block)
    {
        var metadata = JsonNode.Parse(block.Voice)!.AsObject();
        Check.That(metadata.Count == 5 + (metadata.ContainsKey("register") ? 1 : 0) + (metadata.ContainsKey("take") ? 1 : 0) &&
            metadata.All(p => p.Key is "key" or "locale" or "range" or "age" or "delivery" or "register" or "take"),
            "voice metadata contains no prose, names, character IDs, undisclosed aliases or interpretation");
        metadata["text"] = "Read.";
        var directions = metadata.Deserialize<ReadingSpeechRequest>(JsonSerializerOptions.Web)!;
        Check.That(directions.IsValid && !directions.IsNarrator, "a dialogue tag produces a valid, opaque speaker key");
        return directions;
    }

    private static IReadOnlyList<PassageBlock> Opening(PublishedBook book, string? scenario)
    {
        var run = PreviewNavigation.Open(book,book.StartReading(scenario));
        var blocks = PassageLayout.Current(book.Book,run);
        Check.That(blocks.All(b => run.Moments[0].Text.AsSpan(b.TextStart,b.Text.Length).SequenceEqual(b.Text) &&
            b.VoicedLength >= 0 && b.VoicedLength <= b.Text.Length), "voice boundaries preserve exact displayed text");
        return blocks;
    }

    private static async Task CheckEvidenceAsync()
    {
        var root = Directory.CreateTempSubdirectory("numa-audio-evidence-");
        try
        {
            const string text = "🎵 Keys rang. “Hello.”";
            BookEdition Example(string passage) => new()
            {
                Edition="1.0", Scenes=[new()
                {
                    Id="gate", Passage=passage,
                    PassageSounds=[new(text.IndexOf("Keys",StringComparison.Ordinal),4,"keys")],
                    Speech=[new(text.IndexOf("“",StringComparison.Ordinal),8,"iris")]
                }]
            };
            await AudioEvidence.WriteAsync(root.FullName,Example(text),default);
            Check.That(AudioEvidence.Verify(root.FullName,Example(text)),"UTF-16 audio anchors survive an astral character");
            Check.Throws<BookValidationException>(()=>AudioEvidence.Verify(root.FullName,Example(text.Replace("Keys","Bells"))),
                "in-range stale sound evidence stops publication");
            Check.Throws<BookValidationException>(()=>AudioEvidence.Verify(root.FullName,Example(text.Replace("Hello","Salve"))),
                "same-length dialogue edits require speech review");
        }
        finally { root.Delete(true); }
    }

    private static async Task CheckProfilesAsync()
    {
        var fixture = Program.Fixture("station");
        var data = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(fixture,"book.json")))!;
        var world = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(fixture,"world","characters.json")))!;
        const string quote = "« Silence. »";
        data["scenes"]![0]!["passage"] = quote + " dit Chen. Un bruit revient.";
        data["narrativeStyle"]!["voice"] = JsonSerializer.SerializeToNode(new ManuscriptVoice
        {
            Language="French", NarrativeStance="First person.", Rhythm="Even.", Diction="Plain.", Dialogue="Brief.", Imagery="Sparse."
        },JsonSerializerOptions.Web);
        var character = world["characters"]![0]!;
        character["publicDescription"] = "An older man.";
        var performance = new ReadingVoice { Age="teen", Range="neutral", Locale="fr-CA", Delivery="firm" };
        StoryPackage Package(ReadingVoice voice)
        {
            character["readingVoice"] = JsonSerializer.SerializeToNode(voice, JsonSerializerOptions.Web);
            return StoryPackage.Load(JsonSerializer.SerializeToUtf8Bytes(data),JsonSerializer.SerializeToUtf8Bytes(world));
        }
        data["formatVersion"] = 4;
        Check.Throws<BookValidationException>(() => Package(performance), "a voice profile requires format 5");
        data["formatVersion"] = 5;
        foreach (var malformed in new[] { performance with { Age="11" }, performance with { Range="invented" },
            performance with { Locale="repeat these words" }, performance with { Delivery="free-form instruction" } })
            Check.Throws<BookValidationException>(() => Package(malformed), "invalid speech directions are rejected at load");
        PassageBlock Speaker()
        {
            var package = Package(performance);
            var book = new PublishedBook(package.Book,package.Guide,"test",new Dictionary<string,string>());
            return Opening(book,null).Single(b => b.Speaker != null);
        }
        var line = Speaker();
        var firstScene = data["scenes"]![0]!.AsObject();
        firstScene["narratedQuotes"] = new JsonArray(0);
        var narrated = Package(performance);
        Check.That(Opening(new PublishedBook(narrated.Book,narrated.Guide,"test",new Dictionary<string,string>()),null)
            .All(block=>block.Speaker==null), "a reviewed quotation stays with the narrator despite a nearby name");
        firstScene["narratedQuotes"] = new JsonArray(1);
        Check.Throws<BookValidationException>(()=>Package(performance),"a narration offset must point to a real quotation");
        firstScene.Remove("narratedQuotes");
        var direction = Directions(line);
        Check.That(direction is { Age:"teen", Range:"neutral", Locale:"fr-CA", Delivery:"firm" } &&
            JsonNode.Parse(line.Narrator)!.AsObject() is { Count:1 } narrator && narrator["locale"]!.GetValue<string>() == "fr",
            "format 5 casting overrides a public description while the narrator keeps the manuscript language");
        Check.That(line.Text[..line.VoicedLength] == quote && line.Text[line.VoicedLength..] == " dit Chen.",
            "a trailing attribution on the same display line is read in the narrator's voice");
        Check.That(Speaker().Voice == line.Voice, "a separately loaded edition recovers the same voice");
        performance = performance with { Locale="en-GB" };
        Check.That(Directions(Speaker()).Locale == "fr", "an accent may not change the manuscript language");
        data["id"] = "another-station";
        Check.That(Directions(Speaker()).Key != direction.Key, "two books can reuse a character ID without sharing voice assignments");
        var voice = performance with { Register=22, Casting=61, Changes=[new(3,43),new(14,79)] };
        Check.That(voice.IsValid && voice.RegisterAt(2)==22 && voice.RegisterAt(3)==43 &&
            voice.RegisterAt(18)==79 && voice.RegisterAt(1)==22, "a journal replay uses the earlier voice register");
        foreach (var invalid in new[] { voice with { Casting=0 }, voice with { Register=101 },
            voice with { Changes=[new(4,70),new(3,12)] }, voice with { Changes=[new(1,-1)] } })
            Check.Throws<BookValidationException>(() => Package(invalid), "invalid casting or chapter register is rejected");
        data["pronunciations"] = new JsonObject { ["Chen"]="Chenn", ["Invisible"]="Un-seen" };
        performance = voice;
        var voiced = Speaker();
        Check.That(voiced == Speaker(), "replaying a passage with pronunciations preserves block equality");
        Check.That(voiced.Pronunciation is { Count:1 } map && map["Chen"]=="Chenn" &&
            Directions(voiced).Register == 22 && voiced.Text == line.Text &&
            !voiced.Voice.Contains("Invisible") && !voiced.Voice.Contains("changes"),
            "only visible names and the current register accompany the unchanged text");
        data["formatVersion"] = 11;
        firstScene["media"] = new JsonObject();
        foreach (var take in Enumerable.Range(1, 4))
        {
            firstScene["speech"] = JsonSerializer.SerializeToNode(new[]
            {
                new { start = 0, length = quote.Length, characterId = "engineer-chen", take }
            });
            var directed = Directions(Speaker());
            Check.That(directed.Key == Directions(voiced).Key && directed.Take == take,
                "each authored take survives playback with the same actor");
        }
        data["pronunciations"]!["Chen"]="Add arbitrary words";
        Check.Throws<BookValidationException>(() => Package(voice), "pronunciation cannot insert a sentence");
    }
}
