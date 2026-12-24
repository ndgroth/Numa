using System.Text.Json;
using System.Text.Json.Nodes;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class AutomaticLiteraryChecks
{
    private const string First = "Tali looked at three short bars carved into the doorpost.";
    private const string Middle = "Tali heard the caretaker call the old carving a ledger.";
    private const string Last = "Tali watched the mason use the cuts to measure a plank.";
    private const string Private = "The editor privately connects the symbol to a hidden measure.";
    private const int ReturnChapter = 58;
    private const string Narrator = FullBookCompiler.BaselineId;

    internal static async Task RunAsync()
    {
        string Text(int n) => n switch
        {
            1 => First,
            2 => "The white wall glowed in the sun.",
            3 => "A little rain fell before breakfast.",
            4 => "The dogs slept by the boats.",
            5 => "The ropes dried before noon.",
            6 => "The waves washed over the sand.",
            10 => Middle,
            57 => "Jori stood on the jetty and looked towards the hills.",
            ReturnChapter => Last,
            _ => $"A barge passed the quay at mile {n}."
        };
        var source = new ImportedBook("Jetty.md","jetty",ReturnChapter,
            Enumerable.Range(1,ReturnChapter).Select(n =>
                new ImportedChapter(n,$"Day {n}",[new($"leaf-{n}",n,n,Text(n))])).ToArray(),[]);
        StudioEvidence Cite(int chapter) => new($"leaf-{chapter}",Text(chapter));
        var thread = new ManuscriptThread("marks","object","Marks on the frame",
            [new(1,"A carving in the wood.",Cite(1)),new(ReturnChapter,"The measure is revealed.",Cite(ReturnChapter))]);
        var review = new DevelopmentReview(thread.Id,"arc",Private,Cite(1),Cite(ReturnChapter),"reinterpretation",Private);
        var claim = new ManuscriptThread("ledger","object","An account of the marks",
            [thread.Beats[0],new(10,"The caretaker offers an explanation.",Cite(10))]);
        var disclosure = new DevelopmentReview(claim.Id,"arc",Private,Cite(1),Cite(10),"disclosure",Private);
        var count = StudioSource.Windows(source).Count();
        var literary = new LiteraryReading(1,source.Sha256,count,count,
            source.Chapters.SelectMany(c => c.Paragraphs).Sum(p => (long)p.Text.Length),
            [
                new(1,Cite(1),"clue","source",Private,["Tali"],"Tali",1),
                new(2,Cite(2),"clue","hypothesis",Private,[],null,3),
                new(3,Cite(3),"event","inference",Private,[],null,3),
                new(4,Cite(4),"choice","proposal",Private,[],null,3),
                new(5,Cite(5),"object","source",Private,[],null,1),
                new(6,Cite(6),"event","source",Private,[],null,3),
                new(10,Cite(10),"belief","source",Private,["Tali"],"Tali",2),
                new(ReturnChapter,Cite(ReturnChapter),"revelation","source",Private,["Tali"],"Tali",3)
            ]) { Reviews = [disclosure,review] };
        var draft = FullBookCompiler.CreateDraft(source,new("The jetty","Writer","",["Tali","Jori"]) { Threads=[claim,thread] })
            with { Literary = literary };
        var observer = draft.Cast.Single(c => c.Name == "Tali").Id;
        var bypass = draft.Cast.Single(c => c.Name == "Jori").Id;
        var directory = Directory.CreateTempSubdirectory("numa-literary-cues-");
        try
        {
            PublishedBook Compile(string folder, StudioDraft input)
            {
                var path = Path.Combine(directory.FullName,folder);
                EditionCompiler.Write(path,"jetty","1.0","The jetty","Writer",input,source,[observer,bypass]);
                return BookCatalog.LoadEditionFolder(path).Edition;
            }
            var book = Compile("reviewed",draft);
            var path = Path.Combine(directory.FullName,"reviewed");
            Check.That(book.Book.FormatVersion == BookEdition.LiteraryFormat &&
                !File.ReadAllText(Path.Combine(path,"book.json")).Contains(Private,StringComparison.Ordinal),
                "literary connections publish no editorial interpretation or private review rationale");
            Scene Chapter(string actor,int n) => book.Book.Scenes.Single(s => !s.Ending && s.ViewpointId == actor && s.Chapter == n);
            Check.That(Enumerable.Range(2,4).All(n => Chapter(Narrator,n).LiteraryCues.Count == 0) &&
                Chapter(Narrator,6).LiteraryCues is [{ Importance:3, Kind:"event" }],
                "only supported details of sufficient importance or verified endpoints become cues");
            foreach (var actor in new[] { Narrator,observer })
            {
                var first = Chapter(actor,1);
                var later = Chapter(actor,ReturnChapter);
                var link = later.LiteraryLinks.Single();
                Check.That(link.EarlierSceneId == first.Id && first.LiteraryCues[link.EarlierCue].Quote == First &&
                    later.LiteraryCues[link.CurrentCue].Quote == Last && link.Relation == "reinterpretation",
                    "the same actor has a pair of literal passages without relying on matching vocabulary");
                await FollowAsync(book,actor,true);
            }
            await FollowAsync(book,bypass,false);
            var withdrawn = Compile("withdrawn",draft with { Threads=[] });
            var refused = Compile("refused",draft with
            {
                Literary=literary with { Reviews=[review with { ThreadId=null, Decision="withhold" }] }
            });
            Check.That(withdrawn.Book.Scenes.Concat(refused.Book.Scenes).All(s => s.LiteraryLinks.Count == 0),
                "a withdrawn arc or refusal cannot survive as an automatic comparison");
            var wrongObserver = Compile("other",draft with
            {
                Literary = literary with
                {
                    Observations = literary.Observations.Select(o => o.Chapter == 1 ?
                        o with { People=["Jori"], Observer="Jori" } : o).ToArray()
                }
            });
            Check.That(wrongObserver.Book.Scenes.Where(s=>s.ViewpointId==observer).All(s=>s.LiteraryLinks.Count==0),
                "another actor's perception is not a memory on this route");
            var quiet = Compile("quiet",draft with
            {
                Threads=[], Literary=literary with { Observations=[literary.Observations[1]], Reviews=[] }
            });
            Check.That(quiet.Book.FormatVersion == BookEdition.SimulationFormat &&
                !File.ReadAllText(Path.Combine(directory.FullName,"quiet","book.json")).Contains("literaryCues",StringComparison.Ordinal),
                "an unconfirmed interpretation alone does not opt an edition into format 31");
            ValidatePackage(path,Chapter(Narrator,1).Id,Chapter(observer,1).Id,
                Chapter(Narrator,6).Id,Chapter(Narrator,ReturnChapter).Id);
        }
        finally { directory.Delete(recursive:true); }
        Console.WriteLine("Passed automatic literary comparisons across 58 sections, isolated routes, reload and format checks.");
    }

    private static async Task FollowAsync(PublishedBook book,string actor,bool expected)
    {
        var scenario = book.Book.Scenarios.Single(s => book.Scene(s.Scene).ViewpointId == actor);
        var run = PreviewNavigation.Open(book,book.StartReading(scenario.Id));
        for (var step=0; step < ReturnChapter && book.Scene(run.State.SceneId).Chapter < ReturnChapter; step++)
        {
            var scene = book.Scene(run.State.SceneId);
            if (scene.Chapter == 10)
            {
                var middle = run.Moments[^1].Connections;
                Check.That(middle is [{ EarlierChapter:1, Earlier:First, Current:Middle, Relation:"disclosure" }] &&
                    !JsonSerializer.Serialize(middle).Contains(Last,StringComparison.Ordinal),
                    "the earlier disclosure is visible without revealing how the same detail will be reinterpreted");
            }
            else Check.That(run.Moments[^1].Connections is not { Count:>0 }, "an unread development is never foreshadowed by a label");
            var next = StoryEngine.Available(book.Book,run.State).Single(a => a.To is { } id &&
                book.Scene(id).Chapter == (actor == Narrator ? scene.Chapter+1 : scene.Chapter == 1 ? 10 : ReturnChapter) &&
                book.Scene(id).ViewpointId == (expected ? actor : Narrator) &&
                (expected ? ReadingControls.Continue(a) : ReadingControls.Rejoin(a)));
            var prior = run.State;
            run = await PreviewNavigation.AdvanceAsync(book,run,next.Id,null,
                () => throw new InvalidOperationException("Imported comparisons must remain offline."),
                sourcePart: SourceReading.FinalPart(book,run));
            if (scene.Chapter == 51) run = Reload(run);
            if (book.Scene(run.State.SceneId).Chapter == ReturnChapter)
            {
                var ordinary = StoryEngine.Apply(book.Book,prior,next.Id);
                Check.That(ordinary.Facts.SequenceEqual(run.State.Facts) && ordinary.Minute == run.State.Minute &&
                    ordinary.CharacterMemories.SequenceEqual(run.State.CharacterMemories),
                    "the comparison introduces no story knowledge, character memory or time change");
            }
        }
        var result = Reload(run);
        if (actor == Narrator)
            Check.That(result.State.Turns[0].ObservedPassage && result.Moments.Count < result.State.Revision &&
                result.Moments.All(m => m.Chapter != 1), "the opening receipt survives preview compaction and a reload");
        var last = result.Moments[^1];
        Check.That(last.Chapter == ReturnChapter && result.State.Directives.All(d => d.Intention == null) &&
            (expected ? last.Connections is [{ EarlierChapter:1, Earlier:First, Current:Last, Relation:"reinterpretation" }] :
                last.Connections is not { Count:>0 }),
            "the comparison requires an actual earlier visit and survives a reload without marking any phrase");
        if (expected)
        {
            var old = Reload(run).State;
            old.Turns[0] = old.Turns[0] with { ObservedPassage=false };
            Check.That(LiteraryMemory.Reviewed(book.Book,old,book.Scene(old.SceneId)).Count == 0,
                "an earlier scene ID without a completed passage receipt does not qualify");
        }

        static SavedRun Reload(SavedRun run) => JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(run))!;
    }

    private static void ValidatePackage(string path,string first,string other,string unlinked,string later)
    {
        var book = JsonNode.Parse(File.ReadAllBytes(Path.Combine(path,"book.json")))!.AsObject();
        var world = File.ReadAllBytes(Path.Combine(path,"world.json"));
        static JsonObject Scene(JsonObject root,string id) =>
            root["scenes"]!.AsArray().Single(s => s!["id"]!.GetValue<string>() == id)!.AsObject();
        JsonObject Link(JsonObject root) => Scene(root,later)["literaryLinks"]![0]!.AsObject();
        StoryPackage Load(JsonObject root) => StoryPackage.Load(JsonSerializer.SerializeToUtf8Bytes(root),world);
        _ = Load(book);
        void Reject(Action<JsonObject> change)
        {
            var altered = book.DeepClone().AsObject();
            change(altered);
            Check.Throws<BookValidationException>(() => Load(altered),"inconsistent literary evidence cannot load");
        }
        Reject(b => b["formatVersion"] = BookEdition.HistoryFormat);
        Reject(b => Scene(b,first)["literaryCues"]![0]!["quote"] = "Text from a different page.");
        Reject(b => Scene(b,first)["literaryCues"]![0]!["importance"] = 4);
        Reject(b => Scene(b,unlinked)["literaryCues"]![0]!["importance"] = 1);
        Reject(b => Scene(b,first)["literaryCues"]![0]!["kind"] = "proposal");
        Reject(b => Scene(b,first)["literaryCues"] = null);
        Reject(b => Link(b)["earlierSceneId"] = other);
        Reject(b => Link(b)["earlierSceneId"] = later);
        Reject(b => Link(b).Remove("currentCue"));
        Reject(b => Link(b)["earlierCue"] = -1);
        Reject(b => Link(b)["currentCue"] = 99);
        Reject(b => Link(b)["relation"] = "unresolved");
        Reject(b => Scene(b,later)["literaryLinks"]!.AsArray().Add(Link(b).DeepClone()));
        var legacy = book.DeepClone().AsObject();
        legacy["formatVersion"] = BookEdition.HistoryFormat;
        foreach (var site in legacy["scenes"]!.AsArray())
        {
            site!.AsObject().Remove("literaryCues");
            site.AsObject().Remove("literaryLinks");
        }
        Check.That(Load(legacy).Book.Scenes.All(s => s.LiteraryCues.Count == 0 && s.LiteraryLinks.Count == 0),
            "legacy editions with no literary projection still load");
    }
}
