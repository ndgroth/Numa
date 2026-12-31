using System.Text;
using System.Text.Json;
using Numa.Core;
using Numa.Intelligence;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class PersistentEditionChecks
{
    private const string Owner="projection-reader",Digest="projection-test";
    private const string First="Ari winds the spring.",Second="Ari moves the lever.";
    private const string Anchor="The crimson sail tilts against the skyline.";
    private const string East="East lantern alight.",West="West lantern alight.";

    private static PublishedBook Edition()
    {
        var book=new BookEdition
        {
            Id="coastal-ledger",Title="Along the cliffs",Author="Fixture",Description="A night watch.",
            FormatVersion=BookEdition.AuthorPolicyFormat,Edition="1.0",Cover="cover.png",StartScene="hut",
            IncidentalPolicy=new(),NarrativeStyle=new() { Tense="Present",Perspective="Third",Tone="Quiet" },
            AuthorPolicy=new() { PassageDependencies=[new("hut","v3","cliff-209",Anchor)] },
            Facts=[
                new() { Id="lantern-fixture-east",Kind="event",Label=East,ReaderVisible=true },
                new() { Id="lantern-fixture-west",Kind="event",Label=West,ReaderVisible=true }
            ],
            Scenes=[
                new() {Id="hut",Title="Hut",Location="Station",Chapter=1,ViewpointName="Ari",Passage="A pendulum swings.",
                    Actions=[
                        new() {Id="v3",Label="Wind the spring",Passage=First,Forbids=["lantern-fixture-east"],Add=["lantern-fixture-east"]},
                        new() {Id="m8",Label="Shift the lever",Passage=Second,Requires=["lantern-fixture-east"],
                            Forbids=["lantern-fixture-west"],Add=["lantern-fixture-west"]},
                        new() {Id="p2",Label="Release the spring",Passage="The spring unwinds.",
                            Requires=["lantern-fixture-east"],Remove=["lantern-fixture-east"]},
                        new() {Id="q6",Label="Count another beat",Passage="Ari counts another beat.",Minutes=1},
                        new() {Id="d9",Label="Take the path",Passage="Ari hurries outside.",To="cliff-2"}
                    ]}
            ]
        };
        for (int chapter=2;chapter<=212;chapter++)
            book.Scenes.Add(new()
            {
                Id=$"cliff-{chapter}",Chapter=chapter,Title="Cliffs",Location="Beach",ViewpointName="Ari",
                Passage=chapter==209 ? Anchor : "Clouds roll across the sea.",Ending=chapter==212,
                Arrivals=chapter==210 ? [new() {Requires=["lantern-fixture-east"],Passage=East}] :
                    chapter==211 ? [new() {Requires=["lantern-fixture-west"],Passage=West}] : [],
                Actions=chapter==212 ? [] : [new() {Id="n7",Label="Advance",Passage="Ari walks.",To=$"cliff-{chapter+1}"}]
            });
        book.Validate();
        return new(book,new(),Digest,new Dictionary<string,string>());
    }

    internal static async Task RunAsync()
    {
        var edition=Edition();
        var book=edition.Book;
        var engine=new ReaderTurn(()=>null,(b,s,_)=>Task.FromResult(MenuComposer.Local(b,s)),(_,_,_)=>null);
        var state=edition.StartReading(null);
        var initial=ReaderTurn.Open(edition,state,MenuComposer.Local(edition,state)) with
        {
            Generation=new(GenerationMode.FullyDynamic,20,50) {Model=ReadingModelOption.LocalId,ReconcilePassages=true}
        };
        Task<SavedRun> Move(SavedRun from,string id)=>engine.AdvanceAsync(edition,from,
            new(Guid.NewGuid(),from.State.Revision,id,false,null,null),null);
        ReadingJob Job(SavedRun save)=>new(Owner,state.Id,save.State.Revision,Digest,Guid.NewGuid());
        static SavedRun Tail(SavedRun save)=>JournalWindow.From(new(save,save.State.Revision,DateTimeOffset.UtcNow),
            null,JournalWindow.Limit).Save;
        async Task<ChapterPlan> Prepare(SavedRun save,ChapterPlan? prior,SavedRun? history=null)
        {
            using var bus=new AgentBus(Job(save));
            var result=await ChapterAgents.PrepareAsync(bus,book,Tail(save),prior,default,history:history);
            Check.That(result.Compatible(book,save.State,bus.Identity),"A confirmed working plan failed its own validation.");
            return result;
        }
        static ChapterPlan Reload(ChapterPlan saved)
        {
            var data=JsonSerializer.SerializeToUtf8Bytes(saved,JsonSerializerOptions.Web);
            var raw=Encoding.UTF8.GetString(data);
            Check.That(data.Length<=StoredChapterPlan.MaximumBytes &&
                !new[]{First,Second,Anchor,East,West,"lantern-fixture-east","lantern-fixture-west"}.Any(raw.Contains),
                "A compact dependency map disclosed story material or exceeded its storage budget.");
            return JsonSerializer.Deserialize<ChapterPlan>(data,JsonSerializerOptions.Web)!;
        }

        var both=await Move(await Move(initial,"v3"),"m8");
        var first=await Prepare(both,null);
        Check.That(first.Expandable && first.Scanned?.Contains("cliff-209")==true &&
            first.Dependencies.Any(d=>d is {Chapter:209,CauseRevision:1,LinkIndex:0}) &&
            first.Focus.Single(f=>f.Chapter==209).Sentences is [{Revisions:[1]}] &&
            first.Scenes.Any(s=>s.WorkingText==East) && first.Scenes.Any(s=>s.WorkingText==West),
            "The explicit nonlexical link and distant conditional openings must join the first pass.");
        var resumed=await Prepare(both,Reload(first));
        Check.That(resumed.Horizon>first.Horizon && resumed.Focus.Single(f=>f.Chapter==209).Revision==2,
            "An interrupted sweep rescanned the saved focus or lost its continuation.");
        var current=both;
        for (int i=0;i<80;i++) current=await Move(current,"q6");
        var middle=await Prepare(current,resumed);
        for (int i=0;i<80;i++) current=await Move(current,"q6");
        var old=await Prepare(current,Reload(middle));
        Check.That(old.CauseMap?.Count==2 && old.Dependencies.Any(d=>d is {Chapter:210,CauseRevision:1}) &&
            old.Dependencies.Any(d=>d is {Chapter:211,CauseRevision:2}) &&
            old.Dependencies.Any(d=>d is {Chapter:209,CauseRevision:1,LinkIndex:0}) &&
            old.Focus.Single(f=>f.Chapter==209).Sentences is [{Revisions:[1]}],
            "The 128-turn window displaced a live earlier cause.");
        var cold=await Prepare(current,null,current);
        Check.That(cold.Dependencies.Any(d=>d is {Chapter:210,CauseRevision:1}) &&
            cold.Focus.Single(f=>f.Chapter==209).Sentences is [{Revisions:[1]}],
            "A cold start with an intact authorized journal failed to reconstruct earlier dependency evidence.");
        var restored=await Move(current,"p2");
        var revised=await Prepare(restored,Reload(old));
        Check.That(revised.CauseMap?.Count==1 && revised.Dependencies.All(d=>d.Chapter!=210) &&
            revised.Dependencies.Any(d=>d is {Chapter:211,CauseRevision:2}) &&
            revised.Scenes.All(s=>s.Chapter!=210) &&
            revised.Scenes.Single(s=>s.Chapter==211) is {Revision:2,Passage:West} &&
            revised.Dependencies.Any(d=>d is {Chapter:209,CauseRevision:1}),
            "Reversal must remove a live effect, preserve unrelated work and keep evidence that the earlier action happened.");
        var sibling=await Prepare(await Move(initial,"q6"),null);
        Check.That(sibling.Dependencies.Count==0 && sibling.Focus.Count==0 && sibling.Scenes.Count==0,
            "An unselected movement activated a different reading's dependency.");
        Console.WriteLine("Passed distant policy links, 162-turn rebase, compact recovery and selective reversal.");
    }
}
