using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class NaturalDialogueChecks
{
    internal static async Task RunAsync()
    {
        var root=Directory.CreateTempSubdirectory("numa-direct-dialogue-");
        try
        {
            var catalog=CommunicationChecks.WriteCatalog(root.FullName);
            var book=catalog.Current("landing");
            using var provider=new ProviderStub();
            using var http=new HttpClient(provider);
            var (offline,menu)=ProviderStub.Services(http,false);
            var store=new MemoryStore();
            const string owner="direct-dialogue";
            var reader=new ReaderLibrary(catalog,store,new TestIdentity(owner),offline,menu);
            var run=await reader.StartAsync(book.Book.Id);
            var preview=PreviewNavigation.Open(book,book.StartReading(null));
            foreach (var (request,words) in new (string,string)[]
            {
                ("Ask Echo, Are we late?","Are we late?"),
                ("I tell Echo in Lume: Don’t sign; wait and then see.","Don’t sign; wait and then see."),
                ("Je demande à Echo en Lume : Où vont-ils ?","Où vont-ils ?"),
                ("Je dis à Echo : Ne pars pas.","Ne pars pas.")
            })
            {
                run=await reader.CustomAsync(run.Id,run.Revision,request,run.SubmissionId);
                preview=await PreviewNavigation.AdvanceAsync(book,preview,null,request,()=>null);
                Check.That(run.Paragraphs.Single()==$"“{words}”" && preview.Moments[^1].Text==run.Paragraphs.Single() &&
                    preview.State.CharacterMemories.Any(m=>m.Revision==preview.State.Revision && m.CharacterId=="echo" &&
                        m.Kind=="heard-from" && m.Item==words && m.Language=="Lume"),
                    "direct speech is one exact utterance in the shared language in both surfaces");
            }
            var (enabled,_)=ProviderStub.Services(http,true);
            var live=new ReaderLibrary(catalog,store,new TestIdentity(owner),enabled,menu);
            foreach (var invalid in new[]{ "Ask Rei, Can you hear me?", "Ask Missing, Hello?", "Tell Echo in Tun: Hello.",
                "Tell Echo and Rei: Hello.", "Ask Echo, no question", "Demander à Rei de l’aide", "Ask Rei about the landing" })
                await Check.ThrowsAsync<InvalidOperationException>(()=>live.CustomAsync(run.Id,run.Revision,invalid),
                    "unavailable, malformed and misdirected speech cannot start generation");
            Check.That(provider.Calls==0 && (await reader.GetAsync(run.Id)).Revision==run.Revision,
                "rejections cost no request and create no turn");
            foreach (var request in new[]{"Ask Echo about the landing","Ask Echo for help","Je demande à Echo de l’aide",
                "Parler à Echo au sujet du bateau"})
            {
                IReadOnlyList<string> suggestions;
                try
                {
                    await reader.CustomAsync(run.Id,run.Revision,request);
                    throw new InvalidOperationException("Indirect speech was committed without confirmation.");
                }
                catch (ClarificationNeeded ex) { suggestions=ex.Options; }
                var suggestion=suggestions.Single();
                var parsed=CharacterDialogue.QuotedRequest(book.Scene("dock"),suggestion);
                Check.That(parsed?.Target=="echo" && parsed?.Words.EndsWith('?')==true &&
                    (await reader.GetAsync(run.Id)).Revision==run.Revision,"indirect speech offers a question without a receipt");
                run=await reader.CustomAsync(run.Id,run.Revision,suggestion);
                Check.That(run.Paragraphs.Single()==$"“{parsed!.Value.Words}”","confirmation speaks exactly the displayed question");
            }
            var sole=new Scene { People=[new() { Id="first",Name="Ren",CanConverse=true }] };
            Check.Throws<ClarificationNeeded>(()=>CharacterDialogue.ClarifyIndirect(sole,"Ask for help"),
                "even a sole eligible recipient needs confirmation for a suggested question");
            var ambiguous=new Scene { People=[
                new() { Id="first",Name="Ren A",Aliases=["Ren"],CanConverse=true },
                new() { Id="second",Name="Ren B",Aliases=["Ren"],CanConverse=true }
            ] };
            try
            {
                CharacterDialogue.NaturalRequest(ambiguous,"Ask Ren, Are we there?");
                throw new InvalidOperationException("A shared alias picked a recipient.");
            }
            catch (ClarificationNeeded ex)
            {
                Check.That(ex.Options.Count==2 && ex.Options.All(o=>CharacterDialogue.QuotedRequest(ambiguous,o)?.Words=="Are we there?"),
                    "a shared alias offers two addressable options with unchanged words");
            }
            Console.WriteLine("Passed exact bilingual dialogue, recipient checks and confirmation-only indirect requests.");
        }
        finally { root.Delete(true); }
    }
}
