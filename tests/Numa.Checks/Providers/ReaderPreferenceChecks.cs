using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ReaderPreferenceChecks
{
    internal static async Task RunAsync()
    {
        var catalog=ProviderAccountingChecks.CreateCatalog("""
            {"id":"orchard","edition":"1.0","title":"The Orchard","author":"Fixture","description":"An inspection.",
             "cover":"cover.png","startScene":"orchard","scenes":[
             {"id":"orchard","title":"Orchard","location":"Farm","passage":"An empty basket stood under the tree.",
              "actions":[{"id":"listen","label":"Listen to the branches","quiet":true,"passage":"Leaves rustled."},
                         {"id":"leave","label":"Cross the orchard","passage":"I left.","to":"gate"}]},
             {"id":"gate","title":"Gate","location":"Farm","passage":"The gate stood open.","ending":true}]}
            """u8.ToArray());
        var book=catalog.Latest.Single().Book;
        using var provider=new ProviderStub();
        using var http=new HttpClient(provider);
        var (writer,menus)=ProviderStub.Services(http,false);
        var store=new MemoryStore();
        var library=new ReaderLibrary(catalog,store,new TestIdentity("guest"),writer,menus);
        var start=await library.StartAsync(book.Id);
        Task<ReadingView> Set(ReadingView v,ReaderPreference p)=>library.WithSnapshot(v).SetReadingPreferenceAsync(v.Id,v.Revision,p);
        var current=await Set(start,ReaderPreference.Adaptive);
        Check.That(current.Choices.SequenceEqual(start.Choices) && current.History.Count==1 &&
            current.Generation==GenerationSettings.Authored && current.Minute==start.Minute,
            "A reader preference changed the current page or enabled generation.");
        for(int i=1;i<=8;i++)
        {
            current=await library.WithSnapshot(current).ChooseAsync(current.Id,current.Revision,"listen",current.SubmissionId);
            Check.That(current.Pattern.Decisions==i && (current.Pattern.Pace=="auto")== (i<8),
                "Individual decisions must be measured only within this reading and viewpoint.");
        }
        var restored=await library.GetAsync(current.Id);
        var fork=await library.ForkAsync(restored.Id,3);
        Check.That(restored.Pattern is { Decisions:8,Exploration:8,Pace:"reflective" } &&
            fork.Pattern.Decisions==3 && fork.Preference==ReaderPreference.Adaptive,
            "Learned interests drifted after reload or included the abandoned future of a fork.");
        var state=restored.Snapshot!.Save.State;
        var skipped=state with { Turns=state.Turns.Select((t,i)=>i==0 ? t with {Offered=["leave"]} : t).ToList() };
        Check.That(ReaderPattern.Learn(book,skipped).Decisions==7,"A forced choice trained the pattern.");
        var identity=book.WithProfileIdentities(new Dictionary<string,IReadOnlyDictionary<int,string>>
            { ["protagonist"]=new Dictionary<int,string>{{0,"A"},{2,"B"}} });
        Check.That(ReaderPattern.Learn(identity,state with {SceneId="gate"}).Decisions==0,
            "An unrelated scene inherited the previous pattern.");
        var eligible=StoryEngine.Available(book,state).Select(a=>a.Id).ToArray();
        foreach (var selection in Enum.GetValues<ReaderPreference>())
        {
            current=await Set(current,selection);
            Check.That(current.Preference==selection && current.History.Count==restored.History.Count &&
                current.Minute==restored.Minute && current.Choices.SequenceEqual(restored.Choices) &&
                eligible.SequenceEqual(StoryEngine.Available(book,current.Snapshot!.Save.State).Select(a=>a.Id)),
                "A preference changed eligibility, time or the saved menu.");
        }
        var reset=await Set(current,ReaderPreference.Standard);
        Check.That(reset.Pattern.Decisions==0 && reset.Pattern.Pace=="auto" && reset.Guidance=="standard",
            "Standard mode did not stop preference learning.");
        Console.WriteLine("Passed opt-in preferences, exclusions, overrides, replay, fork and action eligibility.");
    }
}
