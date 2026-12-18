using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;

namespace Numa.Checks;

internal static class PossessionChecks
{
    internal static void Run()
    {
        const string text = "Ada held the chart. Liv carried the key.";
        var source = new ImportedBook("ferry.pdf", new string('b', 64), 1, [new(1, "The cabin", [new("p1",1,1,text)])], []);
        var cite = new StudioEvidence("p1",text);
        var setting = new SettingProfile("A sailing port", "The quay", ["Ships move under sail."], [], [cite]);
        var cast = new[] { "Ada", "Liv" }.Select(name => new CastProfile(name.ToLowerInvariant(),name,[],"A ferry clerk.",
            "Prepare the ferry.", "Careful with the chart.", [cite])).ToList();
        var move = new SceneChoice("Go on deck", "The bell rings.", "",null,null,"","");
        AdaptedScene Episode(string role, string other) => new(1,1,role,"The tide turns","Cabin",text,[other],["Ready for work."],[cite],[],[move])
            { PlaceId = "ferry-cabin", EncounterId = "tide", Surfaces = ["desk"] };
        var ada = Episode("ada","liv");
        var liv = Episode("liv","ada");
        var path = Directory.CreateTempSubdirectory("numa-props-");
        try
        {
            BookEdition Compile(string version, AdaptedScene first, AdaptedScene second)
            {
                var location = Path.Combine(path.FullName,version);
                EditionCompiler.Write(location, "ferry", version,"The ferry","Writer",new(setting,cast,[first,second]),source,["ada","liv"]);
                return StoryPackage.Load(location).Book;
            }
            var book = Compile("1.0",ada,liv);
            var opening = StoryEngine.Start(book,"as-ada");
            Check.That(opening.PersonalItems.Count==2 && opening.PersonalItems.Any(i => i.HolderId=="liv" && i.Name=="key"),
                "an ordinary cited encounter supplies its own possessions and initial holders");
            var key = opening.PersonalItems.Single(i=>i.Name=="key").SourceId!;
            var chart = opening.PersonalItems.Single(i=>i.Name=="chart").SourceId!;
            var trade = move with { Label="Trade the chart for the key", Exchange = new("liv",chart,key) };
            book = Compile("1.1",ada with { Choices=[trade,move] },liv);
            opening = StoryEngine.Start(book,"as-ada");
            var choose = StoryEngine.Available(book,opening).Single(a => a.Exchange is not null);
            var accepted = StoryEngine.Apply(book,opening,choose.Id);
            var declined = StoryEngine.Apply(book,opening,"role.ada.1.choice.2");
            Check.That(accepted.PersonalItems.Single(i=>i.SourceId==key).HolderId=="ada" &&
                declined.PersonalItems.Single(i=>i.SourceId==key).HolderId=="liv" &&
                accepted.PersonalItems.Select(i=>i.Id).SequenceEqual(declined.PersonalItems.Select(i=>i.Id)),
                "the same two physical copies follow the chosen terms");
            var changed = opening with { PersonalItems=opening.PersonalItems.Select(i=>i.SourceId==chart ? i with { HolderId=null,
                Placement=new("ferry-cabin","desk","on") } : i).ToList() };
            Check.That(!StoryEngine.Available(book,changed).Any(a=>a.Exchange is not null),
                "a trade cannot promise an object already set down");
            var saved = JsonSerializer.Deserialize<Reading>(JsonSerializer.Serialize(changed))!;
            var other = StoryEngine.Apply(book,saved,"switch-role-role.liv.1");
            Check.That(other.PersonalItems.Count==2 && other.PersonalItems.Single(i=>i.SourceId==chart).Placement?.Surface=="desk",
                "a second viewpoint comes upon the earlier placement after resume");
        }
        finally { path.Delete(true); }
    }
}
