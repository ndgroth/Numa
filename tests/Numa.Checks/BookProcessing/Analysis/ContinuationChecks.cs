using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;
using System.Text.Json;

namespace Numa.Checks;

internal static partial class ContinuationChecks
{
    private static readonly string[] Lines =
    [
        "Tavi looked at the switch for the eastern beacon.",
        "Tavi saw a narrow green stripe in the glass.",
        "Tavi watched the dispatch boat turn east at the signal.",
        "Tavi wrote the eastern arrival in the station log.",
        "Tavi heard the evening bell in the tower."
    ];
    private const string Private = "PRIVATE editorial cause";
    private const string Rewritten = "The space for the eastern arrival was still blank.";
    private static PreparedTurn Turn(string label,string alias,string result) => new(label,[alias],result);
    private static readonly HistoryStory Story = new(Private,"Keep the channel clear",
        Turn("Study the indicator","Read the dial","A black notch marked the centre."),
        Turn("Set aside the plan","Stop planning","The indicator swung back."),
        Turn("Hold the light","Leave the switch down","Tavi covered the switch with one palm."),
        "A warning light blinked against the brass rim.",
        Turn("Cover the lens","Shade the lens","The rim went dark."),
        Turn("Trust the switch","Leave the glass alone","The glass stayed uncovered."),
        "Nothing moved in the eastern channel.",
        new("End the watch","The shutters closed.","Night watch","The keeper turned from the window."),
        new("Keep the lens covered","No light escaped.","The cover","The canvas lay still."),
        new("Align the notch","The rim came level.","Safe bearing","The notch lined up with the edge of the canvas."),
        PursueMinutes:8,RelentMinutes:6);
    private static readonly PreparedTurn Examine = Turn("Examine the stripe","Inspect the green stripe","A hairline crack ran along it.");
    private static readonly PreparedTurn More = Turn("Stay until the bell","Finish the shift","Tavi turned toward the desk.");
    private static readonly CitedEnding Recall = new("Report the crack","The report specified the green stripe.","Fine line",
        "In the last light the crack was barely visible.");

    internal static (ImportedBook Source,StudioDraft Draft,string Actor) CausalBase(bool twoEvents=false)
    {
        string[] lines=[..Lines,"Tavi opened the weather book on the tower desk."];
        if (twoEvents) lines[2]+=" Tavi saw the striped glass crack.";
        var (source,draft,role)=CreateBase(lines);
        return (source,draft with { Threads=[],Literary=draft.Literary! with { Observations=[],Reviews=[] } },role);
    }

    internal static Task<StudioDraft> ExploreAsync(StudioDraft draft,ImportedBook source,string folder) =>
        AlternativeHistories.PrepareAsync(draft,source,new Writer(),folder,null,default);

    internal static async Task<(ImportedBook Source,StudioDraft Draft,string Actor)> FutureBaseAsync(string folder,
        params string[] remaining)
    {
        var (source,draft,role)=CreateBase([..Lines,"Tavi opened the weather book on the tower desk.",..remaining]);
        return (source,await AlternativeHistories.PrepareAsync(draft,source,new Writer(),folder,null,default),role);
    }

    private static (ImportedBook,StudioDraft,string) CreateBase(string[] lines)
    {
        var source=new ImportedBook("Lamp.md",ManuscriptCast.Hash(lines),lines.Length,lines.Select((line,i)=>
            new ImportedChapter(i+1,$"Watch {i+1}",[new($"folio-{i}",i+1,i+1,line)])).ToArray(),[]);
        var proof=lines.Select((line,i)=>new StudioEvidence($"folio-{i}",line)).ToArray();
        ManuscriptThread Link(string id,int a,int b) => new(id,"service","A watch",
            [new(a+1,$"Mark {a}",proof[a]),new(b+1,$"Mark {b}",proof[b])]);
        var first=Link("lamp",0,2);
        var second=Link("arrival",2,3);
        var reading=new LiteraryReading(1,source.Sha256,lines.Length,lines.Length,lines.Sum(s=>s.Length),
            proof.Select((e,i)=>new LiteraryObservation(i+1,e,i==0?"choice":"event","source",
                "An observation.",["Tavi"],"Tavi",3)).ToArray())
        {
            Reviews=[new(first.Id,"arc","Checked",proof[0],proof[2],"consequence",Private),
                     new(second.Id,"arc","Checked",proof[2],proof[3],"consequence",Private)]
        };
        var draft=FullBookCompiler.CreateDraft(source,new("The lamp","Author","1911",["Tavi"])
            { Threads=[first,second] }) with { Literary=reading };
        var role=draft.Cast.Single(p=>p.Name=="Tavi").Id;
        draft=draft with { Scenes=draft.Scenes.Select(s=>s.Viewpoint!=role ? s : s with
        {
            Location="Tower",PlaceId="torch",Title=$"Tower watch {s.Chapter}",
            Passage=lines[s.Chapter-1],Evidence=[proof[s.Chapter-1]], Present=[], Participants=[],
            InterventionAfter=null,InterventionQuote=null,Speech=[],Possessions=[],SituationChanges=null
        }).ToList() };
        return (source,draft,role);
    }

    // Both routes carry identical facts to the same bench. Only the actual
    // sequence of decisions can establish which work was done.
    private static PublishedBook Atelier()
    {
        var book = new BookEdition
        {
            Id = "azur", Edition = "1.3", Title = "La verrière", Author = "Auteur", Cover = "cover.png",
            Description = "Un atelier.", FormatVersion = BookEdition.DeliberationFormat, StartScene = "u6",
            Characters = [new() { Id = "ina", Name = "Ina" }], IncidentalPolicy = new(),
            NarrativeStyle = new() { Tense = "Present", Perspective = "Third", Tone = "Quiet",
                Voice = new() { Language = "fr", NarrativeStance = "Proche", Rhythm = "Lent", Diction = "Simple",
                    Dialogue = "Bref", Imagery = "Verre" } },
            Facts = [
                new() { Id = "p", Kind = "knowledge", Label = "Le bon est valide.", ReaderVisible = true },
                new() { Id = "q", Kind = "knowledge", Label = "La galerie est ouverte.", ReaderVisible = true }],
            Scenes = [
                new() { Id = "u6", Chapter = 1, Title = "Le tracé", Location = "Four", ViewpointId = "ina", ViewpointName = "Ina",
                    Passage = "Ina pose son bon sur le plan de la verrière.", Actions = [
                        new() { Id = "t4", Label = "Tailler le cabochon", Passage = "Ina taille le verre.", Add = ["p"], To = "b3" },
                        new() { Id = "h7", Label = "Laisser le verre brut", Passage = "Ina range la lime.", Add = ["p"], To = "b3" }] },
                new() { Id = "b3", Chapter = 2, Title = "Le plomb", Location = "Banc", ViewpointId = "ina", ViewpointName = "Ina",
                    Passage = "Une baguette de plomb repose près du verre.", Actions = [
                        new() { Id = "a2", Label = "Sertir la pièce", Passage = "Ina rabat le plomb.", Add = ["q"], To = "w5" },
                        new() { Id = "d1", Label = "Reporter le sertissage", Passage = "Le plomb reste à plat.", Add = ["q"], To = "w5" }] },
                new() { Id = "w5", Chapter = 3, Title = "Le jour", Location = "Galerie", ViewpointId = "ina", ViewpointName = "Ina",
                    Passage = "La lumière entre par le toit.\n\nIna aperçoit le mur du fond.", Actions = [
                        new() { Id = "s7", Label = "Annuler le bon", Passage = "Ina déchire son bon.", Requires = ["p"], Remove = ["p"] },
                        new() { Id = "e9", Label = "Fermer la galerie", Passage = "Ina ferme la galerie.", Requires = ["q"], Remove = ["q"] },
                        new() { Id = "l8", Label = "Rentrer", Passage = "Ina rentre.", Forbids = ["q"], To = "y3" },
                        new() { Id = "n4", Label = "Continue as Ina", Passage = "The moment passes.", Requires = ["q"], To = "y3" }] },
                new() { Id = "y3", Chapter = 3, Title = "Fin", Location = "Galerie", ViewpointId = "ina", ViewpointName = "Ina",
                    Ending = true, Passage = "Le soleil se couche." }]
        };
        book.Validate();
        return new(book, new(), new string('A', 64), new Dictionary<string, string>());
    }

    internal static async Task RegisteredAsync()
    {
        var original = Atelier();
        var local = new StoryContinuation("j8", "w5", "Examiner la facette", "Le bord est net.", [new("u6", "t4")]);
        var alternate = new StoryContinuation("k9", "w5", "Exposer le cabochon azuré",
            "La tache bleue monte sur le mur du fond.", [new("u6", "t4"), new("b3", "a2")], "n4", ["p"]);
        byte[] Data(StoryContinuation option, string? digest = null) =>
            JsonSerializer.SerializeToUtf8Bytes(new { version = 1, bookId = original.Book.Id, original.Book.Edition,
                digest = digest ?? original.Digest, choices = new[] { local, option } }, JsonSerializerOptions.Web);
        foreach (var invalid in new[] { Data(alternate, "stale"), Data(alternate, new string('B', 64)),
            Data(alternate with { Finish = "l8" }), Data(alternate with { Id = local.Id }),
            Data(alternate with { After = [new("u6", "a2")] }), Data(alternate with { After = [..alternate.After.Reverse()] }),
            Data(alternate with { Requires = ["absent"] }), "{]"u8.ToArray() })
            Check.Throws<InvalidDataException>(() => ContinuationRegister.Apply(original, invalid),
                "Only a reviewed, ordered chain on the exact edition can extend a closing link.");
        var book = ContinuationRegister.Apply(original, Data(alternate));
        var edition = original with { Book = book };
        var runner = new ReaderTurn(() => null, (b, s, _) => Task.FromResult(MenuComposer.Local(b, s)), (_, _, _) => null);
        Task<SavedRun> Choose(SavedRun from, string? id, string? words = null, ChoicePage? page = null) =>
            runner.AdvanceAsync(edition, from, new(default, from.State.Revision, id, false, null, null), words, page: page);
        static SavedRun Reload(SavedRun run) => JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(run))!;
        IReadOnlyList<StoryAction> Available(SavedRun run) => StoryEngine.Available(book, run.State);
        var state = edition.StartReading(null);
        var start = ReaderTurn.Open(edition, state, MenuComposer.Local(edition, state));
        var first = await Choose(start, "t4");
        var ready = Reload(await Choose(first, "a2"));
        var earned = Available(ready).Single(a => a.IsAlternateEnding);
        Check.That(earned.Id == alternate.Id && earned.ContinuationOf == 2 &&
            ready.Moments[^1].Menu!.Any(c => c.Id == earned.Id && c.Label == alternate.Label) &&
            StoryEngine.Available(original.Book, ready.State).All(a => a.ContinuationOf == null),
            "An ordered history earns a saved choice without altering the underlying publication.");
        Check.Throws<InvalidOperationException>(() => StoryEngine.ApplyResolved(book, ready.State, new()
        {
            Id = earned.Id, Label = earned.Label, To = earned.To, ContinuationOf = earned.ContinuationOf,
            Passage = "Le verre se brise."
        }), "A valid causal receipt cannot authorize a substituted outcome.");

        foreach (var action in new[] { local, alternate })
        {
            var count = ChoiceWindow.WordCount(ready.Moments[^1].Text);
            Check.That(ChoicePage.Project(edition, ready)![action.Id].FirstWord == count,
                "An earned option opens only at the end of the actual displayed passage.");
            await Check.ThrowsAsync<InvalidOperationException>(() => Choose(ready, action.Id, page: new(0, count - 1)),
                "A click on an earlier page cannot use the saved final menu.");
            await Check.ThrowsAsync<InvalidOperationException>(() => Choose(ready, null, action.Label, new(0, count - 1)),
                "Direct typing cannot bypass the current page.");
            var clicked = Reload(await Choose(ready, action.Id, page: new(count - 1, count)));
            var typed = Reload(await Choose(ready, null, action.Label, new(count - 1, count)));
            Check.That(typed.State.Turns[^1].ActionId == clicked.State.Turns[^1].ActionId &&
                typed.State.Turns[^1].ContinuationOf == clicked.State.Turns[^1].ContinuationOf &&
                typed.Moments[^1].Text == clicked.Moments[^1].Text && typed.Moments[^1].Title == action.Label &&
                PassageLayout.VisibleText(edition, typed).Contains(action.Passage, StringComparison.Ordinal),
                "Typed French and a click preserve the same earned decision, causal receipt and visible wording.");
            if (action == local)
            {
                Check.That(typed.State.SceneId == ready.State.SceneId && typed.State.Turns[^1].ContinuationOf == 1 &&
                    !Available(typed).Any(a => a.Id == local.Id) && Available(typed).Any(a => a.Id == alternate.Id),
                    "A local continuation is spent once, independently of the still eligible ending.");
                await Check.ThrowsAsync<InvalidOperationException>(() => Choose(typed, local.Id), "A spent option cannot be replayed.");
                continue;
            }
            var fork = ReaderLibrary.ForkSnapshot(typed, ready.State.Revision);
            var ordinary = await Choose(fork, "n4");
            Check.That(typed.State.SceneId == ordinary.State.SceneId && typed.State.Turns[^1].ContinuationOf == 2 &&
                ordinary.State.Turns[^1].ContinuationOf == null && typed.Moments[^1].Text.EndsWith(ordinary.Moments[^1].Text, StringComparison.Ordinal) &&
                !ordinary.Moments[^1].Text.Contains(action.Passage, StringComparison.Ordinal) && fork.Moments[^1].HasSameSavedMenu(ready.Moments[^1]),
                "The original terminal passage and ordinary route remain intact from the pre-choice fork.");
        }

        var skipped = await Choose(await Choose(ReaderLibrary.ForkSnapshot(ready, 0), "h7"), "a2");
        var partial = await Choose(ReaderLibrary.ForkSnapshot(ready, 1), "d1");
        Check.That(skipped.State.Facts.SequenceEqual(ready.State.Facts) && !Available(skipped).Any(a => a.ContinuationOf != null) &&
            Available(partial).Any(a => a.Id == local.Id), "Matching facts or reaching the same scene cannot replace either decision.");
        var waived = await Choose(ready, "s7");
        var closed = await Choose(ready, "e9");
        var faithful = await Choose(ready, null, "freedom: faithful");
        Check.That(Available(waived).Any(a => a.Id == "n4") && !Available(closed).Any(a => a.Id == "n4") &&
            !Available(faithful).Any(a => a.ContinuationOf != null), "The original link, extra condition and reading mode remain independent.");
        foreach (var blocked in new[] { skipped, partial, waived, closed, faithful })
        {
            Check.That(!Available(blocked).Any(a => a.IsAlternateEnding), "An unearned finish cannot enter the action pool.");
            await Check.ThrowsAsync<InvalidOperationException>(() => Choose(blocked, alternate.Id), "A stale ending ID cannot be submitted.");
            await Check.ThrowsAsync<InvalidOperationException>(() => Choose(blocked, null, alternate.Label),
                "Typing a withheld ending cannot restore its eligibility.");
            Check.Throws<InvalidOperationException>(() => StoryEngine.ApplyResolved(book, blocked.State, earned),
                "A previously eligible action must be revalidated against this reading.");
        }
        Console.WriteLine("Passed registered continuations, French input, pagination, ordinary endings, reloads and revoked branches.");
    }

    internal static async Task RunAsync()
    {
        var temp=Directory.CreateTempSubdirectory("numa-continuation-");
        try
        {
            var (source,draft,role)=CreateBase(Lines);
            var provider=new Writer();
            var initial=await AlternativeHistories.PrepareAsync(draft,source,provider,temp.FullName,null,default);
            Check.That(initial.Histories is {Version:1,Paths.Count:1},"the original shorter route remains readable");
            var prepared=await AlternativeHistories.ContinueAsync(initial,source,provider,temp.FullName,null,default);
            var trail=prepared.Histories!.Paths.Single().Continuation;
            Check.That(trail is { Encounters.Count:3 } && trail.Encounters.Select(e=>e.Treatment)
                .SequenceEqual(["preserve","replace","preserve"]) && trail.Encounters[0].Passage==Lines[1] &&
                trail.Encounters[1].Passage==Rewritten && trail.Encounters[^1].Passage==Lines[4] &&
                prepared.Histories is { Version:2, InvalidContinuations:0 } && provider.Continuations==2,
                "review distinguishes independent evidence from a consequence requiring new prose");
            var cached=await AlternativeHistories.ContinueAsync(initial,source,StudioModelCalls.CacheOnly,temp.FullName,null,default);
            Check.That(cached.Histories!.Paths.Single().Continuation!.Fingerprint==trail!.Fingerprint,
                "continuation and independent review survive an offline resume");
            var moved=prepared with { Scenes=prepared.Scenes.Select(s=>s.Chapter==2 && s.Viewpoint==role ?
                s with { PlaceId="harbour" } : s).ToList() };
            Check.That(AlternativeHistories.Problems(moved,source).Count!=0,
                "an edited physical site cannot inherit approval from the original");
            var changed=prepared with { Histories=prepared.Histories with
            {
                Paths=[prepared.Histories.Paths[0] with { Continuation=trail with { Closing="A substituted ending." } }]
            }};
            Check.That(AlternativeHistories.Problems(changed,source).Count!=0,"unreviewed edits invalidate a continuation");
            foreach(var kind in new[]{"reject","late","rewrite","clock"})
            {
                var refused=await AlternativeHistories.ContinueAsync(initial,source,new Writer(kind),
                    Path.Combine(temp.FullName,kind),null,default);
                Check.That(refused.Histories!.Paths.Single().Continuation==null &&
                    refused.Histories.InvalidContinuations==(kind=="reject"?0:1),
                    "unsafe, out of order or overlong continuation retains the approved short route");
            }
            var directory=Path.Combine(temp.FullName,"edition");
            EditionCompiler.Write(directory,"watch","1.0","The lamp","Author",prepared,source,[role]);
            var package=StoryPackage.Load(directory);
            var book=package.Book;
            var opened=package.StartReading($"as-{role}");
            Reading Choose(Reading state,string text) => EditionPlaytest.Restore(StoryEngine.Apply(book,state,
                StoryEngine.MatchAction(StoryEngine.Available(book,state),text)!));
            var topic=EditionCompiler.HistoryKey(prepared.Histories.Paths.Single());
            var original=opened;
            foreach (var line in Lines.Skip(1))
            {
                var next=StoryEngine.Available(book,original).First(a=>a.Topic!=topic && a.To!=null &&
                    book.FindScene(a.To)?.ViewpointId==role);
                original=StoryEngine.Apply(book,original,next.Id);
                Check.That(book.FindScene(original.SceneId)!.Passage==line,"the untouched route still visits every original passage");
            }
            var firstScene=Choose(Choose(opened,Story.Commit.Label),Story.Pursue.Label);
            Check.That(book.FindScene(firstScene.SceneId)!.Passage==Lines[1],"an independent encounter retains its wording");
            string? earnedId=null;
            foreach (var inspect in new[]{true,false})
            {
                var stage=inspect ? Choose(firstScene,Examine.Aliases[0]) : firstScene;
                if (inspect) Check.That(StoryEngine.Available(book,stage).All(a=>a.Label!=Examine.Label),"one observation per route");
                var hinge=Choose(stage,trail.Encounters[0].Forward.Label);
                Check.That(hinge.Minute==opened.Minute+8,"intervening time is allocated, not charged twice");
                var replaced=Choose(hinge,More.Label);
                Check.That(book.FindScene(replaced.SceneId)!.Passage==Rewritten,"the impossible arrival is absent");
                var last=Choose(Choose(replaced,trail.Encounters[1].Forward.Label),trail.Encounters[2].Forward.Label);
                var recall=StoryEngine.Available(book,last).SingleOrDefault(a=>a.Label==Recall.Label);
                Check.That((recall!=null)==inspect && last.Minute==hinge.Minute+7,"only a saved observation unlocks the extra ending");
                if (inspect)
                {
                    earnedId=recall!.Id;
                    Check.That(book.FindScene(Choose(last,recall.Label).SceneId)!.Passage==Recall.Passage,"the earned ending is playable");
                }
                else Check.Throws<InvalidOperationException>(()=>StoryEngine.Apply(book,last,earnedId!),
                    "a skipped observation cannot be supplied by another reading");
            }
            var report=await EditionPlaytest.RunAsync(package,prepared,source:source);
            await HistoryComparisonChecks.RunAsync(prepared,source,directory,report);
            Check.That(report.Histories is { Continued:1,Verified:1,Preserved:2,Replaced:1,DistinctEndings:5,EarnedRecalls:1 } &&
                !File.ReadAllText(Path.Combine(directory,"book.json")).Contains(Private),
                "the verification separates real play from proposed encounters");
            Console.WriteLine("Passed retained encounters, invalidation, review fallback, extended objectives and five reachable endings.");
        }
        finally { temp.Delete(true); }
    }

    private sealed class Writer(string mode="") : IStoryProvider
    {
        public bool Enabled=>true;
        internal int Continuations;
        public Task<JsonElement?> AskAsync(StoryTask task,string prompt,object input,int maxTokens,CancellationToken token=default)
        {
            var json=JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
            if(prompt.Contains("NUMA_ALTERNATIVE_HISTORY_V1"))
                return Reply(new {story=json.GetProperty("from").GetInt32()==1 ? Story : null});
            if(prompt.Contains("NUMA_ALTERNATIVE_HISTORY_REVIEW_V1"))
                return Reply(new {causal=true,possible=true,localKnowledge=true,distinct=true,compatible=true,language=true});
            Continuations++;
            Check.That(!json.ToString().Contains(Private) && maxTokens<=4096,"private interpretations stay out of continuation prompts");
            if(prompt.Contains("NUMA_HISTORY_CONTINUATION_REVIEW"))
                return Reply(new {independence=true,continuity=mode!="reject",chronology=true,viewpoint=true,choices=true,voice=true});
            Check.That(prompt.Contains("NUMA_HISTORY_CONTINUATION") && json.GetProperty("opportunities").GetArrayLength()==3,
                "three candidate passages are supplied in order");
            return Reply(new {trail=new
            {
                stages=new object[]{
                    new {position=1,forward=Turn("Face the water","Watch the bay","The tide was turning."),investigate=Examine,
                        minutes=mode=="clock"?12:2},
                    new {position=2,title="The ledger",passage=mode=="rewrite"?Lines[3]:Rewritten,
                        forward=Turn("Leave the entry empty","Keep the line blank","Tavi drew a line through the box."),minutes=3},
                    new {position=mode=="late"?1:3,forward=Turn("Listen to the bell","Hear the chime","The last stroke faded."),minutes=4}},
                carryOn=More,closing="The log lay open at the foot of the stairs.",
                settle=new CitedEnding("Finish the entry","Tavi signed at the bottom.","The handover","The tower door clicked shut."),
                recall=Recall
            }});
        }
        private static Task<JsonElement?> Reply(object value)=>Task.FromResult<JsonElement?>(
            JsonSerializer.SerializeToElement(value,JsonSerializerOptions.Web));
    }
}
