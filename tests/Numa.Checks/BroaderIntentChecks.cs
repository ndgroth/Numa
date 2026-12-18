using System.Text.Json;
using Numa.Core;
using Numa.BookStudio;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class BroaderIntentChecks
{
    internal static async Task RunAsync()
    {
        static StoryAction Choice(string id,string label,string? to=null)=>new()
            {Id=id,Label=label,Passage="A short sound follows.",To=to};
        var book=new BookEdition
        {
            Id="tides",Edition="1.0",FormatVersion=12,StartScene="quay",Title="West",Author="Fixture",
            Description="One afternoon.",Cover="cover.png",IncidentalPolicy=new(),
            NarrativeStyle=new(){Tense="Present",Perspective="First person",Tone="Quiet"},
            Scenes=[
                new(){Id="quay",Title="Departure",Location="Quay",ViewpointName="Camille",
                    Passage="The bridge crosses to an island. A drawer stands beside a chest. The red wallet lies on the bench. Three medals hang above the seat.",
                    Actions=[Choice("flight","Voler vers le pont","over"), Choice("path","Walk toward the island","over"),
                        Choice("steps","Go downstairs","over"),Choice("bench","Approach the bench"),
                        Choice("drawer","Examine the drawer"),Choice("seal","Close the chest"),
                        new(){Id="wallet",Label="Read the ticket",Aliases=["Check the red wallet"],Passage="One ticket."},
                        Choice("paper","Read the note"),Choice("mail","Examine Ren’s letter"),
                        Choice("sound","Listen for a signal"),Choice("tool","Ask to use the workshop drill")]},
                new(){Id="over",Title="Departure",Location="Across",ViewpointName="Camille",Passage="I arrive.",Ending=true}
            ]
        };
        var edition=new PublishedBook(book,new(),"example",new Dictionary<string,string>());
        var opening=PreviewNavigation.Open(edition,StoryEngine.Start(book));
        Task<SavedRun> Submit(SavedRun run,string command)=>PreviewNavigation.AdvanceAsync(edition,run,null,command,()=>null);
        async Task Offer(string request,string option)
        {
            var original=JsonSerializer.SerializeToUtf8Bytes(opening);
            try { await Submit(opening,request); throw new InvalidDataException("A weaker alternative was executed."); }
            catch(ClarificationNeeded q)
            {
                Check.That(q.Options.SequenceEqual([option]) && original.AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(opening)),
                    "a fallback is an explicit choice without any state change: "+request);
            }
        }
        Check.That((await Submit(opening,"Fly towards the bridge")).State.Turns.Single().ActionId=="flight" &&
            (await Submit(opening,"Je marche vers l’île.")).State.Turns.Single().ActionId=="path",
            "a common place name can be understood in the other language without changing the means or direction");
        foreach(var request in new[]{"Fly toward the island","Fly toward the old bridge","Fly away from the bridge",
            "Do not fly toward the bridge","Je marche vers le pont","Je ne marche pas vers l’île."})
            await Check.ThrowsAsync<InvalidOperationException>(()=>Submit(opening,request),
                "a contrary destination, limitation or movement cannot be silently removed");

        var inventory=await Submit(opening,"Carry out an inventory of my belongings before heading downstairs.");
        Check.That(inventory.State.SceneId=="quay" && inventory.State.Revision==1 &&
            inventory.Moments[^1].Sequence?.Next=="heading downstairs." &&
            (await Submit(inventory,"heading downstairs.")).State.SceneId=="over",
            "an ordinary inventory enquiry neither invokes a numbered instruction nor takes the next step");
        var french=await Submit(opening,"Je fais l’inventaire de mes affaires avant de marcher vers l’île.");
        Check.That(french.State.SceneId=="quay" && french.Moments[^1].Sequence?.Next=="marcher vers l’île.",
            "a French inventory enquiry retains its destination as a pending action");
        var sequence=await Submit(opening,"Shut the chest and read what is on the note");
        Check.That(sequence.State.Turns.Single().ActionId=="seal" && sequence.Moments[^1].Sequence?.Next=="read what is on the note",
            "only one part of a conjunction containing complete paraphrases takes effect");
        foreach(var request in new[]{"Shut the chest and the drawer","Shut the chest and burn the note",
            "Shut the chest before noon","Shut the chest and do not read the note"})
            Check.That(ActionSequence.Begin(book,opening.State,request,null)==null,"a qualifier or unknown command cannot be silently split");
        await Offer("Initiate approach sequence.","Approach the bench");
        await Offer("Approach the bench to inspect the engraving.","Approach the bench");
        await Offer("Je vole vers le pont pour examiner les pierres.","Voler vers le pont");
        Check.That(new[]{"Move towards the north bench","Approach the bench seven","Approach the bench 7",
            "Approach the bench Alpha to inspect it","Fly towards the second bridge to inspect the river"}
            .All(request=>ReaderIntentions.Alternative(book.Scenes[0].Actions,request)==null),
            "an unverified goal cannot remove a destination qualifier or identifier");
        Check.That(ReaderIntentions.Alternative([Choice("route","Walk to the square")],
            "Carry the parcel along the street to the square")?.Options.Single()=="Walk to the square",
            "a known route can be a suggestion without claiming an unsupported transfer");
        var route=Choice("towpath","Aller au canal");
        Check.That(ReaderIntentions.Alternative([route],"J’emprunte le sentier vers le canal avec mon sac.")?.Options.Single()==route.Label &&
            ReaderIntentions.Alternative([route],"J’emprunte le sentier vers le canal nord avec mon sac.")==null,
            "a French route can include the definite article without losing a destination qualifier");
        await Offer("Inspect Sam’s red wallet.","Read the ticket");
        await Offer("Inspect the medals closely for any unique markings.","Examine medals");
        await Offer("Open the drawer.","Examine the drawer");
        await Offer("Check for any letters left by Ren.","Examine Ren’s letter");
        await Offer("Ask if someone can let me borrow a drill.","Ask to use the workshop drill");
        await Offer("Check if there is an incoming transmission.","Listen for a signal");
        Check.That(new[]{"Check for letters sent by Lou","Check if there is an incoming transmission from Ari",
            "Open the lower drawer","Open the drawer without permission","Ask to borrow a second drill"}.All(
                request=>ReaderIntentions.Alternative(book.Scenes[0].Actions,request)==null),
            "a weaker next step cannot ignore a changed source, quantity, condition or named target");
        Check.That(ReaderIntentions.Alternative([Choice("other","Ask to use my drill")],
            "Ask if someone can let me borrow their drill")==null,"an alternative cannot change the possessor");
        Console.WriteLine("Passed bilingual destinations, inventory timing, compound paraphrases and confirmation-only alternatives.");
    }
}
