using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class Inspection20Checks
{
    internal static async Task RunAsync()
    {
        var catalog=ProviderAccountingChecks.CreateCatalog("""
            {"id":"studio-drawer","edition":"1.0","formatVersion":20,"title":"The drawer","author":"Fixture",
             "description":"Two paths through a studio.","startScene":"hall","cover":"cover.png","incidentalPolicy":{},
             "narrativeStyle":{"tense":"Present","perspective":"First person","tone":"Quiet"},
             "facts":[{"id":"stored","kind":"event","label":"A sketch is in the drawer."}],
             "scenes":[
                {"id":"hall","title":"Hall","location":"Studio","viewpointName":"Jo","passage":"A sketch lies on the desk.",
                 "actions":[{"id":"file","label":"File the sketch","passage":"I put it away.","add":["stored"],"to":"desk"},
                            {"id":"keep","label":"Keep the sketch","passage":"I fold it.","to":"desk"}]},
                {"id":"desk","title":"Desk","location":"Studio","viewpointName":"Jo","passage":"The drawer is shut.",
                 "actions":[{"id":"inspect","label":"Search the drawer","passage":"I look inside.","minutes":1,
                    "inspection":{"fact":"stored","found":"The sketch is inside.","absent":"The drawer is empty.","topic":"the drawer"}},
                    {"id":"leave","label":"Leave the studio","passage":"I walk outside.","to":"end"}]},
                {"id":"end","title":"Outside","location":"Street","viewpointName":"Jo","passage":"I walk home.","ending":true}]}
            """u8.ToArray());
        using var provider=new ProviderStub();
        using var http=new HttpClient(provider);
        var (writer,menus)=ProviderStub.Services(http,false);
        var reader=new ReaderLibrary(catalog,new MemoryStore(),new TestIdentity("reader-a"),writer,menus);
        var start=await reader.StartAsync(catalog.Latest.Single().Book.Id);
        var filed=await reader.ChooseAsync(start.Id,start.Revision,"file",start.SubmissionId);
        var fork=await reader.ForkAsync(filed.Id,0);
        var kept=await reader.ChooseAsync(fork.Id,fork.Revision,"keep",fork.SubmissionId);
        Check.That(filed.Choices.SequenceEqual(kept.Choices) && filed.Choices.Any(c=>c.Id=="inspect"),
            "The inspection menu disclosed a hidden outcome.");
        foreach (var branch in new[] { filed,kept })
        {
            var restored=await reader.GetAsync(branch.Id);
            var outcome=await reader.CustomAsync(restored.Id,restored.Revision,"Search the drawer",restored.SubmissionId);
            var expected=branch.Id==filed.Id ? "The sketch is inside." : "The drawer is empty.";
            Check.That(outcome.Paragraphs.Any(p=>p.Contains(expected)) && outcome.Minute==restored.Minute+1 &&
                outcome.Snapshot!.Save.State.Turns[^1].ActionId=="inspect" && provider.Calls==0,
                "A reloaded fork must resolve the inspection against its own current facts.");
        }
        Console.WriteLine("Passed hidden inspection outcomes, independent forks and reload.");
    }
}
