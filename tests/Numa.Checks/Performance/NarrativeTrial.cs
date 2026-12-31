using System.Diagnostics;
using System.Text.Json;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

// An authored baseline with an independent expectation for each route.
// Neither the expected custody nor the expected text is read from the engine.
internal static class NarrativeTrial
{
    private sealed class Fixture(bool french,int turns)
    {
        internal readonly string Language = french ? "FR" : "EN";
        internal readonly int Turns = turns;
        internal readonly string Private = french ? "Le coffre contient du jade." : "The vault contains jade.";
        internal readonly string Personal = french ? "Nora connaît la combinaison." : "Nora knows the combination.";
        internal readonly string Full = french ? "Il reste quatre rouleaux." : "Four rolls remain.";
        internal readonly string Low = french ? "Il reste un seul rouleau." : "Only one roll remains.";
        internal readonly string Kept = french ? "Nora garde le sceau." : "Nora has the seal.";
        internal readonly string Given = french ? "Rémi porte le sceau." : "Rémi carries the seal.";
        internal readonly string Callback = french ? "Le registre rappelle le prêt du sceau." : "The register recalls the loan of the seal.";
        internal readonly string Settled = french ? "Le prêt est soldé." : "The loan has been settled.";
        internal int ReturnAt => Turns-4;
        internal bool Checkpoint(int index) => index==Turns/2 || index==Turns-5 || index==Turns-3 || index==Turns;
        internal bool Other(int index) => index>=Turns/3 && index<Turns/3+3;
        internal static string SceneId(int index) => $"station-{index}";

        internal PublishedBook Publish()
        {
            var book = new BookEdition
            {
                Id=french ? "entrepot" : "warehouse",Edition="1.0",FormatVersion=BookEdition.DeliberationFormat,
                Title=french ? "Le dépôt" : "The warehouse",Author="Fixture",Cover="cover.png",StartScene=SceneId(0),
                Description=french ? "Un inventaire." : "A stocktake.",IncidentalPolicy=new(),
                NarrativeStyle=new() { Tense="Present",Perspective="Third person",Tone="Quiet",
                    Voice=new() { Language=french ? "French" : "English", NarrativeStance="Close third",
                        Rhythm="Even", Diction="Plain", Dialogue="Direct", Imagery="Spare" } },
                Characters=[new() { Id="clerk",Name="Nora" },new() { Id="porter",Name="Rémi" }],
                Facts=[
                    new() { Id="contents", Kind="event",Label=Private },
                    new() { Id="combination",Kind="event",Label=Personal,ReaderVisible=true,KnownTo=["clerk"] },
                    new() { Id="loan",Kind="event",Label=french ? "Prêt ouvert" : "Open loan",ReaderVisible=true,KnownTo=["clerk"] },
                    new() { Id="settled",Kind="event",Label=Settled,ReaderVisible=true,KnownTo=["clerk"] }
                ],
                Situations=[new("rolls","clerk",french ? "Rouleaux" : "Rolls") { Minimum=0,Maximum=4,InitialValue=4 }]
            };
            for (int i=0;i<=Turns;i++)
            {
                string actor=Other(i) ? "Rémi" : "Nora";
                string next=SceneId(i+1);
                var location=french ? $"Travée {i}" : $"Bay {i}";
                var gate=Checkpoint(i);
                var passage=gate ? $"{Kept}\n\n{Full}" : french ? $"La fiche porte le numéro {i}." : $"The card bears number {i}.";
                var scene=new Scene
                {
                    Id=SceneId(i),Chapter=1+i/5,Location=location,Title=location,ViewpointName=actor,
                    ViewpointId=Other(i) ? "porter" : "clerk",Ending=i==Turns,Passage=passage,
                    People=gate || i==0 || i==ReturnAt ? [new() { Id="porter",Name="Rémi",ObservesActions=true }] : [],
                    Possessions=i==0 ? [new("seal",french ? "sceau" : "seal","clerk")] : [],
                    SituationClaims=gate ? [new("rolls",4,passage.IndexOf(Full,StringComparison.Ordinal),Full,Low)] : [],
                    Arrivals=gate ? [
                        new() { Held=new("seal","porter"),Requires=["loan"],Passage=$"{Given}\n\n{Full}\n\n{Callback}" },
                        new() { Held=new("seal","clerk"),Requires=["settled"],Passage=$"{Kept}\n\n{Full}\n\n{Settled}" }
                    ] : []
                };
                book.Scenes.Add(scene);
                if (scene.Ending) continue;
                scene.Actions.Add(i==0 ? new()
                {
                    Id="lend",Label=french ? "Prêter le sceau" : "Lend the seal",
                    Passage=french ? "Nora prête le sceau à Rémi et utilise trois rouleaux." :
                        "Nora lends Rémi the seal and uses three rolls.",
                    Handoff=new("seal","clerk","porter"),SituationChanges=[new("rolls") { Set=1 }],
                    Add=["loan","contents","combination"],To=next,Minutes=1
                } : i==ReturnAt ? new()
                {
                    Id="return",Label=french ? "Reprendre le sceau" : "Recover the seal",
                    Passage=french ? "Rémi rend le sceau et apporte trois rouleaux." : "Rémi returns the seal and brings three rolls.",
                    Handoff=new("seal","porter","clerk"),Requires=["loan"],Remove=["loan"],Add=["settled"],
                    SituationChanges=[new("rolls") { Set=4 }],To=next,Minutes=1
                } : new()
                {
                    Id="audit",Label=french ? $"Vérifier la fiche {i}" : $"Inspect card {i}",
                    Passage=french ? $"{actor} vérifie la fiche {i}." : $"{actor} checks card {i}.",To=next,Minutes=1
                });
                scene.Actions.Add(new()
                {
                    Id="defer",Label=french ? $"Classer le dossier {i}" : $"File record {i}",
                    Passage=french ? $"{actor} classe le dossier {i}." : $"{actor} files record {i}.",
                    Add=i==0 ? ["contents","combination"] : [],To=next,Minutes=1
                });
            }
            book.Validate();
            return new(book,new(),$"fixture-{Language}-{Turns}",new Dictionary<string,string>());
        }
    }

    private sealed class Route(string owner, bool lend, PublishedBook edition)
    {
        internal readonly string Owner=owner;
        internal readonly bool Lend=lend;
        internal SavedRun Save=Open(edition);
        internal int? Written;
        internal Guid Seal => Save.State.PersonalItems.Single().Id;
        internal Guid Id => Save.State.Id;
    }

    private static SavedRun Open(PublishedBook edition)
    {
        var state=edition.StartReading(null);
        return ReaderTurn.Open(edition,state,MenuComposer.Local(edition,state));
    }

    private static void Verify(Fixture f,PublishedBook edition,Route route,int n,Guid id,Guid seal)
    {
        var save=route.Save;
        var state=save.State;
        var current=save.Moments[^1];
        var here=edition.Scene(state.SceneId);
        var visible=PassageLayout.VisibleText(edition,save);
        string location=$"{f.Language}/{f.Turns} {route.Owner} turn {n}";
        bool loan=route.Lend && n>0 && n<=f.ReturnAt;
        bool settled=route.Lend && n>f.ReturnAt;
        Check.That(state.Id==id && save.EditionDigest==edition.Digest && state.Revision==n &&
            state.Turns.Count==n && save.Moments.Count==n+1 && state.SceneId==Fixture.SceneId(n) &&
            current.SceneId==state.SceneId && state.Minute==n && current.Minute==n &&
            current.ViewpointId==(f.Other(Math.Max(0,n-1)) ? "porter" : "clerk") &&
            here.ViewpointId==(f.Other(n) ? "porter" : "clerk") && here.Ending==(n==f.Turns),
            $"{location} lost chronology, role or reading identity.");
        // The moment attributes the choice to the departing actor. The
        // incoming character receives only their own opening for this turn.
        if (n>0 && f.Other(n-1)!=f.Other(n))
            Check.That(visible.Contains(here.Passage) && !visible.Contains(state.Turns[^1].Passage),
                $"{location} revealed the departing actor's private action.");
        Check.That(state.PersonalItems is [{SourceId:"seal",Consumed:false,Placement:null} item] &&
            item.Id==seal && item.HolderId==(loan ? "porter" : "clerk") &&
            state.Facts.Contains("loan")==loan && state.Facts.Contains("settled")==settled &&
            Situations.Last(state,"rolls")?.Value==(loan ? 1 : 4),
            $"{location} has inconsistent custody, quantity or loan status.");
        var facts=FactVisibility.ForPrompt(edition.Book,here,state).Select(fact=>fact.Label).ToArray();
        Check.That(!facts.Contains(f.Private) && !visible.Contains(f.Private,StringComparison.Ordinal) &&
            state.Facts.Contains("contents")==(n>0) && facts.Contains(f.Personal)==(n>0 && !f.Other(n)) &&
            !visible.Contains(f.Personal,StringComparison.Ordinal),
            $"{location} leaked a private fact or crossed a viewpoint boundary.");
        if (!f.Checkpoint(n)) return;
        string rendered=string.Join("\n",PassageLayout.Current(edition.Book,save).Select(block=>block.Text));
        foreach (var text in new[] { visible,rendered })
            Check.That(text.Contains(f.Given)==loan && text.Contains(f.Kept)!=loan &&
                text.Contains(f.Low)==loan && text.Contains(f.Full)!=loan &&
                text.Contains(f.Callback)==loan && text.Contains(f.Settled)==settled,
                $"{location} contradicted an earlier outcome or omitted its required callback.");
    }

    internal static async Task RunAsync()
    {
        Console.WriteLine("Authored ReaderTurn baseline. In-memory JSON checkpoints. No model or database calls.");
        foreach (var turns in new[] { 100,500 })
            foreach (var french in new[] { false,true }) await TrialAsync(new(french,turns));
    }

    private static async Task TrialAsync(Fixture f)
    {
        var edition=f.Publish();
        var book=edition.Book;
        var store=new MemoryStore();
        var routes=new[] { new Route("left",true,edition), new Route("right",false,edition) };
        var identity=routes.ToDictionary(r=>r.Owner,r=>(r.Id,r.Seal));
        Check.That(routes[0].Id!=routes[1].Id && routes[0].Seal!=routes[1].Seal &&
            StoryEnvironment.French(book)==(f.Language=="FR"),"The fixtures need distinct reading and item identities.");
        var elapsed=new List<double>();
        var checkpoints=new List<double>();
        int callbacks=0, switches=0;
        for (int n=0;n<=f.Turns;n++)
        {
            foreach (var route in routes)
            {
                var (id,seal)=identity[route.Owner];
                Verify(f,edition,route,n,id,seal);
                if (f.Checkpoint(n)) callbacks++;
                if (n%25==0 || f.Checkpoint(n) || n==f.ReturnAt)
                {
                    var t=Stopwatch.GetTimestamp();
                    var frozen=await store.WriteAsync(route.Owner,edition,route.Save,route.Written);
                    route.Written=frozen.Revision;
                    var restored=await store.GetAsync(route.Owner,id);
                    checkpoints.Add(Stopwatch.GetElapsedTime(t).TotalMilliseconds);
                    Check.That(restored.Revision==route.Written && !ReferenceEquals(restored.Save,route.Save) &&
                        JsonSerializer.SerializeToUtf8Bytes(restored.Save).SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(route.Save)),
                        "An in-memory persistence boundary changed a narrative receipt.");
                    route.Save=restored.Save;
                    Verify(f,edition,route,n,id,seal);
                    if (n==f.Turns/2)
                        await Check.ThrowsAsync<KeyNotFoundException>(()=>store.GetAsync(routes.Single(r=>r!=route).Owner,id),
                            "Another reader reopened a paused reading.");
                }
                if (n==f.Turns) continue;
                string action = n==0 ? (route.Lend ? "lend" : "defer") :
                    n==f.ReturnAt ? (route.Lend ? "return" : "defer") : (n%3==0)==route.Lend ? "defer" : "audit";
                var save=route.Save;
                var menu=save.Moments[^1].Menu!;
                var eligible=StoryEngine.Available(book,save.State);
                Check.That(menu is { Count:>0 and <=4 } && menu.Count(c=>c.Id==action)==1 &&
                    eligible.Count(a=>a.Id==action)==1 && (n!=f.ReturnAt ||
                    eligible.Any(a=>a.Id=="return")==route.Lend && menu.Any(c=>c.Id=="return")==route.Lend),
                    $"{f.Language} {route.Owner} turn {n+1} selected an unavailable or unoffered action.");
                var engine=new ReaderTurn(()=>null,(b,s,_)=>Task.FromResult(MenuComposer.Local(b,s)),(_,_,_)=>null);
                var started=Stopwatch.GetTimestamp();
                route.Save=await engine.AdvanceAsync(edition,save,new(Guid.NewGuid(),n,action,false,null,null),null);
                elapsed.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                var turn=route.Save.State.Turns[^1];
                var origin=edition.Scene(save.State.SceneId);
                var selected=origin.Actions.Single(a=>a.Id==action);
                Check.That(turn.Revision==n+1 && turn.FromSceneId==origin.Id && turn.ActionId==action &&
                    turn.Passage==selected.Passage && turn.Offered?.Contains(action)==true &&
                    !origin.Actions.Any(a=>a.Id!=action && route.Save.Moments[^1].Text.Contains(a.Passage)),
                    $"A receipt was omitted or an unchosen outcome was rendered at turn {n+1}.");
                if (f.Other(n)!=f.Other(n+1)) switches++;
            }
        }
        foreach (var route in routes) await store.DeleteAsync(route.Owner,route.Id);
        var fresh=Open(edition);
        Check.That((await store.ListAsync(routes[0].Owner)).Count==0 && (await store.ListAsync(routes[1].Owner)).Count==0 &&
            !identity.Values.Any(old=>old.Id==fresh.State.Id || old.Seal==fresh.State.PersonalItems.Single().Id) &&
            fresh.State.Revision==0 && fresh.State.Facts.Count==0 && fresh.State.CharacterMemories.Count==0 &&
            fresh.State.PersonalItems.Single().HolderId=="clerk" && switches==4,
            "The completed journeys contaminated a clean reading.");
        elapsed.Sort();
        checkpoints.Sort();
        Console.WriteLine(FormattableString.Invariant(
            $"{f.Language} {f.Turns} turns × 2 readers | {elapsed.Count} verified decisions, {callbacks} consequence checks, {switches} viewpoint changes, {checkpoints.Count} reloads | ReaderTurn median/p95 {elapsed[(elapsed.Count-1)/2]:F2}/{elapsed[(int)Math.Ceiling(elapsed.Count*.95)-1]:F2} ms | checkpoint median {checkpoints[(checkpoints.Count-1)/2]:F2} ms"));
    }
}
