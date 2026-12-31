using System.Security.Cryptography;
using System.Text.Json;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class LibraryFolderChecks
{
    internal static async Task RunAsync()
    {
        var root=Directory.CreateTempSubdirectory("numa-library-folders-");
        try
        {
            var books=Directory.CreateDirectory(NumaDataPaths.Books(root.FullName)).FullName;
            string Package(string path,string id,string edition)
            {
                Directory.CreateDirectory(path);
                File.WriteAllBytes(Path.Combine(path,"book.json"),JsonSerializer.SerializeToUtf8Bytes(new {id,edition}));
                return path;
            }
            const string id="the-crossing";
            var old=Package(Path.Combine(books,id,"1.7"),id,"1.7");
            var newer=Package(Path.Combine(books,id,"1.12"),id,"1.12");
            Check.That(NumaDataPaths.FindPublication(books,id)==new LocalPublication(newer,"1.12"),
                "Without a registration the highest numeric publication remains readable.");
            var register=Path.Combine(books,"collection.json");
            var current=Path.Combine(books,"Book02TheRiver");
            Directory.CreateDirectory(current);
            File.WriteAllText(Path.Combine(current,"manuscript.md"),"The crossing");
            var row=new {number=2,bookId=id,folder="Book02TheRiver"};
            void Write(object value)=>File.WriteAllBytes(register,JsonSerializer.SerializeToUtf8Bytes(value));
            Write(new[]{row});
            Check.That(NumaDataPaths.FindPublication(books,id)==null,
                "A registered manuscript without Publication cannot silently use a legacy package.");
            var active=Package(Path.Combine(current,"Publication"),id,"2.0");
            Check.That(NumaDataPaths.FindPublication(books,id)==new LocalPublication(active,"2.0") &&
                Program.TestEditionPath(books,id,"2.0")==active,
                "A stable title ID must resolve the folder declared by the register.");
            Check.Throws<InvalidOperationException>(()=>Program.TestEditionPath(books,id,"1.7"),
                "A pinned request cannot open a different edition.");
            foreach(var name in new[]{"Assets","World","Teasers","Authoring"})
            {
                var path=Directory.CreateDirectory(Path.Combine(active,name)).FullName;
                Check.That(StoryPackage.ContentDirectory(active,name.ToLowerInvariant())==path,
                    "Publication folders must retain their canonical spelling.");
                Directory.Delete(path);
            }
            Write(new[]{new{number=2,bookId=id,folder="../outside"}});
            Check.Throws<InvalidDataException>(()=>NumaDataPaths.FindPublication(books,id),"Invalid folder name");
            Write(new[]{row,row});
            Check.Throws<InvalidDataException>(()=>NumaDataPaths.FindPublication(books,id),"Ambiguous book mapping");
            Write(new[]{row});
            Package(active,"someone-else","2.0");
            Check.Throws<InvalidDataException>(()=>NumaDataPaths.FindPublication(books,id),"Different ID under Publication");
            Package(active,id,"2.0");
            var hash=SHA256.HashData(File.ReadAllBytes(Path.Combine(active,"book.json")));
            var saved=new PostgresReadingStore.RetiredPackage(active,id,"2.0",
                new Dictionary<string,byte[]>{{"book.json",hash}});
            var edited=Path.Combine(active,"editor.txt");
            File.WriteAllText(edited,"User edits");
            var stage=Package(Path.Combine(root.FullName,"Stage"),id,"3.0");
            await Check.ThrowsAsync<IOException>(()=>saved.ReplaceAsync(stage,"3.0"),"Untracked work would be overwritten");
            Check.That(File.ReadAllText(edited)=="User edits" && Directory.Exists(stage),"Review must preserve both inputs.");
            File.Delete(edited);
            await Check.ThrowsAsync<InvalidDataException>(()=>saved.ReplaceAsync(stage,"4.0"),"Wrong candidate edition");
            var previous=await saved.ReplaceAsync(stage,"3.0");
            await Check.ThrowsAsync<InvalidDataException>(()=>saved.RemoveVerifiedFilesAsync(),"Old cleanup reached new publication");
            await previous.RemoveVerifiedFilesAsync();
            Check.That(!Directory.Exists(previous.Folder) && NumaDataPaths.FindPublication(books,id)?.Edition=="3.0" &&
                File.Exists(Path.Combine(current,"manuscript.md")) && Directory.Exists(old),
                "Only the identified former publication may be removed.");
            Console.WriteLine("Passed registered library lookup, missing publication, pinned editions and protected replacement.");
        }
        finally {root.Delete(recursive:true);}
    }
}
