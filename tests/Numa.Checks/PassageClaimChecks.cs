using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class PassageClaimChecks
{
    internal static async Task RunAsync()
    {
        await CheckReturnAsync("button", "The Second Key", "red button", "worktable", "The red button still lay on the worktable.");
        await CheckReturnAsync("seal", "The Crossing", "amber seal", "sill", "The amber seal still lay on the sill.");
        await CheckReturnAsync("orbit", "Silent Orbit", "brass gyroscope", "calibration tray",
            "On the calibration tray lay the same brass gyroscope.");
        CheckUncertainPlacements();
        await CheckReviewedPlacementAsync();
    }

    private static async Task CheckReturnAsync(string id, string title, string item, string surface, string claim)
    {
        var first = $"Ruth looked around the room. A {item} lay on the {surface}.";
        var later = $"Ruth returned on Monday. {claim} “Come in,” Ruth said.";
        var source = new ImportedBook(id + ".pdf", id, 2, [
            new(1, "Saturday", [new("saturday", 1, 1, first)]),
            new(2, "Monday", [new("monday", 2, 2, later),new("kettle",2,2,"The kettle clicked.")])], []);
        var draft = FullBookCompiler.CreateDraft(source, new(title, "Author", "", ["Ruth"]));
        var actor = draft.Cast.Single(p => p.Name == "Ruth").Id;
        draft = draft with { Scenes = draft.Scenes.Select(s => s with
        {
            PlaceId = "room", Containers = s.Viewpoint == actor ? ["coat pocket"] : [],
            Surfaces = [surface],
            Details = s.Chapter == 1 && s.Viewpoint == actor
                ? [new("prop", item, $"A {item} lay on the {surface}.", "source", [new("saturday", $"A {item} lay on the {surface}.")])
                    { InitialSurface = surface }]
                : s.Details
        }).ToList() };
        var folder = Directory.CreateTempSubdirectory("numa-claims-");
        try
        {
            EditionCompiler.Write(folder.FullName, id, "1.0", title, "Author", draft, source, [actor]);
            var exploration = new PreparedExploration(new("Listen in the doorway",["listen beside the doorway"],"The room was quiet."),
                new("Listen again",["wait for another sound"],"Nothing else stirred."));
            var marker = new ChapterOpportunity(2,"monday","Notice the doorway","Ruth paused.",
                "The doorway was quiet.","Ruth remembered the doorway.","unspecified",true)
                { Exploration = exploration, InterventionQuote = "“Come in,” Ruth said." };
            SourceOpportunities.Bind(folder.FullName,source,[marker]);
            var catalog = new BookCatalog(folder.FullName);
            var book = catalog.Current(id);
            var join = book.Book.Scenes.Single(s => s.Chapter == 1 && s.ViewpointId == actor)
                .Actions.Single(a => a.Id.StartsWith("rejoin-", StringComparison.Ordinal));
            using var stub = new ProviderStub();
            using var http = new HttpClient(stub);
            var (writer, menus) = ProviderStub.Services(http, false);
            var store = new MemoryStore();
            ReaderLibrary Reader() => new(catalog, store, new TestIdentity("reader-a"), writer, menus);
            var start = await Reader().StartAsync(id, "as-" + actor);
            var branch = await Reader().ForkAsync(start.Id, 0);
            var pickup = await Reader().CustomAsync(branch.Id, branch.Revision, $"put the {item} in my pocket");
            var changed = await Reader().CustomAsync(pickup.Id, (await Reader().GetAsync(pickup.Id)).Revision, join.Label);
            var original = await Reader().CustomAsync(start.Id, (await Reader().GetAsync(start.Id)).Revision, join.Label);
            var held = (await store.GetAsync("reader-a", changed.Id)).Save.State.PersonalItems.Single().HolderId;
            Check.That(held == actor && original.History[^1].Text.Contains(claim) && !changed.History[^1].Text.Contains(claim),
                $"after reload and rejoining Monday, holder={held}; displayed={changed.History[^1].Text}");
            var preview = PreviewNavigation.Open(book, book.StartReading("as-" + actor));
            preview = await PreviewNavigation.AdvanceAsync(book, preview, null, $"put the {item} in my pocket", () => null);
            preview = await PreviewNavigation.AdvanceAsync(book, preview, null, join.Label, () => null);
            Check.That(preview.Moments[^1].Text == changed.History[^1].Text && stub.Calls == 0,
                "Studio and the reader resolve the same source passage without generation");
            Check.That((await Reader().GetAsync(changed.Id)).History[^1].Text == changed.History[^1].Text,
                "replay preserves the exact resolved prose");
            Check.That(changed.SourceSegments[0].AfterParagraph == later.Length &&
                changed.SourceSegments[0].Blocks.Any(b => b.Text.Contains("was gone from the")) &&
                changed.SourceSegments[0].Blocks.Any(b => b.Speaker == "Ruth" && b.Text.Contains("Come in")) &&
                changed.SourceSegments[^1].Blocks.Single().Text == "The kettle clicked.",
                "the source marker stays at its original boundary after the edited span grows");
            var choice = changed.SourceSegments[0].Choices.Single(c => c.Label == "Listen in the doorway");
            var paused = await Reader().InterveneAsync(changed.Id,changed.Revision,later.Length,choice.Id);
            Check.That(paused.History[^2].Text.EndsWith("Ruth said.",StringComparison.Ordinal) &&
                paused.History[^1].Text.Contains("The kettle clicked."),
                "intervening slices the adapted journal and resumes the unconsumed source");
        }
        finally { folder.Delete(true); }
    }

    private const string First = "Une pièce de nacre reposait sur le velours.";
    private const string Claim = "Sur le velours brillait encore le jeton.";
    private const string Absent = "Le velours était nu.";

    private static void CheckUncertainPlacements()
    {
        const string first = "Mira looked down. A lens, a prism, a dial and a feather lay on the sill.";
        const string later = "Mira returned. “Listen. The prism still lay on the sill. I saw it,” she said. " +
            "If the dial remained on the sill, she would see it. The lens remained on the sill. " +
            "The feather still lay on the sill. The feather still lay on the sill.";
        const string elsewhere = "Mira entered a different workshop. The dial remained on the sill.";
        var source = new ImportedBook("workshop.pdf","workshop",3,[
            new(1,"Work",[new("opening",1,1,first)]), new(2,"Return",[new("return",2,2,later)]),
            new(3,"Another workshop",[new("elsewhere",3,3,elsewhere)])],[]);
        var draft = FullBookCompiler.CreateDraft(source,new("The workshop","Author","",["Mira"]));
        var actor = draft.Cast.Single(p => p.Name == "Mira").Id;
        var props = new[] { "lens","prism","dial","feather" }.Select(name =>
            new SceneDetail("prop",name,name,"source",[new("opening",first)]) { InitialSurface="sill",PlacedItemId=name }).ToList();
        draft = draft with { Scenes = draft.Scenes.Select(s => s with
        {
            PlaceId = s.Chapter == 3 ? "other" : "workshop", Surfaces = ["sill"],
            Details = s.Viewpoint != actor ? [] : s.Chapter == 1 ? props : s.Chapter == 2
                ? [new("prop","lens","A different lens.","source",[new("return","The lens remained on the sill.")])
                    { InitialSurface="sill",PlacedItemId="other-lens" }] : []
        }).ToList() };
        var folder = Directory.CreateTempSubdirectory("numa-uncertain-placement-");
        try
        {
            EditionCompiler.Write(folder.FullName,"workshop","1.0","The workshop","Author",draft,source,[actor]);
            Check.That(StoryPackage.Load(folder.FullName).Book.Scenes.All(s => s.LocationClaims.Count == 0),
                "quoted, hypothetical, repeated, ambiguous and other-site assertions stay outside automatic replacements");
        }
        finally { folder.Delete(true); }
    }

    private static async Task CheckReviewedPlacementAsync()
    {
        const string later = "La salle se vidait. " + Claim + " L’horloge sonna midi.";
        var source = new ImportedBook("Musee.pdf","museum",2,[
            new(1,"Le musée",[new("opening",1,1,First)]), new(2,"Le lendemain",[new("return",2,2,later)])],[]);
        CastProfile Person(string id,string name) => new(id,name,[],name,"","",[new("opening",First)]);
        AdaptedScene Episode(int chapter,string actor,string text) =>
            new(chapter,chapter,actor,"Le musée","Paris",text,[],[],
                [new(chapter == 1 ? "opening" : "return",text)],[],[new("Continuer","Le temps passe.","",null,null,"","")])
            {
                PlaceId = actor == "aline" ? "display-case" : "paris",
                WorldPrepared = actor != "aline", Surfaces = actor == "aline" ? ["velours"] : []
            };
        const string narrator = FullBookCompiler.BaselineId;
        var draft = new StudioDraft(new("1911","Paris",["Respecter l’époque."],[],[new("opening",First)]),
            [Person(narrator,"Le livre"),Person("aline","Aline")],
            [Episode(1,narrator,First),Episode(1,"aline",First),Episode(2,narrator,later),Episode(2,"aline","La salle se vidait.")])
            { IncludesCompleteSource = true };
        var temp = Directory.CreateTempSubdirectory("numa-reviewed-placement-");
        try
        {
            var reviewer = new PlacementProvider();
            var cache = Path.Combine(temp.FullName,"cache");
            var prepared = await WorldPreparation.EnrichAsync(draft,source,reviewer,cache);
            await WorldPreparation.EnrichAsync(draft,source,reviewer,cache);
            Check.That(reviewer.Calls == 4 && reviewer.ReviewedAlternative,
                "source-language absence wording shares the existing verified world preparation and review checkpoints");
            var path = Path.Combine(temp.FullName,"edition");
            EditionCompiler.Write(path,"museum","1.0","Le musée","Auteur",prepared,source,["aline"]);
            var catalog = new BookCatalog(path);
            var edition = catalog.Current("museum");
            var first = edition.Book.Scenes.Single(s => s.ViewpointId == "aline" && s.Chapter == 1);
            var baseline = edition.Book.Scenes.Single(s => s.ViewpointId == narrator && s.Chapter == 2 && !s.Ending);
            var bound = baseline.LocationClaims.Single();
            Check.That(bound is { PlaceId:"display-case", ParagraphId:"return", Quote:Claim, Alternative:Absent } &&
                bound.ItemId == first.InitialPlacements.Single().Id && baseline.PlaceId == "paris" && baseline.Passage == later,
                "a verified source claim binds a differently named object in one room of a broader complete-book chapter");
            var store = new MemoryStore();
            using var stub = new ProviderStub();
            using var http = new HttpClient(stub);
            var (writer,menus) = ProviderStub.Services(http,false);
            ReaderLibrary Reader() => new(catalog,store,new TestIdentity("reader-a"),writer,menus);
            var start = await Reader().StartAsync("museum","as-aline");
            var branch = await Reader().ForkAsync(start.Id,0);
            const string take = "pick up the pièce de nacre from the velours";
            var taken = await Reader().CustomAsync(branch.Id,branch.Revision,take);
            var join = first.Actions.Single(a => a.Id.StartsWith("rejoin-",StringComparison.Ordinal)).Label;
            var changed = await Reader().CustomAsync(taken.Id,taken.Revision,join);
            var original = await Reader().CustomAsync(start.Id,start.Revision,join);
            var preview = PreviewNavigation.Open(edition,edition.StartReading("as-aline"));
            preview = await PreviewNavigation.AdvanceAsync(edition,preview,null,take,()=>null);
            preview = await PreviewNavigation.AdvanceAsync(edition,preview,null,join,()=>null);
            Check.That(original.History[^1].Text.EndsWith(later,StringComparison.Ordinal) &&
                changed.History[^1].Text.EndsWith(later.Replace(Claim,Absent,StringComparison.Ordinal),StringComparison.Ordinal) &&
                (await Reader().GetAsync(changed.Id)).History[^1].Text == preview.Moments[^1].Text && stub.Calls == 0,
                "both readers preserve the manuscript's language and adjacent sentences on each branch without generation");
            await Check.ThrowsAsync<InvalidDataException>(() => WorldPreparation.EnrichAsync(draft,source,new PlacementProvider(fabricate:true),
                Path.Combine(temp.FullName,"invalid")),"invented source wording cannot earn a location replacement");
        }
        finally { temp.Delete(true); }
    }

    private sealed class PlacementProvider(bool fabricate = false) : IStoryProvider
    {
        public bool Enabled => true;
        internal int Calls;
        internal bool ReviewedAlternative;
        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,CancellationToken token=default)
        {
            Calls++;
            var data = JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
            if (instruction.Contains("NUMA_WORLD_REVIEW",StringComparison.Ordinal))
            {
                if (data.GetProperty("proposed").GetProperty("scenes")[0].GetProperty("elements")[0].TryGetProperty("whenAbsent",out var text))
                    ReviewedAlternative = instruction.Contains("whenAbsent",StringComparison.Ordinal) && text.GetString() == Absent;
                return Reply(new { accepted=true,reason="" });
            }
            var scene = data.GetProperty("scenes")[0];
            var first = scene.GetProperty("chapter").GetInt32() == 1;
            var identity = first ? "new-token" : data.GetProperty("identities").EnumerateArray()
                .Single(x => x.GetProperty("kind").GetString() == "prop").GetProperty("id").GetString();
            var prop = new { kind="prop", name=first ? "pièce de nacre" : "jeton", description="La nacre est lisse.",
                basis="source", paragraph=first ? "opening" : "return", quote=first ? First : fabricate ? "Phrase inventée." : Claim,
                surface="velours", identity, whenAbsent=first ? null : Absent };
            return Reply(new { scenes=new[]{ new { scene=scene.GetProperty("scene").GetInt32(), elements=new[] { prop } } } });
        }
        private static Task<JsonElement?> Reply(object value) => Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(value));
    }
}
