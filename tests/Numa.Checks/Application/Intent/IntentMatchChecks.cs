using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class IntentMatchChecks
{
    internal static async Task RunAsync()
    {
        CheckLocalCommands();
        await CheckEnglishDecisionsAsync();
        await CheckEnglishObservationsAsync();
        static StoryAction Choice(string id,string label) => new() { Id=id,Label=label,Passage="A measured response." };
        var scene = new Scene
        {
            Id="gallery",ViewpointId="guide",People=[
                new() { Id="visitor",Name="Nori",CanConverse=true },
                new() { Id="guest",Name="Pelin",CanConverse=true }
            ],
            Communication = new()
            {
                ["guide"]=new() { Speaks=["Shared","Other"] },
                ["visitor"]=new() { Speaks=["Shared"] },["guest"]=new() { Speaks=["Unknown"] }
            }
        };
        var token = new PersonalItem(Guid.NewGuid(),"token","guide",scene.Id);
        var state = new Reading
        {
            SceneId=scene.Id, PersonalItems=[token,new(Guid.NewGuid(),"cup","guide",scene.Id)],
            CharacterMemories=[new("guide","visitor","heard-from","Good morning",scene.Id,0)],
            Directives=[new(0,"guide","focus","token"){ ItemId=token.Id }]
        };
        string Complete(string input,Reading reading,params StoryAction[] choices)
        {
            var normalized=ReaderIntentions.Normalize(input);
            ReaderIntentions.ValidateUtterance(normalized);
            return ReaderIntentions.Complete(scene,reading,choices,normalized);
        }
        foreach (var (request,label) in new (string,string)[]
        {
            ("I’d like to shut the oak cabinet.","Close the oak cabinet"),
            ("I will take a photograph of the bowl.","Photograph the bowl"),
            ("I’m putting the token on the shelf.","Place the token on the shelf"),
            ("Proceed with reading the chart back to Nori.","Read the chart back to Nori"),
            ("I pick the bolt up, please.","Take the bolt"),
            ("I take a look at the mosaic.","Examine the mosaic"),
            ("I’ll walk towards the west dock.","Walk toward the west dock"),
            ("I remember the report.","Recall the report"),
            ("Read the note from the doctor.", "Read the doctor's note"),
            ("Check the weather report.", "Read the weather report"),
            ("Consulte le bulletin de circulation.", "Lire le bulletin de circulation"),
            ("Suis Nori.", "Suivre Nori"),
            ("I hand it to them.","Give the token to Nori"),
            ("Je prends le cube.","Prendre le cube"),
            ("J’ouvre l’armoire.","Ouvrir l'armoire"),
            ("Je vais examiner la fresque.","Regarder la fresque"),
            ("Je m’envole vers la tour.","Voler vers la tour"),
            ("Je me dirige vers le beffroi.","Aller vers le beffroi"),
            ("J’observe les visiteurs.","Observer les visiteurs"),
            ("Je marche jusqu’à la porte.","Marcher jusqu’à la porte"),
            ("Je m’approche du pont.","S’approcher du pont"),
            ("Je m’approche des tours.","S’approcher des tours"),
            ("Je descends du train.","Descendre du train"),
            ("Je rejoins Nori.","Rejoindre Nori"),
            ("Je le donne à Nori.","Donner le token à Nori"),
            ("Je lui donne le token.","Donner le token à Nori"),
            ("Je lui parle.","Parler à Nori")
        })
            Check.That(Complete(request,state,Choice("chosen",label))==label,$"full contextual action '{request}'");

        var red = Choice("red","Open the red cabinet");
        Check.Throws<ClarificationNeeded>(()=>Complete("Je suis Nori.",state,Choice("trail","Suivre Nori")),
            "A first-person identity statement cannot authorize following someone.");
        Check.That(!ReaderIntentions.EquivalentCommands("Check the locked case", "Read the locked case") &&
            !ReaderIntentions.EquivalentCommands("Read the note from Pelin", "Read Nori's note") &&
            !ReaderIntentions.EquivalentCommands("Check the local report", "Read the regional report"),
            "A document paraphrase must preserve its subject and sender.");
        var blue = Choice("blue","Open the blue cabinet");
        var refused = new[]{red,Choice("give","Give the token to Nori"),Choice("read","Read the note"),
            Choice("travel","Voler vers la tour")};
        foreach (var request in new[]
        {
            "I open the blue cabinet","I open two red cabinets","I close the red cabinet",
            "I give the cup to Nori","I give the token to Pelin","I read the note aloud to Nori",
            "Je vole vers le moulin","Je quitte la tour","Je n’ouvre pas la porte",
            "I won't open the red cabinet","Never read the note","Do not give it to Nori",
            "I open the red cabinet and take the map","I open the red cabinet with a new tool",
            "Read the note instead of opening the cabinet","He opens the red cabinet"
        })
        {
            string? id;
            try { id=StoryEngine.MatchAction(refused,Complete(request,state,refused)); }
            catch (InvalidOperationException) { id=null; }
            Check.That(id==null,$"no partial execution of '{request}'");
            Check.That(ReaderIntentions.Clarify(refused,request).Count==0,$"no unrelated suggestion for '{request}'");
        }
        foreach (var request in new[]{"Open","Open the","Open the cabinet","Open the red","I open the red cabinet carefully",
            "Could I open the red cabinet?"})
            Check.Throws<ClarificationNeeded>(()=>Complete(request,state,red,blue),"an incomplete target, manner or question needs confirmation");
        Check.Throws<ClarificationNeeded>(()=>Complete("Je m’envole rapidement vers la tour.",state,refused),
            "an unsupported speed cannot be silently assumed");
        Check.Throws<InvalidOperationException>(()=>ReaderIntentions.ValidateUtterance("I'm not opening the cabinet."),
            "a contracted negative is not an instruction");
        Check.Throws<ClarificationNeeded>(()=>Complete("Give it to them",state with { Directives=[] },refused),
            "multiple held objects require a reference even when only one offer is legal");
        Check.Throws<ClarificationNeeded>(()=>Complete("Give it to them",state with
        {
            CharacterMemories=[new("other","visitor","heard-from","Hello",scene.Id,0)]
        },refused),"a different role's prior conversation is no evidence for a pronoun");
        Check.Throws<InvalidOperationException>(()=>Complete("Give it to Nori",state with
        {
            PersonalItems=[token with { Consumed=true,HolderId=null }]
        },refused),"a consumed referent is unavailable");
        scene.Actions.Add(Choice("locked","Shut the gate"));
        Check.Throws<InvalidOperationException>(()=>Complete("I shut the gate.",state,Choice("alternate","Close the gate")),
            "an inaccessible named operation cannot be reclassified as a different choice");
        ReaderIntentions.ValidateUtterance("Wait by the gate and listen");
        ReaderIntentions.ValidateUtterance("I tell Nori, “Do not open the gate and leave.”");
        Check.That(CharacterDialogue.QuotedRequest(scene,"Je dis à Nori en Shared : « Ne pars pas. »")
            is { Target:"visitor", Words:"Ne pars pas.", Mode:"speech:Shared" },"a quoted negative remains speech in a shared language");
        Check.Throws<InvalidOperationException>(()=>CharacterDialogue.QuotedRequest(scene,"Tell Nori Vale, “Hello.”"),
            "a participant name prefix cannot route words to the wrong character");
        Check.Throws<InvalidOperationException>(()=>CharacterDialogue.QuotedRequest(scene,"Tell Nori and Pelin, “Hello.”"),
            "a mixed audience cannot collapse to the first name");
        Check.Throws<InvalidOperationException>(()=>CharacterDialogue.QuotedRequest(scene,"Je dis à Nori en Other : « Bonjour. »"),
            "a mismatched language cannot be replaced with a supported one");

        var catalog=new BookCatalog(Program.Fixture());
        var station=catalog.Current("station-at-dawn");
        var start=PreviewNavigation.Open(station,station.StartReading(null));
        var view=await PreviewNavigation.AdvanceAsync(station,start,null,"I take a look at the amber indicator.",()=>null);
        Check.That(view.State.Facts.Contains("examined-indicator") && view.State.Minute==1,
            "a paraphrase executes the exact eligible effect through Studio");
        await Check.ThrowsAsync<InvalidOperationException>(()=>PreviewNavigation.AdvanceAsync(station,view,null,
            "I take a look at the amber indicator.",()=>null),"a spent action is unavailable on a second request");
        using var provider=new ProviderStub();
        using var http=new HttpClient(provider);
        var (writer,menus)=ProviderStub.Services(http,false);
        var store = new MemoryStore();
        var library = new ReaderLibrary(catalog, store, await store.BookOwnerAsync("intent-match", station.Book.Id), writer, menus);
        var run=await library.StartAsync(station.Book.Id);
        await Check.ThrowsAsync<ClarificationNeeded>(()=>library.CustomAsync(run.Id,run.Revision,"Examine"),
            "the reader asks when there are two visible targets");
        var unchanged=await library.GetAsync(run.Id);
        Check.That(unchanged.Revision==run.Revision && unchanged.Minute==run.Minute,
            "a question leaves the clock and revision unchanged");
        run=await library.CustomAsync(run.Id,run.Revision,"I inspect the amber indicator.");
        Check.That(run.Minute==1 && run.KnownFacts.Contains("One amber lamp blinks opposite the window.") && provider.Calls==0,
            "the reader uses the same prepared outcome offline");
        Console.WriteLine("Passed bilingual full-command matching, weak confirmation, target and audience rejection.");
    }

    private static async Task CheckEnglishDecisionsAsync()
    {
        var book = IntentCorpus.Edition(false);
        var scene = book.Scenes[0];
        scene.Actions.Clear();
        scene.Actions.AddRange([
            new() { Id="question", Label="Ask whether the train has left", Passage="The porter looks at the clock.", To="yard" },
            new() { Id="show", Label="Show Nori the blue ticket", Passage="Nori reads the date over my hand.", To="yard" },
            new() { Id="repeat", Label="Read the message from the station again", Passage="The final line is still missing.", To="yard" },
            new() { Id="once", Label="Read the message from the station", Passage="I read the first line.", To="yard" }
        ]);
        var edition = new PublishedBook(book, new(), "decisions", new Dictionary<string,string>());
        var opening = PreviewNavigation.Open(edition, StoryEngine.Start(book));
        foreach (var (request, id) in new (string, string)[]
        {
            ("Ask if the train has left.", "question"),
            ("Show the blue ticket to Nori.", "show"),
            ("I reread the message from the station.", "repeat"),
            ("Re-read the message from the station", "repeat"),
            ("Read the message from the station", "once")
        })
        {
            var result = await PreviewNavigation.AdvanceAsync(edition, opening, null, request, () => null);
            Check.That(result.State.Turns.Single().ActionId == id, $"The full English request chooses {id}: {request}");
        }
        Check.That(ReaderIntentions.EquivalentCommands("Recheck the date", "Check the date again") &&
            ReaderIntentions.EquivalentCommands("Take another look at the note", "Look at the note again") &&
            ReaderIntentions.EquivalentCommands("Look at the note again", "Look again at the note") &&
            !ReaderIntentions.EquivalentCommands("Ask Nori if the train has left", "Ask whether the train has left") &&
            !ReaderIntentions.EquivalentCommands("Ask if the train has left only if alone", "Ask whether the train has left") &&
            !ReaderIntentions.EquivalentCommands("Show the blue ticket to Nori", "Show Pelin the blue ticket") &&
            !ReaderIntentions.EquivalentCommands("Show the blue ticket to Nori", "Give Nori the blue ticket") &&
            !ReaderIntentions.EquivalentCommands("Reread the message from Nori", "Read the message from Pelin again") &&
            !ReaderIntentions.EquivalentCommands("Reread the message", "Read the message"),
            "Questions, repeat observations and displays retain audience, conditions, custody and source.");
        Check.Throws<InvalidOperationException>(() => ReaderIntentions.Complete(scene, opening.State,
            [scene.Actions[3]], "Reread the message from the station"), "A locked repeat cannot become a first reading.");
        foreach (var request in new[] { "Option 2", "Choose option #2", "Select the second choice", "Pick choice two, please." })
        {
            try { await PreviewNavigation.AdvanceAsync(edition, opening, null, request, () => null); }
            catch (ClarificationNeeded question)
            {
                Check.That(question.Options.Single() == opening.Moments[^1].Menu![1].Label &&
                    opening.State.Turns.Count == 0, "A menu reference confirms the current displayed option without advancing.");
                continue;
            }
            throw new InvalidDataException("A menu position executed without confirmation.");
        }
        Check.Throws<InvalidOperationException>(() => ReaderIntentions.CheckReferences(scene, opening.State,
            [scene.Actions[0]], "option 2", ["question", "show"]), "A stale menu position cannot expose an unavailable action.");
        foreach (var input in new[] { "2", "Option -2", "Choice 2.5", "Pick option 2 if the train arrives" })
            ReaderIntentions.CheckReferences(scene, opening.State, scene.Actions, input, ["repeat", "show"]);
    }

    private static async Task CheckEnglishObservationsAsync()
    {
        var book = IntentCorpus.Edition(false);
        var scene = book.Scenes[0];
        scene.Actions.Clear();
        scene.Actions.AddRange([
            new() { Id="lower", Label="Set the phone down", Passage="The phone rocks on its case.", To="yard" },
            new() { Id="compare", Label="Compare the card alert with the time of the coat order", Passage="The times agree.", To="yard" },
            new() { Id="repeat", Label="Check the arrangement once more", Passage="One glass has moved.", To="yard" },
            new() { Id="first", Label="Check the arrangement", Passage="There are four glasses.", To="yard" },
            new() { Id="record", Label="Write down the instruction", Passage="The pencil leaves a mark.", To="yard" },
            new() { Id="under", Label="Look beneath the stairway prints", Passage="I see a second frame.", To="yard" },
            new() { Id="light", Label="Switch on the beacon", Passage="The lens lights up.", To="yard" },
            new() { Id="dark", Label="Turn off the beacon", Passage="The lens goes dark.", To="yard" },
            new() { Id="store", Label="Put away the chart", Passage="The chart fits.", To="yard" },
            new() { Id="restore", Label="Give back the key to Mira", Passage="Mira pockets it.", To="yard" },
            new() { Id="behind", Label="Look behind the panel", Passage="A wire hangs loose.", To="yard" }
        ]);
        var edition = new PublishedBook(book, new(), "observations", new Dictionary<string,string>());
        var opening = PreviewNavigation.Open(edition, StoryEngine.Start(book));
        Task<SavedRun> Try(string request) => PreviewNavigation.AdvanceAsync(edition, opening, null, request, () => null);
        foreach (var (request, id) in new (string, string)[]
        {
            ("Put down the phone.", "lower"),
            ("I'm putting the phone down.", "lower"),
            ("Compare the card alert to the time of the coat order.", "compare"),
            ("Check the arrangement one more time.", "repeat"),
            ("Recheck the arrangement.", "repeat"),
            ("Check the arrangement.", "first"),
            ("Jot down the instruction.", "record"),
            ("Write the instruction down.", "record"),
            ("I am jotting the instruction down.", "record"),
            ("Look under the stairway prints.", "under"),
            ("Look underneath the stairway prints.", "under"),
            ("Turn the beacon on.", "light"), ("Switch the beacon off.", "dark"),
            ("Put the chart away.", "store"), ("Give the key back to Mira.", "restore"),
            ("Peer behind the panel.", "behind")
        })
            Check.That((await Try(request)).State.Turns.Single().ActionId == id,
                $"The offline reader resolves the requested observation once: {request}");

        foreach (var request in new[]
        {
            "Don't put down the phone", "Put the phone down the chute", "Put the phone away",
            "Compare the time of the coat order to the card alert", "Compare the card alert to the payment date",
            "Check the arrangement twice", "Jot down the instruction only if alone", "Write Nori's instruction down",
            "Look behind the stairway prints", "Look underneath the two stairway prints",
            "Don't turn the beacon off", "Switch the beacon on only at dawn", "Put the chart down",
            "Give the key back to Nina", "Look inside the panel"
        })
            await Check.ThrowsAsync<InvalidOperationException>(() => Try(request),
                $"A changed target, direction, condition, quantity or order cannot authorize a turn: {request}");
        await Check.ThrowsAsync<ClarificationNeeded>(() => Try("Could I jot down the instruction?"),
            "A question about taking notes still needs confirmation.");
        Check.Throws<InvalidOperationException>(() => ReaderIntentions.Complete(scene, opening.State,
            [scene.Actions[3]], "Check the arrangement one more time"), "A locked repeat cannot become a first check.");
        Check.That(ReaderIntentions.EquivalentCommands("Set down the phone on the desk", "Place the phone on the desk") &&
            ReaderIntentions.EquivalentCommands("Read the message once more", "Reread the message") &&
            !ReaderIntentions.EquivalentCommands("Compare the letter to Nori with the reply", "Compare the letter with Nori with the reply") &&
            !ReaderIntentions.EquivalentCommands("Look under D. Vale's prints", "Look beneath De Vale's prints") &&
            !ReaderIntentions.EquivalentCommands("Look under the prints", "Look at the prints"),
            "Explicit destinations, secondary targets and directions survive an English paraphrase.");
    }

    private static void CheckLocalCommands()
    {
        var alarm = new StoryAction { Id="sound", Label="Sound the hospital alarm" };
        var enter = new StoryAction { Id="walk", Label="Walk into the reading room", To="room" };
        var hall = new Scene
        {
            Id="hall", Location="Hospital corridor", ViewpointId="visitor",
            Passage="The alarm hangs beside the dispensary. A door leads into the reading room.",
            Actions=[alarm, enter]
        };
        var state = new Reading { SceneId=hall.Id };
        string Match(string input) => ReaderIntentions.Complete(hall,state,[alarm,enter],input);
        Check.That(Match("Sound the alarm.")==alarm.Label && Match("Go into the reading room.")==enter.Label,
            "a unique visible local object and a single ordinary entry route accept an abbreviated command");
        foreach (var request in new[] { "Sound an alarm", "Sound the alarm quietly", "Can I sound the alarm?",
            "May I go into the reading room?", "Go quietly into the reading room" })
            Check.Throws<ClarificationNeeded>(()=>Match(request),"a tentative or qualified command needs confirmation");
        foreach (var request in new[] { "Go to the reading room", "Run into the reading room", "Go into the reading room by car",
            "Sound the fire alarm", "Sound the alarm if it is safe", "Sound the alarm with a hammer" })
            Check.That(Match(request)==request,"no change to a requested direction, means, target or condition");

        var other = new StoryAction { Id="fire", Label="Sound the fire alarm", Requires=["fire"] };
        var route = new StoryAction { Id="run", Label="Run into the reading room", To="room", Requires=["urgent"] };
        hall.Actions.AddRange([other,route]);
        foreach (var request in new[] { "Sound the alarm", "Enter the reading room" })
        {
            Check.Throws<ClarificationNeeded>(()=>Match(request),"a locked alternative prevents implicit selection");
            Check.Throws<ClarificationNeeded>(()=>ReaderIntentions.Complete(hall,state,hall.Actions,request),
                "competing available actions prevent implicit selection");
        }
    }
}
