using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class SceneContinuityChecks
{
    internal static async Task RunAsync()
    {
        var book = Build();
        var scratch = Directory.CreateTempSubdirectory("numa-scene-condition-");
        try
        {
            await File.WriteAllBytesAsync(Path.Combine(scratch.FullName,"book.json"),
                JsonSerializer.SerializeToUtf8Bytes(book,JsonSerializerOptions.Web));
            await File.WriteAllTextAsync(Path.Combine(scratch.FullName,"world.json"),"""{"entries":[]}""");
            var assets = Directory.CreateDirectory(Path.Combine(scratch.FullName,"assets"));
            File.Copy(Program.Fixture("station","assets","cover.png"),Path.Combine(assets.FullName,"cover.png"));
            var catalog = new BookCatalog(scratch.FullName);
            var edition = catalog.Current(book.Id);
            using var provider = new ProviderStub();
            using var http = new HttpClient(provider);
            var (offline,menu) = ProviderStub.Services(http,false);
            var store = new MemoryStore();
            var owner = new TestIdentity("lamp-reader");
            var reader = new ReaderLibrary(catalog,store,owner,offline,menu);
            var initial = await reader.StartAsync(book.Id);
            var lit = await reader.CustomAsync(initial.Id,initial.Revision,"switch on the lamp");
            Check.That(lit.Minute==initial.Minute && lit.Chapter==initial.Chapter,"an incidental fixture action leaves the main route in place");
            Check.That((await store.GetAsync("lamp-reader",lit.Id)).Save.State.CharacterMemories.Any(m=>m.CharacterId=="liv" && m.Kind=="witnessed-action"),
                "a declared witness remembers the switch");
            var unlit = await reader.ForkAsync(initial.Id,initial.Revision);
            unlit = await reader.CustomAsync(unlit.Id,unlit.Revision,"keep the lamp dark");
            foreach (var (run,light) in new[]{(lit,true),(unlit,false)})
            {
                var hall=await reader.CustomAsync(run.Id,run.Revision,"go to the corridor");
                var hallSave=(await store.GetAsync("lamp-reader",hall.Id)).Save;
                Check.That(!edition.ContextFor(edition.Scene("corridor"),hallSave.State).Any(s=>s.Contains("lamp",StringComparison.OrdinalIgnoreCase)),
                    "the room beyond the opaque door cannot expose a remote condition");
                var quay=await reader.CustomAsync(hall.Id,hall.Revision,"follow the clerk outside");
                var saved=(await store.GetAsync("lamp-reader",quay.Id)).Save;
                var seen=light ? "The lamp shines over the quay." : "The lamp is dark.";
                var legal=light ? "read the signal" : "look for the signal";
                Check.That(quay.Paragraphs.Any(s=>s.Contains(seen)) && quay.Choices.Any(a=>a.Label==legal) &&
                    !quay.KnownFacts.Any(f=>f.Contains("changed the lamp")) && saved.State.CharacterMemories.Where(m=>m.CharacterId=="clerk")
                        .Single() is {Kind:"fixture-observation", SubjectId:"clerk"} sight && sight.Item==seen,
                    "a new viewpoint can act on the current condition without knowing who set it");
                var resumed=new ReaderLibrary(catalog,store,owner,offline,menu);
                Check.That((await resumed.GetAsync(quay.Id)).Paragraphs.SequenceEqual(quay.Paragraphs),
                    "resuming reuses the visible arrival");
                var detour=new ReaderDetour("Listen down the quay","Quay","The water laps the boards.",[new("Listen","A second wave breaks.")]);
                Task<List<ChoiceCard>> LocalMenu(PublishedBook b,Reading r) =>
                    Task.FromResult(StoryEngine.Suggest(b.Book,r).Select(a=>new ChoiceCard(a.Id,a.Label)).ToList());
                var side=await ReaderDetours.RecordAsync(saved,edition,LocalMenu,detour,detour.Title,detour.Passage,"listen",false);
                var response=await PreviewNavigation.AdvanceAsync(edition,side,"detour-0",null,()=>null);
                var legacy=side with { Moments=[..saved.Moments,side.Moments[^1] with { Source="reader" }] };
                Check.That(side.Moments[^1].Source=="ai" && response.Moments[^1].Source=="ai" &&
                    ReaderLibrary.Export(legacy)==ReaderLibrary.Export(side) &&
                    ReaderLibrary.Export(response).Contains($"AI side scene · turn {response.State.Revision}"),
                    "new and earlier side scenes identify generated prose, including the saved choice outcome");
                var returned=await PreviewNavigation.AdvanceAsync(edition,side,null,"return",()=>null);
                Check.That(returned.Moments[^1].Text==seen && SoundFrame.FromReading(edition,returned).Passage==seen,
                    "returning from a side scene and its sound director use the same compatible opening");
            }

            var preview=PreviewNavigation.Open(edition,edition.StartReading(null));
            preview=await PreviewNavigation.AdvanceAsync(edition,preview,null,"give chart to Liv",()=>null);
            preview=await PreviewNavigation.AdvanceAsync(edition,preview,null,"go to the corridor",()=>null);
            Check.That(preview.Moments[^1].Text.Contains("Liv carries the chart.") &&
                StoryEngine.ResolveCustom(edition.Book,preview.State,"ask Liv about the chart")!=null,
                "possession guards select the new holder after a real transfer");
            var hidden=preview.State with { PersonalItems=preview.State.PersonalItems.Select(i=>i with {Container="bag"}).ToList() };
            Check.That(SceneContinuity.Passage(edition.Scene("corridor"),hidden)=="Two people wait in the corridor." &&
                StoryEngine.ResolveCustom(edition.Book,hidden,"ask Liv about the chart")==null,"concealed custody cannot identify a visible holder");
            var start=edition.StartReading(null);
            var on=StoryEngine.Apply(edition.Book,start,"light");
            var off=StoryEngine.Apply(edition.Book,on,"extinguish");
            Check.That(off.Facts.Contains("dark") && !off.Facts.Contains("lit"),"setting a fixture state retires its previous state");

            book.Scenes[1].Actions.Add(new() { Id="peek",Label="Peek",Passage="The light shows.",Requires=["lit"] });
            Check.Throws<BookValidationException>(book.Validate,"a private fixture cannot be tested from a remote scene");
            Console.WriteLine("Passed state-dependent arrivals, private fixture changes, custody, detour return and branching.");
        }
        finally { scratch.Delete(true); }
    }

    private static BookEdition Build()
    {
        var liv = new ScenePerson { Id="liv",Name="Liv",ObservesActions=true };
        var chart = new ScenePossession("chart","chart","protagonist");
        var fixture = "lamp";
        StoryAction Go(string id,string label,string to) => new() { Id=id,Label=label,To=to,Passage="A footstep sounds." };
        return new BookEdition
        {
            Id="lamp-signal",Edition="1.0",Title="The lamp",Description="A signal crosses the water.",Author="Author",Cover="cover.png",StartScene="hut",
            Facts=[
                new() {Id="lit",Fixture=fixture,Kind="condition",Label="The lamp shines over the quay."},
                new() {Id="dark",Fixture=fixture,Kind="condition",Label="The lamp is dark."}],
            Scenes=[
                new() {Id="hut",Title="The hut",Location="The hut",Passage="The switch is within reach.",Fixtures=[fixture],People=[liv],Possessions=[chart],
                    Actions=[new() {Id="light",Label="Light the lamp",Aliases=["switch on the lamp"],Add=["lit"],Forbids=["lit"],WitnessSummary="changed the lamp",Passage="The lamp comes on."},
                        new() {Id="extinguish",Label="Extinguish the lamp",Aliases=["keep the lamp dark"],Add=["dark"],Forbids=["dark"],Passage="The light goes out."},
                        Go("leave","go to the corridor","corridor")]},
                new() {Id="corridor",Title="Corridor",Location="Corridor",Passage="Two people wait in the corridor.",People=[liv],
                    Arrivals=[new() {Held=new("chart","liv"),Passage="Liv carries the chart."}],
                    Actions=[Go("follow","follow the clerk outside","quay"),
                        new() {Id="ask-liv",Label="ask Liv about the chart",Held=new("chart","liv"),Passage="Liv turns the page."}]},
                new() {Id="quay",Title="Quay",Location="Quay",ViewpointId="clerk",ViewpointName="The clerk",Passage="The clerk reaches the water.",Fixtures=[fixture],
                    Arrivals=[new(){Requires=["lit"],Passage="The lamp shines over the quay."}, new(){Requires=["dark"],Passage="The lamp is dark."}],
                    Actions=[new(){Id="read",Label="read the signal",Requires=["lit"],Passage="The mark is visible."},
                        new(){Id="search",Label="look for the signal",Requires=["dark"],Passage="The clerk waits."},Go("finish","walk home","end")]},
                new() {Id="end",Title="Home",Location="Home",Passage="The door closes.",Ending=true}]
        };
    }
}
