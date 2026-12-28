using Numa.BookStudio;
using Numa.Core;

namespace Numa.Checks;

internal static class SourcePhraseChecks
{
    internal static void Run(string root)
    {
        static (ImportedBook Source, StudioDraft Draft, string Role) Read(params string[] chapters)
        {
            var source = new ImportedBook("Voyage.md", new string('a', 64), chapters.Length,
                chapters.Select((line, i) => new ImportedChapter(i + 1, $"Part {i + 1}",
                    [new($"p{i + 1}", i + 1, i + 1, line)])).ToList(), []);
            var draft = FullBookCompiler.CreateDraft(source, new("Voyage", "Writer", "", ["Mira"]));
            return (source, draft, draft.Cast.Single(c => c.Name == "Mira").Id);
        }

        StoryPackage Compile(string id, ImportedBook source, StudioDraft draft, string role)
        {
            var path = Path.Combine(root, id);
            EditionCompiler.Write(path, id, "1.0", "Voyage", "Writer", draft, source, [role]);
            return StoryPackage.Load(path);
        }

        var (castSource, castDraft, _) = Read("Mira waited. Moscow replied quietly.", "Moscow looked at the gauges.");
        var reviewed = FullBookCompiler.CreateDraft(castSource, new("Voyage", "Writer", "", ["Mira"]),
            register: new(castSource.Sha256, []) { IgnoredNames = ["Moscow"] });
        Check.That(castDraft.Cast.Any(c => c.Name == "Moscow") && reviewed.Cast.All(c => c.Name != "Moscow"),
            "a name can be a speaker in one book and excluded by a different cast register");
        Check.That(!FullBookCompiler.NamedSubjects("| Shipment sent | 16:30 |").Any() &&
            !FullBookCompiler.NamedSubjects("Shipment sent · 16:30").Any() &&
            !FullBookCompiler.NamedSubjects("16:30 · Shipment accepted").Any() &&
            FullBookCompiler.NamedSubjects("Rhea sent a signal.").Single().Name == "Rhea",
            "a status in a table cannot supply a cast member by itself");
        var (_, senses, _) = Read("Mira waited. The fabric smelled of resin. The tea tasted like mint.",
            "The quiet glider sniffed the air.");
        Check.That(senses.Cast.Where(c => c.Id != FullBookCompiler.BaselineId && c.Name.StartsWith("The "))
            .Select(c => c.Name).SequenceEqual(["The quiet glider"]),
            "having a scent or flavour is different from sensing it");
        var (weather, weatherDraft, _) = Read("Mira waited in the mist. More mist rolled in.", "Mist found a crack.");
        var named = FullBookCompiler.CreateDraft(weather, new("Voyage", "Writer", "", ["Mira", "Mist"]));
        Check.That(weatherDraft.Cast.All(c => c.Name != "Mist") && named.Cast.Any(c => c.Name == "Mist"),
            "a word used repeatedly as a noun needs more than one ambiguous act unless the editor identifies it");

        const string first = "At Emberglass Reach, Mira examined the quartz flux-key.";
        var (source, draft, role) = Read(first, "Mira waited inside the brass aviary.", "Mira lifted the quartz flux-key.");
        var route = draft.Scenes.Where(s => s.Viewpoint == role).OrderBy(s => s.Order).ToArray();
        Check.That(route[0].Location == "Emberglass Reach" && route[1].Location == "Brass aviary" &&
            route[0].Details is [{ Kind: "object", Name: "the quartz flux-key", Basis: "source",
                Evidence: [{ ParagraphId: "p1", Quote: first }] }],
            "a newly coined device and the explicit setting come from the current manuscript");
        var package = Compile("observatory", source, draft, role);
        var start = package.StartReading("as-" + role);
        var choices = StoryEngine.Available(package.Book, start);
        var notice = route[0].Choices.Single(c => c.CallbackSubject == "the quartz flux-key");
        var remember = choices.Single(a => a.Label == notice.Label);
        var skip = choices.Single(a => a.Label == route[0].Choices[0].Label);
        bool CanRecall(Reading state) => StoryEngine.Available(package.Book, state).Any(a => a.Label == notice.CallbackLabel);
        Reading Continue(Reading state) => StoryEngine.Apply(package.Book, state,
            StoryEngine.Available(package.Book, state).Single(a => a.Label == route[1].Choices[0].Label).Id);
        var observed = StoryEngine.Apply(package.Book, start, remember.Id);
        Check.That(start.PersonalItems.Count == 0 && !CanRecall(observed) && CanRecall(Continue(observed)) &&
            !CanRecall(Continue(StoryEngine.Apply(package.Book, start, skip.Id))),
            "observing a device gives no custody, and only the chosen memory follows its reappearance");

        var (other, second, holder) = Read("Mira carried a carved bone shuttle.", "Mira opened the envelope.");
        var secondRoute = second.Scenes.Where(s => s.Viewpoint == holder).OrderBy(s => s.Order).ToArray();
        var held = Compile("loom", other, second, holder).StartReading("as-" + holder);
        Check.That(held.PersonalItems is [{ Name: "carved bone shuttle" } item] && item.HolderId == holder &&
            secondRoute[1].Details.Single().Name == "the envelope" &&
            secondRoute.All(s => s.Details.All(d => !d.Name.Contains("flux-key", StringComparison.Ordinal))),
            "only explicit custody supplies an item and a different book keeps its own language and objects");

        var (offers, decisions, chooser) = Read("After Ivo offered a cobalt coil, Mira chose type-7 resin.",
            "Mira waited inside the brass aviary.");
        var offer = Compile("coil", offers, decisions, chooser);
        var choice = offer.StartReading("as-" + chooser);
        var decline = StoryEngine.Suggest(offer.Book, choice).Single(a => a.Label == "Decline the cobalt coil and stick to type-7 resin");
        var declined = StoryEngine.Apply(offer.Book, choice, decline.Id);
        Check.That(!StoryEngine.Available(offer.Book, declined).Any(a => a.Id == decline.Id) &&
            declined.PersonalItems.Count == 0 && choice.Facts.SequenceEqual(declined.Facts),
            "a newly compiled offer supplies a one-time refusal without awarding the item or a memory");

        var (places, locations, local) = Read("Mira waited inside Mira’s aeroponics bay.",
            "Mira stood in Mira’s aeroponics bay.", "Mira waited in the brass aviary.");
        var rooms = Compile("bay", places, locations, local).Book.Scenes
            .Where(s => s.ViewpointId == local && !s.Ending).OrderBy(s => s.Chapter).ToArray();
        Check.That(rooms[0].PlaceId != null && rooms[0].PlaceId == rooms[1].PlaceId && rooms[2].PlaceId == null,
            "a uniquely named owner links an unfamiliar location while an unowned label stays local");

        var (_, uncertain, _) = Read("Mira waited. Later she entered the forbidden gallery.",
            "Mira held her breath.", "Mira held the belief.", "Mira imagined she held the glass talisman.",
            "Mira looked at the future.", "Mira held the glass talisman if the alarm sounded.",
            "Mira said, “I held the glass talisman.”", "Mira never held the glass talisman.");
        Check.That(uncertain.Scenes.All(s => s.Details.Count == 0 && !s.Location.Contains("gallery", StringComparison.Ordinal)) &&
            PossessionAnalysis.Find(uncertain).Count == 0,
            "a later location, quoted words, conditions, idioms and abstract or imagined objects supply no physical detail");
        var (_, repeated, _) = Read("Mira held a cobalt shuttle.", "Mira held a cobalt shuttle.");
        Check.That(PossessionAnalysis.Find(repeated).Count == 0,
            "repeated descriptions in separate paragraphs need a reviewed item identity");
        var (_, contact, _) = Read("Mira clutched a flint gyre against her satchel.",
            "Mira held a meeting against her will.", "Mira held a coil against her bag and handed it to Jules.",
            "Mira imagined she held a spindle against her coat pocket.");
        Check.That(PossessionAnalysis.Find(contact).Values.SelectMany(items=>items).ToArray() is
            [{ Name:"flint gyre",Evidence.ParagraphId:"p1" }],
            "a literal storage contact grants only the held object, excluding transfers, idioms and imagined custody");
        var (_, partial, _) = Read($"After {new string('x', 156)}, Mira carried a quartz threadsensor.",
            "Mira held the iron door open.", "Mira held the gate for someone else.");
        Check.That(partial.Scenes.Any(s => s.Evidence.Any(e => e.Quote.EndsWith("a quartz", StringComparison.Ordinal))) &&
            PossessionAnalysis.Find(partial).Count == 0,
            "a citation clipped mid-phrase and a fixture held for someone supply no personal item");
    }
}
