using Numa.Web.Services;

namespace Numa.Checks;

internal sealed partial class PrivateReadingFixture : MemoryStore,IPersonalTheoryStore
{
    private readonly Dictionary<(string Owner,Guid Reading,Guid Id),StoredTheory> threads=[];
    public Task<StoredTheory?> GetTheoryAsync(string owner,Guid reading,Guid id,CancellationToken token) =>
        Task.FromResult(threads.GetValueOrDefault((owner,reading,id)));

    public Task SaveTheoryAsync(string owner,Guid reading,int revision,StoredTheory next,StoredTheory? expected,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var key=(owner,reading,next.Note.Id);
        if (threads.GetValueOrDefault(key)!=expected) throw new InvalidOperationException("Stale theory.");
        threads[key]=next;
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<StoredTheory>> RemindersAsync(string owner,Guid reading,CancellationToken token)=>
        Task.FromResult<IReadOnlyList<StoredTheory>>(threads.Where(t=>t.Key.Owner==owner && t.Key.Reading==reading &&
            t.Value.State?.Remind==true).Select(t=>t.Value).ToArray());

    private sealed class Offline : IStoryProvider
    {
        public bool Enabled=>false;
        public Task<System.Text.Json.JsonElement?> AskAsync(StoryTask task,string instruction,object input,
            int maxTokens,CancellationToken token=default)=>throw new InvalidOperationException("Private work invoked a model.");
    }

    internal async Task<ReaderLibrary> LibraryAsync(string owner="reader")
    {
        var catalog=ProviderAccountingChecks.CreateCatalog("""
            {"id":"cabins","edition":"1.0","title":"The cabin","author":"Fixture","description":"An evening watch.",
             "cover":"cover.png","startScene":"cabin","scenes":[
             {"id":"cabin","chapter":1,"title":"Cabin","location":"Cabin","passage":"A wooden chair stood by the hatch.",
              "actions":[{"id":"close","label":"Close the hatch","passage":"The wooden chair creaked.","to":"ending"}]},
             {"id":"ending","chapter":2,"title":"Evening","location":"Cabin","passage":"The room was quiet.","ending":true}]}
            """u8.ToArray());
        var identity=await BookOwnerAsync(owner,"cabins");
        var offline=new Offline();
        return new(catalog,this,identity,new(offline),new(offline));
    }
}

internal static class PersonalTheoryChecks
{
    internal static async Task RunAsync()
    {
        var store=new PrivateReadingFixture();
        var reader=await store.LibraryAsync();
        var start=await reader.StartAsync("cabins");
        var mark=new PersonalMark(Guid.NewGuid(),0,1,3,PersonalMarkKind.Theory,"","The chair moved.");
        await reader.SaveMarkAsync(start,mark,0,7,default);
        var revised=mark with {Body="The hull shifted."};
        await reader.SaveMarkAsync(start,revised,0,7,default);
        var thread=await reader.ReviewTheoryAsync(start,mark.Id,0,7);
        Check.That(thread.Earlier is ["The chair moved."] && thread.Idea==revised.Body,
            "An edit discarded the reader's initial idea.");
        var reminder=await reader.EditTheoryAsync(start,mark.Id,thread.Version,0,7,new(TheoryChange.Reminders),null);
        var end=await reader.WithSnapshot(start).ChooseAsync(start.Id,start.Revision,"close",start.SubmissionId);
        var quote=AnnotationText.Read(end,1,0,4).First();
        Check.That((await reader.TheoryReminderAsync(end,0,4,[quote],default))?.Id==mark.Id &&
            await reader.TheoryReminderAsync(end,0,1,[quote],default)==null,
            "Only details in the visible text can resurface a private theory.");
        await Check.ThrowsAsync<ArgumentException>(()=>reader.EditTheoryAsync(end,mark.Id,reminder.Version,
            0,1,new(TheoryChange.Supports),quote),"An unread excerpt became evidence.");
        var linked=await reader.EditTheoryAsync(end,mark.Id,reminder.Version,0,4,new(TheoryChange.Supports),quote);
        Check.That(linked.Evidence is [{Supports:true}] &&
            (await reader.ReviewTheoryAsync(end,mark.Id,0,1)).Evidence.Count==0,
            "The mark lost its orientation or disclosed an unread passage.");
        var old=linked.Evidence.Single();
        var changed=await reader.EditTheoryAsync(end,mark.Id,linked.Version,0,4,new(TheoryChange.Reverse,old.Id),null);
        await Check.ThrowsAsync<InvalidOperationException>(()=>reader.EditTheoryAsync(end,mark.Id,linked.Version,0,4,
            new(TheoryChange.Unlink,old.Id),null),"A stale editor deleted a newer link.");
        var restored=await reader.EditTheoryAsync(end,mark.Id,changed.Version,0,4,new(TheoryChange.Restore,Index:0),null);
        var clear=await reader.EditTheoryAsync(end,mark.Id,restored.Version,0,4,new(TheoryChange.Unlink,old.Id),null);
        Check.That(changed.Evidence is [{Supports:false}] && restored.Idea==mark.Body && clear.Evidence.Count==0 &&
            (await reader.GetAsync(end.Id)).Revision==end.Revision && !ReaderLibrary.VisibleTheory(
                end with {ViewpointId="another"},mark,0,4),"Editing evidence changed the reading or crossed viewpoints.");
        var other=await store.LibraryAsync("other");
        await Check.ThrowsAsync<InvalidOperationException>(()=>other.ReviewTheoryAsync(end,mark.Id,0,4),
            "Private evidence crossed account boundaries.");
        Console.WriteLine("Passed private theories, edit history, visible evidence, reminders, stale edits and viewpoint isolation.");
    }
}
