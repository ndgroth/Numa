using System.Text.Json;
using Numa.BookStudio;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class DialogueInputChecks
{
    internal static async Task RunAsync(IReadingStore? database = null)
    {
        var root = Directory.CreateTempSubdirectory("numa-dialogue-input-");
        var store = database ?? new MemoryStore();
        var owner = "dialogue-input-" + Guid.NewGuid().ToString("N");
        Guid? created = null;
        try
        {
            var catalog = CommunicationChecks.WriteCatalog(root.FullName);
            var book = catalog.Current("landing");
            using var provider = new ProviderStub();
            using var http = new HttpClient(provider);
            var (writer, menu) = ProviderStub.Services(http, false);
            ReaderLibrary Reader() => new(catalog, store, new TestIdentity(owner), writer, menu);
            var start = await Reader().StartAsync(book.Book.Id);
            created = start.Id;
            Check.That(start.DialogueModes.Select(m => m.Id).SequenceEqual(["speech:Tun", "speech:Lume", "signal"]) &&
                start.DialoguePartners.Single(p => p.Id=="spark").Modes.Select(m => m.Id).SequenceEqual(["speech:Lume","signal"]) &&
                start.DialoguePartners.All(p => p.Id!="visitor") &&
                start.Contacts.Single(p => p.Id=="visitor").Modes is [{ Signal:true }],
                "spoken options are specific to the listener and separate from gesture-only contact");
            const string words = "A bell is ringing.";
            Task<ReadingView> Submit(string mode) =>
                Reader().SpeakAsync(start.Id,start.Revision,"echo",words,start.SubmissionId,mode);
            await Check.ThrowsAsync<InvalidOperationException>(() => Submit("speech:Tun"),
                "an incompatible language fails before claiming the submission token");
            var untouched = await store.GetAsync(owner,start.Id);
            Check.That(untouched.Revision == 0 && untouched.Save.State.Turns.Count == 0 &&
                untouched.Save.State.CharacterMemories.Count == 0 && untouched.Save.LastSubmission is null,
                "failed dialogue does not create memories, history or a receipt");
            var spoken = await Submit("speech:Lume");
            var replay = await Submit("speech:Lume");
            var stored = await store.GetAsync(owner, start.Id);
            Check.That(stored.Save.LastSubmission?.DialogueMode == "speech:Lume" &&
                stored.Save.State.CharacterMemories.Any(m => m.CharacterId == "echo" && m.Language == "Lume" && m.Item == words) &&
                stored.Revision == 1 && replay.Revision == spoken.Revision && replay.History.SequenceEqual(spoken.History),
                "a persisted dialogue retry includes the selected language and commits exactly once");
            await Check.ThrowsAsync<InvalidOperationException>(() => Submit("speech:Tun"),
                "a different language cannot reuse the previous dialogue receipt");
            await Check.ThrowsAsync<InvalidOperationException>(() => Submit("signal"),
                "a gesture cannot replay a spoken submission with identical text");
            var preview = PreviewNavigation.Open(book,book.StartReading(null));
            var studio = await PreviewNavigation.AdvanceAsync(book,preview,null,words,()=>null,"echo",mode:"speech:Lume");
            Check.That(studio.Moments[^1].Text == spoken.History[^1].Text &&
                studio.State.CharacterMemories.SequenceEqual(stored.Save.State.CharacterMemories),
                "Studio and the reader submit the selected language to the same engine");
            // Typed dialogue follows the same constraints as selecting a recipient.
            // A second custom turn would otherwise qualify for a generated side scene.
            var (online,_) = ProviderStub.Services(http,true);
            var enabled = new ReaderLibrary(catalog,store,new TestIdentity(owner),online,menu);
            const string denied = "Tell Rei, “Wait.”";
            await Check.ThrowsAsync<InvalidOperationException>(() => enabled.CustomAsync(start.Id,spoken.Revision,denied),
                "a recipient without a shared language cannot be addressed via a custom request");
            await Check.ThrowsAsync<InvalidOperationException>(() => PreviewNavigation.AdvanceAsync(book,studio,null,denied,()=>online),
                "the preview applies the same dialogue restriction");
            await Check.ThrowsAsync<InvalidOperationException>(() => enabled.CustomAsync(start.Id,spoken.Revision,"I talk to Rei"),
                "free-form dialogue with an incompatible contact cannot become a generated detour");
            await Check.ThrowsAsync<InvalidOperationException>(() => enabled.CustomAsync(start.Id,spoken.Revision,"Tell Echo in Tun, “Wait.”"),
                "an explicit language in a custom request cannot silently switch to a different language");
            Check.That(provider.Calls == 0 && (await store.GetAsync(owner,start.Id)).Revision == spoken.Revision,
                "blocked speech does not call a model or invite a detour");
            const string request = "Tell Echo, “Wait.”";
            var quoted = await Reader().CustomAsync(start.Id,spoken.Revision,request);
            var custom = await PreviewNavigation.AdvanceAsync(book,studio,null,request,()=>null);
            Check.That(custom.State.Turns[^1].ActionId == "speak-to-character" &&
                quoted.History[^1].Text == custom.Moments[^1].Text &&
                custom.State.CharacterMemories.Any(m=>m.CharacterId=="echo" && m.Language=="Lume" && m.Item=="Wait."),
                "an unqualified quote defaults to a language both participants understand");
            var next = await Reader().ChooseAsync(start.Id,quoted.Revision,"follow");
            Check.That(next.DialogueModes is [{ Signal:true }] && next.DialoguePartners.Count == 0 &&
                next.Contacts.Any(p => p.Id == "protagonist"),
                "switching to a nonverbal viewpoint retains the recipient and removes speech options");
            await Check.ThrowsAsync<InvalidOperationException>(() => Reader().SpeakAsync(next.Id,next.Revision,
                "protagonist",words,next.SubmissionId,"speech:Lume"),"a forged speech option fails after switching viewpoints");
            var action = await Reader().SpeakAsync(next.Id,next.Revision,"protagonist","tilts an ear.",next.SubmissionId);
            Check.That(action.Revision == next.Revision + 1 && action.Passage.All(b => b.VoicedLength == 0),
                "a signal defaults correctly without a language field and does not play as spoken words");
            var oldReceipt = new TurnSubmission(Guid.NewGuid(),0,null,false,"echo",null);
            var json = JsonSerializer.Serialize(oldReceipt,JsonSerializerOptions.Web);
            Check.That(!json.Contains("dialogueMode") &&
                JsonSerializer.Deserialize<TurnSubmission>(json,JsonSerializerOptions.Web) == oldReceipt,
                "older receipts retain their original serialized shape");
        }
        finally
        {
            if (created is { } id) await store.DeleteAsync(owner,id);
            root.Delete(true);
        }
    }
}
