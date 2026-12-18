using Numa.Core;
using Numa.BookStudio;
using Numa.Web.Services;
using System.Text.Json;

namespace Numa.Checks;

internal static class ExtendedIntentChecks
{
    private static BookEdition Edition(ViewpointCapabilities? profile=null) => new()
    {
        Id="atelier",Edition="1.0",Title="Rivages",Description="Un atelier au bord de la mer.",Author="Test",
        FormatVersion=12,Cover="cover.png",StartScene="atelier",AllowIncidentalItems=true,IncidentalPolicy=new(),
        NarrativeStyle=new() { Tense="Présent", Perspective="Première personne", Tone="Sobre" },
        Scenes=[
            new()
            {
                Id="atelier",Title="Au travail",Location="Atelier",PlaceId="indoors",ViewpointName="Camille",
                Passage="Une étoile repose sur la table. Le tiroir est ouvert.",
                People=[new() { Id="visitor",Name="Ana" }],Capabilities=profile,
                Surfaces=["table","tiroir","étagère"],Containers=["poche","sac"],StorageLimits=new() { ["poche"]=1 },
                InitialPlacements=[new("pin","étoile","table"),new("seal","sceau","étagère"),
                    new("green","pion vert","table"),new("blue","pion bleu","étagère")],
                Possessions=[new("letter","enveloppe","visitor")],IncidentalItems=["ruban"],
                Actions=[new() { Id="exit",Label="Quitter la pièce",Passage="Je sors.",To="path" }]
            },
            new() { Id="path",Title="Dehors",Location="Rue",Passage="La mer brille.",Ending=true }
        ]
    };

    internal static async Task RunAsync()
    {
        Check.That(ReaderIntentions.EquivalentCommands("Put the white stone into the basket","Place the white stone in the basket") &&
            !ReaderIntentions.EquivalentCommands("Put the white stone onto the basket","Place the white stone in the basket") &&
            ReaderIntentions.EquivalentCommands("Je mets le jeton dans le sac","Déposer le jeton dans le sac") &&
            !ReaderIntentions.EquivalentCommands("Je mets le jeton dans mon sac","Déposer le jeton dans le sac") &&
            ReaderIntentions.EquivalentCommands("I read what is written on the plaque","Read the plaque") &&
            ReaderIntentions.EquivalentCommands("Je regarde de près le cadre","Examiner le cadre"),
            "common phrasings preserve the item, owner and spatial relation");
        var book=Edition();
        var published=new PublishedBook(book,new(),"example",new Dictionary<string,string>());
        var start=PreviewNavigation.Open(published,StoryEngine.Start(book));
        Task<SavedRun> Submit(SavedRun run,string input) =>
            PreviewNavigation.AdvanceAsync(published,run,null,input,()=>null);
        async Task Denied(SavedRun run,string input)
        {
            var before=JsonSerializer.SerializeToUtf8Bytes(run);
            await Check.ThrowsAsync<InvalidOperationException>(()=>Submit(run,input),"reject "+input);
            Check.That(before.AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(run)),"a rejected command keeps its parent");
        }
        async Task<IReadOnlyList<string>> Offered(SavedRun run,string input)
        {
            var before=JsonSerializer.SerializeToUtf8Bytes(run);
            try { await Submit(run,input); }
            catch (ClarificationNeeded query)
            {
                Check.That(before.AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(run)),"asking leaves the journal untouched");
                return query.Options;
            }
            throw new InvalidDataException("A request for options performed an action.");
        }
        var choices=await Offered(start,"Je prends le pion.");
        Check.That(choices.Count==2 && (await Submit(start,choices.Single(s=>s.Contains("bleu")))).State.PersonalItems
            .Any(i=>i.HolderId=="protagonist" && i.SourceId=="blue"),"a short French noun receives exact reachable alternatives");
        await Denied(start,"Je prends le pion rouge.");
        Check.That((await Offered(start,"What can I do here?")).SequenceEqual(["Quitter la pièce"]),
            "help surfaces only current eligible labels");
        var taken=await Submit(start,"Je ramasse l’étoile sur la table.");
        PersonalItem Star(SavedRun run) => run.State.PersonalItems.Single(i=>i.SourceId=="pin");
        var identity=Star(taken).Id;
        await Denied(taken,"I put it with pliers on the table.");
        var options=await Offered(taken,"Que puis-je faire avec l’étoile ?");
        Check.That(options.Count==1 && options.Single().Contains("Ana"),"ask about an item without transferring it");
        await Denied(taken,"What can I do with the enveloppe?");
        var pocket=await Submit(taken,"Je la range dans ma poche.");
        Check.That(identity!=Guid.Empty && Star(pocket).Container=="poche","a French pronoun preserves custody");
        var observed=await Submit(pocket,"Qu’y a-t-il dans ma poche ?");
        Check.That(observed.Moments[^1].Text.Contains("étoile") && !observed.Moments[^1].Text.Contains("enveloppe") &&
            Star(observed)==Star(pocket),"a storage enquiry discloses only this actor's recorded items");
        await Denied(observed,"Je sors l’étoile de mon sac.");
        await Denied(observed,"Je mets le sceau dans ma poche.");
        var free=await Submit(observed,"Je sors l’étoile de ma poche.");
        Check.That(Star(free).Id==identity && Star(free).Container==null,"removing an object preserves identity");
        var placed=await Submit(free,"Je dépose l’étoile dans le tiroir.");
        Check.That(Star(placed).Placement is { Surface:"tiroir", Preposition:"in" } &&
            !IncidentalActions.VisiblePlacements(book.Scenes[0],placed.State).Any(s=>s.Contains("étoile")),
            "an object put inside a drawer leaves the visible surface");
        await Denied(placed,"Je prends l’étoile sur le tiroir.");
        var drawer=await Submit(placed,"Regarder dans le tiroir");
        Check.That(drawer.Moments[^1].Text.Contains("étoile"),"the contents of a named drawer can be inspected");
        var recovered=await Submit(drawer,"Je récupère l’étoile dans le tiroir.");
        var table=await Submit(recovered,"Je la pose sur la table.");
        var shelf=await Submit(recovered,"Pose-la sur l’étagère.");
        Check.That(Star(shelf).Id==identity && Star(shelf).Placement is { Surface:"étagère", Preposition:"on" },
            "a hyphenated imperative resolves the held item and preserves its destination");
        await Denied(recovered,"Pose-la sur la plage.");
        var retaken=await Submit(table,"Pick up the étoile from the table");
        var stowed=await Submit(retaken,"I stow the étoile in my sac");
        var reloaded=JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(stowed))!;
        var withdrawn=await Submit(reloaded,"I pull the étoile out of my sac");
        var inventory=await Submit(withdrawn,"What am I carrying?");
        Check.That(Star(inventory).Id==identity && Star(inventory).Container==null &&
            inventory.Moments[^1].Text.Contains("étoile") && !inventory.Moments[^1].Text.Contains("enveloppe"),
            "the other language uses the same item after reload");
        var given=await Submit(inventory,"Je donne l’étoile à Ana.");
        Check.That(Star(given).HolderId=="visitor" && Star(given).Id==identity &&
            Star(pocket).Container=="poche" && start.State.PersonalItems.All(i=>i.SourceId!="pin"),
            "translated handover uses the exact recipient and earlier snapshots remain unchanged");
        await Denied(inventory,"Je donne l’étoile à Léo.");
        foreach (var request in new[] { "Je remets l'étoile à Ana.", "Give Ana the étoile." })
        {
            var transferred=await Submit(inventory,request);
            Check.That(Star(transferred).HolderId=="visitor" && Star(transferred).Id==identity,
                "either handoff word order resolves the same item and recipient");
        }
        await Denied(inventory,"Give Léo the étoile.");
        await Denied(inventory,"Give Ana the étoile bleue.");
        await Denied(inventory,"Je remets l'étoile à Ana si elle accepte.");
        await Denied(start,"Je ne ramasse pas l’étoile.");
        await Denied(start,"Je ramasse l’étoile sur l'étagère.");
        await Denied(start,"Je prends le ruban et je le coupe.");
        await Denied(start,"Je prends le ruban sans autorisation.");
        await Denied(start,"I take a photograph of the ruban.");
        await Denied(start,"Je sors le ruban de ma poche.");
        await Denied(start,"J’attends 25 heures.");
        await Denied(start,"Wait zero minutes.");
        await Denied(start,"J'attends dix heures de plus.");
        Check.That((await Submit(start,"Wait twenty-five minutes.")).State.Minute == start.State.Minute + 25 &&
            (await Submit(start,"Attendre dix-huit minutes.")).State.Minute == start.State.Minute + 18,
            "Whole written durations in either language use the ordinary clock.");
        var waited=await Submit(start,"J’attends une heure.");
        var later=await Submit(waited,"I wait for 2 minutes.");
        Check.That(waited.State.Minute==60 && later.State.Minute==62,"both languages use the same story clock");
        var restricted=Edition(new() { CanCarry=false,CanUseStorage=false,CanExchange=false });
        var closed=StoryEngine.Start(restricted);
        Check.That(!IncidentalActions.CanAttempt(restricted,restricted.Scenes[0],closed,
            IncidentalActions.ParsePickup("Ramasser l’étoile sur la table")!),"a new grammar cannot override physical limits");

        const string shown="One striped banner flutters over the quay.";
        var note=SceneObservation.TryObserve(book,new(),start.State,"Inspect the fluttering striped banner.",shown);
        Check.That(note?.State.Studies.Single().Evidence==shown &&
            SceneObservation.TryObserve(book,new(),start.State,"Inspect the glowing striped banner.",shown)==null &&
            SceneObservation.TryObserve(book,new(),start.State,"Inspect the fluttering striped banner.",
                "A striped banner hangs on a wall. A flag flutters.")==null,
            "a live visual description must belong to this particular object");
        var role=new StoryAction { Id="portrait",Label="Follow Alice Green" };
        Check.That(ReaderIntentions.Clarify([role],"I follow Captain Alice Green").Single()==role.Label &&
            ReaderIntentions.Clarify([role],"I follow Captain Alice Brown").Count==0,
            "a title can trigger a question, never a substitution of names");
        Console.WriteLine("Passed bilingual pickup, storage, inventory, placement, transfer, time and grounded visual enquiries.");
    }
}
