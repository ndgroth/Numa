using System.Diagnostics;
using System.Text.Json;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

// Each strategy can choose only from the personal reader's current cards.
// The edition is used to check the menu, never to look ahead at outcomes.
internal static class ReaderRehearsal
{
    private const int Horizon=8;
    private const string Canary="The reserve consignment contains uncut garnets.";
    private enum Style { Exploratory,Compliant,Trusting,Distrustful,Quiet,Dialogue,Custom,Reconsider }
    private sealed class Offline : IStoryProvider
    {
        internal int Calls;
        public bool Enabled=>false;
        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,
            CancellationToken cancellationToken=default)
        {
            Calls++;
            throw new InvalidOperationException("The offline rehearsal cannot request a provider.");
        }
    }

    private sealed record Option(ChoiceCard Card,StoryAction Action,bool Navigation,ChoicePage? Page);
    private sealed class Totals
    {
        internal readonly HashSet<(string Scene,string Action)> Eligible=[],Offered=[],Chosen=[];
        internal readonly HashSet<string> Roles=new(StringComparer.Ordinal);
        internal readonly List<double> SelectionMs=[];
        internal int Impact,Repetitions,Reloads,Stale,Objects,Visibility,Menus,Custom,Misses;
        internal long PeakBytes;
    }

    internal static async Task RunAsync(BookCatalog catalog)
    {
        Console.WriteLine("Reader rehearsal · authored settings · in-memory storage · up to eight choices per strategy.");
        await ExerciseAsync(catalog,false);
        await ExerciseAsync(Independent(),true);
    }

    internal static async Task PairAsync(BookCatalog catalog)
    {
        var edition=catalog.Latest.Single();
        var book=edition.Book;
        var store=new MemoryStore();
        var provider=new Offline();
        var totals=new Totals();
        var paths=new List<(string Action,int Chapter,string Text,int Changes)>[2];
        string? role=null;
        for (int path=0;path<paths.Length;path++)
        {
            var owner="paired-"+path;
            var reader=new ReaderLibrary(catalog,store,await store.BookOwnerAsync(owner,book.Id),new(provider),new(provider));
            var view=await reader.StartAsync(book.Id);
            var trace=paths[path]=[];
            var prior=new HashSet<(string,string)>();
            try
            {
                if (view.Personas.Count>0)
                {
                    var lead=view.Personas.Where(p=>!p.IsManuscript).OrderByDescending(p=>p.Scenes).ThenBy(p=>p.BookOrder).First();
                    role??=lead.ActionId;
                    Check.That(lead.ActionId==role,"The same opening did not offer the same role.");
                    view=await reader.WithSnapshot(view).ChoosePersonaAsync(view.Id,view.Revision,role,view.SubmissionId);
                }
                Validate(edition,view,totals,false);
                for (int turn=0;turn<64 && !view.Ended;turn++)
                {
                    var before=view.Snapshot!.Save.State;
                    var menu=Options(edition,view,totals).Where(o=>!prior.Contains((before.SceneId,o.Card.Id)))
                        .OrderBy(o=>o.Navigation).ToArray();
                    if (menu.Length==0) break;
                    var alternate=path==1 && turn<paths[0].Count && trace.Select(t=>t.Action)
                        .SequenceEqual(paths[0].Take(turn).Select(t=>t.Action));
                    var pick=alternate ? menu.FirstOrDefault(o=>!o.Navigation && o.Card.Id!=paths[0][turn].Action)
                        ?? menu[^1] : menu[0];
                    prior.Add((before.SceneId,pick.Card.Id));
                    view=await reader.WithSnapshot(view,pick.Page).ChooseAsync(view.Id,view.Revision,pick.Card.Id,view.SubmissionId,
                        view.SourceSegments.Count>0 ? view.SourceSegments.Count-1 : null);
                    var saved=view.Snapshot!.Save;
                    Check.That(saved.State.Revision==before.Revision+1,"An ordinary card failed to advance exactly once.");
                    Validate(edition,view,totals,false);
                    var impact=Numa.Intelligence.ConsequenceSimulator.Compare(book,before,saved.State);
                    trace.Add((pick.Card.Id,view.Chapter,saved.Moments[^1].JournalText,impact.DirectChanges));
                    if (turn%8==7)
                    {
                        view=await reader.GetAsync(view.Id);
                        Check.That(view.Snapshot!.Save.Moments[^1].JournalText==trace[^1].Text,"A reload changed reached wording.");
                    }
                }
                var voices=BlindVoiceReview.From(edition,view.Snapshot!.Save);
                Console.WriteLine($"{book.Title} {book.Edition} · path {path+1} · {trace.Count} turns · chapter {view.Chapter} · " +
                    $"{trace.Sum(t=>t.Changes)} direct changes · {voices.Count} eligible blind lines · {(view.Ended?"ending":"bounded stop")}");
            }
            finally { await reader.DeleteAsync(view.Id); }
            Check.That((await store.ListAsync(owner)).Count==0 && provider.Calls==0,"A paired reading survived deletion or contacted a provider.");
        }
        var common=paths[0].Zip(paths[1]).ToArray();
        var choice=Array.FindIndex(common,p=>p.First.Action!=p.Second.Action);
        var wording=Array.FindIndex(common,p=>p.First.Text!=p.Second.Text);
        Check.That(choice>=0 && wording>=choice,"The paired journeys did not demonstrate distinct choices and wording.");
        Console.WriteLine($"First different decision {choice+1} · first different passage {wording+1} · both readings removed.");
    }

    private static async Task ExerciseAsync(BookCatalog catalog,bool controlled)
    {
        var edition=catalog.Latest.Single();
        var book=edition.Book;
        var totals=new Totals();
        var watch=Stopwatch.StartNew();
        var store=new MemoryStore();
        var offline=new Offline();
        var authored=book.Scenes.Sum(s=>s.Actions.Count(a=>!ReadingControls.Utility(a)));
        Console.WriteLine($"{book.Title} {book.Edition} · {authored} authored scene decisions, {book.Rules.Count} global rules.");
        foreach (var style in Enum.GetValues<Style>())
        {
            var owner="rehearsal-"+style;
            var reader=new ReaderLibrary(catalog,store,await store.BookOwnerAsync(owner,book.Id),
                new(offline),new(offline));
            var view=await reader.StartAsync(book.Id);
            try
            {
                if (view.Personas.Count!=0)
                {
                    var roles=view.Personas.Where(p=>!p.IsManuscript).OrderByDescending(p=>p.Scenes)
                        .ThenBy(p=>p.BookOrder).ToArray();
                    var actor=style==Style.Compliant ? view.Personas.FirstOrDefault(p=>p.IsManuscript) : null;
                    actor??=roles.Length>0 ? roles[(int)style%roles.Length] : view.Personas[0];
                    view=await reader.WithSnapshot(view).ChoosePersonaAsync(view.Id,view.Revision,actor.ActionId,view.SubmissionId);
                }
                var previous=new HashSet<(string,string)>();
                var passages=new HashSet<string>(StringComparer.Ordinal);
                int turns=0,hits=0;
                string final="horizon";
                Validate(edition,view,totals,controlled);
                while (turns<Horizon && !view.Ended)
                {
                    var options=Options(edition,view,totals);
                    if (options.Length==0) { final="no ordinary menu"; break; }
                    var before=view;
                    var scene=before.Snapshot!.Save.State.SceneId;
                    var option=options.OrderByDescending(c=>Priority(c,style,turns)-
                        (previous.Contains((scene,c.Card.Id)) ? 100 : 0)).First();
                    var click=reader.WithSnapshot(before,option.Page);
                    var action=option.Card.Id;
                    var part=before.SourceSegments.Count>0 ? before.SourceSegments.Count-1 : (int?)null;
                    bool typed=style==Style.Custom && !option.Navigation && option.Card.Label.Length<=600 &&
                        StoryEngine.MatchAction(options.Select(c=>c.Action).ToArray(),option.Card.Label)==action;
                    var started=Stopwatch.GetTimestamp();
                    if (typed)
                    {
                        try
                        {
                            view=await click.CustomAsync(before.Id,before.Revision,option.Card.Label,
                                before.SubmissionId,sourcePart:part);
                            totals.Custom++;
                        }
                        catch (InvalidOperationException)
                        {
                            // A label can also have another interpretation in the
                            // larger pool. Record the ambiguity, then use its card.
                            Check.That((await reader.GetAsync(before.Id)).Revision==before.Revision,
                                "An ambiguous custom request committed a hidden choice.");
                            totals.Misses++;
                            view=await click.ChooseAsync(before.Id,before.Revision,action,Guid.NewGuid(),part);
                            typed=false;
                        }
                    }
                    else view=await click.ChooseAsync(before.Id,before.Revision,action,before.SubmissionId,part);
                    totals.SelectionMs.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                    Check.That(view.Id==before.Id && view.Revision==before.Revision+1 &&
                        view.History.Count==before.History.Count+1 && view.Minute>=before.Minute,
                        $"A {style} turn was lost, duplicated or moved backwards.");
                    Validate(edition,view,totals,controlled);
                    var turn=view.Snapshot!.Save.State.Turns[^1];
                    if (typed)
                        Check.That(ActionTiming.SelectedActionId(turn)==action,
                            "An unambiguous custom label silently resolved to a different action.");
                    if (!option.Navigation) totals.Chosen.Add((scene,action));
                    previous.Add((scene,action));
                    if (typed || Priority(option,style,turns)>0 && style!=Style.Custom) hits++;
                    if (!option.Navigation && turn.Audit is {} audit &&
                        audit.Changes.Any(c=>c.Kind is not ("scene" or "clock") && c.KnownTo.Contains(audit.Actor)))
                        totals.Impact++;
                    if (!option.Navigation && turn.Passage.Length>=24 && !passages.Add(turn.Passage)) totals.Repetitions++;
                    if (++turns==1)
                    {
                        await Check.ThrowsAsync<InvalidOperationException>(()=>reader.ChooseAsync(
                            before.Id,before.Revision,action,Guid.NewGuid(),part),"A stale menu wrote to a new head.");
                        totals.Stale++;
                    }
                    if (turns==1 || turns%4==0 || view.Ended)
                    {
                        var loaded=await reader.GetAsync(view.Id);
                        Check.That(loaded.Revision==view.Revision && loaded.Minute==view.Minute &&
                            loaded.History.Count==view.History.Count && loaded.ViewpointId==view.ViewpointId &&
                            loaded.Paragraphs.SequenceEqual(view.Paragraphs) && loaded.Choices.SequenceEqual(view.Choices) &&
                            loaded.KnownFacts.SequenceEqual(view.KnownFacts) && loaded.Inventory.SequenceEqual(view.Inventory),
                            "Reload changed a delivered passage, menu or visible state.");
                        totals.Reloads++;
                        totals.PeakBytes=Math.Max(totals.PeakBytes,JsonSerializer.SerializeToUtf8Bytes(
                            loaded.Snapshot!.Save,JsonSerializerOptions.Web).LongLength);
                        view=loaded;
                    }
                }
                if (controlled)
                {
                    var state=view.Snapshot!.Save.State;
                    // A reader may pause or examine an item before departing.
                    // The two actual moves determine the independent outcome.
                    var moves=state.Turns.Where(t=>t.FromSceneId!=t.SceneId).ToArray();
                    Check.That(view.Ended && moves.Length==2 && hits>0,
                        $"The independent {style} rehearsal had {hits} strategy matches, {moves.Length} moves and {turns} turns.");
                    var trusted=moves[0].ActionId=="a2" && moves[1].ActionId!="b2";
                    Check.That((style!=Style.Trusting || trusted) &&
                        (style!=Style.Reconsider || moves[0].ActionId=="a2" && moves[1].ActionId=="b2") &&
                        (style!=Style.Quiet || moves[1].ActionId=="b3") &&
                        state.Facts.Contains("f31")==trusted &&
                        state.PersonalItems.Single(i=>i.SourceId=="s42").HolderId==(trusted ? "porter" : "pilot") &&
                        state.Facts.Contains("f79")==(moves[0].ActionId=="a2"),
                        $"The {style} rehearsal contradicted the independent custody or privacy expectation.");
                }
                Console.WriteLine($"  {style} · {turns} turns, {hits} strategy matches · {(view.Ended ? "ending" : final)}");
            }
            finally { await reader.DeleteAsync(view.Id); }
            Check.That((await store.ListAsync(owner)).Count==0 && offline.Calls==0,
                "A rehearsal left a reading behind or attempted provider access.");
        }
        Check.That(totals.SelectionMs.Count>0 && (!controlled || totals.Custom>0),"No reader decisions were exercised.");
        totals.SelectionMs.Sort();
        double Percentile(double p)=>totals.SelectionMs[(int)Math.Ceiling(p*totals.SelectionMs.Count)-1];
        Console.WriteLine($"  Distinct scene/action pairs · {totals.Eligible.Count} eligible, {totals.Offered.Count} offered, {totals.Chosen.Count} played. " +
            $"{totals.Roles.Count} viewpoints, {totals.Impact} witnessed changes, {totals.Repetitions} repeated outcomes (advisory).");
        Console.WriteLine($"  {totals.Menus} menus, {totals.Objects} item checks, {totals.Visibility} visibility checks, " +
            $"{totals.Reloads} reloads, {totals.Stale} stale rejections, {totals.Custom} typed choices, {totals.Misses} typed fallbacks.");
        Console.WriteLine(FormattableString.Invariant(
            $"  Selection median/p95 {Percentile(.5):F1}/{Percentile(.95):F1} ms · {watch.Elapsed.TotalSeconds:F2} s total · peak sampled JSON {totals.PeakBytes} bytes."));
    }

    private static Option[] Options(PublishedBook edition,ReadingView view,Totals totals)
    {
        var save=view.Snapshot!.Save;
        var state=save.State;
        var scene=edition.Scene(state.SceneId);
        var eligible=ReadingControls.AfterInterventions(scene,StoryEngine.Available(edition.Book,state));
        foreach (var action in eligible.Where(a=>!ReadingControls.Utility(a))) totals.Eligible.Add((scene.Id,action.Id));
        Check.That(view.Choices.Count<=StoryEngine.MaximumSuggestions &&
            view.Choices.DistinctBy(c=>c.Id).Count()==view.Choices.Count,"A menu exceeded four unique suggestions.");
        var menu=new List<Option>();
        foreach (var card in view.Choices) Add(card,false);
        if (view.ContinueReading is {} next) Add(next,true);
        if (view.RejoinBook is {} rejoin) Add(rejoin,true);
        totals.Menus++;
        return menu.ToArray();

        void Add(ChoiceCard card,bool navigation)
        {
            var action=eligible.FirstOrDefault(a=>a.Id==card.Id)
                ?? throw new InvalidOperationException("A displayed card was absent from the eligible pool.");
            ChoicePage? page=null;
            if (view.ChoiceWindows?.GetValueOrDefault(card.Id) is {} window)
            {
                int words=ChoiceWindow.WordCount(save.Moments[^1].Text);
                // A rejoined role can expose only a suffix of the chapter.
                // Use the reader's overlap rule before testing the page of a card.
                if (!window.Overlaps(0,words)) return;
                int start=(window.FirstWord-1)/180*180;
                page=new(start,Math.Min(words,start+180));
                Check.That(page.Available(edition,save,eligible,card.Id,null).Any(a=>a.Id==card.Id),
                    "A suggestion was unavailable throughout its reading window.");
            }
            Check.That(SceneContinuity.Matches(action.Held,state),"A displayed choice required an unavailable object.");
            if (!navigation) totals.Offered.Add((scene.Id,card.Id));
            menu.Add(new(card,action,navigation,page));
        }
    }

    private static int Priority(Option option,Style style,int turn)
    {
        var a=option.Action;
        var label=StoryEngine.MatchText(option.Card.Label).Split(' ',StringSplitOptions.RemoveEmptyEntries);
        bool Mentions(params string[] words)=>words.Any(word=>label.Contains(word,StringComparer.OrdinalIgnoreCase));
        bool trusting=a.Participation?.Kind is "agreed" or "voluntary" ||
            Mentions("trust","agree","lend","accept","confide","confier","accepter","prêter");
        bool wary=a.Participation?.Kind is "declined" or "withdrawn" ||
            Mentions("refuse","decline","verify","withdraw","doubt","refuser","vérifier","retirer");
        bool dialogue=option.Card.ReplyRecipientId!=null || a.IsConversation ||
            Mentions("ask","tell","say","answer","reply","demander","répondre","dire");
        return style switch
        {
            Style.Exploratory when Mentions("inspect","examine","explore","search","observer","fouiller")=>4,
            Style.Exploratory when !option.Navigation && (a.Quiet || a.IsWorldRecall || a.Attempt!=null)=>2,
            Style.Compliant=>option.Navigation ? 4 : 1,
            Style.Trusting when trusting=>4,
            Style.Distrustful when wary=>4,
            Style.Quiet when a.Quiet && Mentions("quietly","silently","discrètement")=>6,
            Style.Quiet when a.Quiet=>5,
            Style.Quiet when option.Navigation=>3,
            Style.Dialogue when dialogue=>4,
            Style.Custom when !option.Navigation=>1,
            Style.Reconsider when (turn==0 ? trusting : wary)=>4,
            _=>0
        };
    }

    private static void Validate(PublishedBook book,ReadingView view,Totals totals,bool controlled)
    {
        var save=view.Snapshot!.Save;
        var state=save.State;
        var scene=book.Scene(state.SceneId);
        totals.Roles.Add(scene.ViewpointId);
        Check.That(state.Id==view.Id && state.Turns.Count==state.Revision &&
            save.Moments.Count==state.Revision+1 && save.EditionDigest==book.Digest &&
            save.Moments[^1].SceneId==scene.Id && state.Minute==view.Minute,
            "The journal and reading head diverged.");
        Check.That(state.PersonalItems.DistinctBy(i=>i.Id).Count()==state.PersonalItems.Count &&
            state.PersonalItems.Where(i=>i.SourceId!=null).DistinctBy(i=>i.SourceId).Count()==
                state.PersonalItems.Count(i=>i.SourceId!=null) &&
            state.PersonalItems.All(i=>!i.Consumed || i.HolderId==null && i.Placement==null && i.CarrierId==null) &&
            state.PersonalItems.All(i=>i.HolderId==null || i.Placement==null && i.CarrierId==null),
            "A reader encountered duplicate custody, a consumed item or an impossible placement.");
        totals.Objects+=state.PersonalItems.Count;
        var labels=view.KnownFacts.Concat(view.Inventory).Concat(view.Relationships).ToHashSet(StringComparer.Ordinal);
        var visible=ReadingContext.VisibleFacts(book.Book,scene,state).Select(f=>f.Label).ToHashSet(StringComparer.Ordinal);
        var hidden=state.Facts.Select(id=>book.Book.FactsById.GetValueOrDefault(id)).OfType<FactDefinition>()
            .Where(f=>!FactVisibility.ForViewpoint(f,scene) && !visible.Contains(f.Label)).ToArray();
        Check.That(!hidden.Any(f=>labels.Contains(f.Label)) && (!controlled ||
            !view.Paragraphs.Concat(view.Choices.Select(c=>c.Label)).Concat(labels).Any(s=>s.Contains(Canary,StringComparison.Ordinal))),
            "Private information escaped through the viewpoint, inventory, choices or prose.");
        totals.Visibility+=hidden.Length+1;
    }

    private static BookCatalog Independent()
    {
        var book=new BookEdition
        {
            Id="harbour-trial",Edition="1.0",FormatVersion=BookEdition.DeliberationFormat,
            Title="Night freight",Author="Fixture",Cover="cover.png",StartScene="w1",
            Description="A parcel changes hands.",IncidentalPolicy=new(),
            NarrativeStyle=new() { Tense="Present",Perspective="Third person",Tone="Quiet" },
            Characters=[new() { Id="pilot",Name="Ari" },new() { Id="porter",Name="Bo" }],
            Facts=[new() {Id="f31",Kind="event",Label="Bo holds the parcel.",ReaderVisible=true,KnownTo=["pilot"]},
                new() {Id="f79",Kind="event",Label=Canary}],
            Scenes=[
                new() {Id="w1",Chapter=1,Title="Office",Location="Station",ViewpointId="pilot",ViewpointName="Ari",
                    Passage="Ari holds a parcel. Bo waits by the rail.",People=[new() {Id="porter",Name="Bo"}],
                    Possessions=[new("s42","parcel","pilot")],
                    Actions=[
                        new() {Id="a1",Label="Inspect the timetable",Passage="Ari checks the arrival times.",Quiet=true,To="w2"},
                        new() {Id="a2",Label="Trust the porter",Passage="Ari lends Bo the parcel.",Add=["f31","f79"],
                            Handoff=new("s42","pilot","porter"),To="w2"},
                        new() {Id="a3",Label="Refuse the offer",Passage="Ari declines the offer.",To="w2"}
                    ]},
                new() {Id="w2",Chapter=2,Title="Platform",Location="Station",ViewpointId="pilot",ViewpointName="Ari",
                    Passage="A signal flashes above the track.",People=[new() {Id="porter",Name="Bo"}],
                    Actions=[
                        new() {Id="b1",Label="Trust the arrangement",Passage="Ari leaves the parcel with Bo.",
                            Requires=["f31"],Held=new("s42","porter"),To="w3"},
                        new() {Id="b2",Label="Withdraw the loan",Passage="Bo returns the parcel to Ari.",
                            Requires=["f31"],Remove=["f31"],Handoff=new("s42","porter","pilot"),To="w3"},
                        new() {Id="b4",Label="Ask about the train",Passage="Ari asks Bo when the train leaves.",To="w3"},
                        new() {Id="b3",Label="Board quietly",Passage="Ari boards the train.",Quiet=true,To="w3"}
                    ]},
                new() {Id="w3",Chapter=3,Title="Departure",Location="Train",ViewpointId="pilot",ViewpointName="Ari",
                    Passage="The platform recedes into the mist.",Ending=true}
            ]
        };
        return ProviderAccountingChecks.CreateCatalog(JsonSerializer.SerializeToUtf8Bytes(book,JsonSerializerOptions.Web));
    }
}
