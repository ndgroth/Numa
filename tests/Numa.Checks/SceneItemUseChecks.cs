using System.Text.Json;
using Numa.Core;

namespace Numa.Checks;

internal static class SceneItemUseChecks
{
    private const string Placement = "A strip of leftover bacon lies on the step.";
    private static readonly SceneItemUse Eat = new("strip","Eat the leftover bacon","The last salty crumb disappears.")
        { Aliases=["Eat the scrap"] };
    private static readonly SceneItemUse Ring = new("chime","Nudge the chime","The chime rings.",false);

    internal static void Run()
    {
        var book = Build([Eat,Ring,new("tag","Rattle the tag","The brass rattles.",false),
            new("pass","Scan the pass","The pass flashes.",false)]);
        var state = StoryEngine.Start(book);
        var scene = book.Scenes[0];
        var use = StoryEngine.Available(book,state).Single(a => a.Label == Eat.Label);
        Check.That(new[] { use.Id, Eat.Label, "I eat the leftover bacon.", "I eat the scrap!" }.All(command =>
                StoryEngine.ResolveCustom(book,state,command) == use.Id && PhysicalItems.NamesUse(book,scene,command)) &&
            StoryEngine.ResolveCustom(book,state,"I eat the leftover bacon and leave") is null &&
            StoryEngine.ResolveCustom(book,state,"Scan the pass") is null &&
            StoryEngine.ResolveCustom(book,state,"Read the brass tag") is null &&
            StoryEngine.ResolveCustom(book,state,"Rattle the tag") is not null &&
            !IncidentalActions.CanAttempt(book,scene,state,IncidentalActions.ParsePickup("take the leftover bacon")!),
            "a restricted viewpoint gets its own exact actions without acquiring another actor's item or every global verb");

        var ate = StoryEngine.Apply(book,state,use.Id);
        var used = ate.PersonalItems.Single(i => i.SourceId=="strip");
        Check.That(used is { Consumed:true, HolderId:null, Placement:null, Container:null } && used.Id != Guid.Empty &&
            state.PersonalItems.All(i => i.SourceId != "strip") && ate.Revision == 1 && ate.Minute == state.Minute+1 &&
            ate.Turns.Single().Passage == Eat.Passage &&
            IncidentalActions.SurfaceObjects(scene,ate).All(i => i.Name != used.Name) &&
            SceneContinuity.Passage(scene,ate) == "The step is empty." &&
            StoryEngine.ResolveCustom(book,ate,"I eat the scrap") is null && PhysicalItems.NamesUse(book,scene,"I eat the scrap"),
            "one direct use consumes the original placement and updates its location claim without a pickup turn");
        Check.Throws<InvalidOperationException>(() => StoryEngine.Apply(book,ate,use.Id),
            "a stale action id cannot consume the same prop again");
        var restored = JsonSerializer.Deserialize<Reading>(JsonSerializer.Serialize(ate))!;
        var again = StoryEngine.Apply(book,StoryEngine.Apply(book,restored,"leave"),"return");
        Check.That(again.PersonalItems.Single(i => i.SourceId == "strip") == used &&
            StoryEngine.ResolveCustom(book,again,Eat.Label) is null,
            "save, reload and returning to the site cannot replenish a consumed item");

        var ring = StoryEngine.ResolveCustom(book,again,Ring.Label)!;
        var twice = StoryEngine.Apply(book,StoryEngine.Apply(book,again,ring),ring);
        Check.That(twice.PersonalItems.Single(i => i.SourceId=="chime") is
            { Consumed:false, HolderId:null, Placement.Surface:"rail" },
            "a reusable device stays on its surface and keeps one identity across uses");
        var stowed = state with { PersonalItems=state.PersonalItems.Select(i =>
            i.SourceId=="tag" ? i with { Container="pouch" } : i).ToList() };
        Check.That(StoryEngine.ResolveCustom(book,stowed,"Rattle the tag") is null &&
            PhysicalItems.NamesUse(book,scene,"I read the brass tag."),
            "an inaccessible stowed possession and an unapproved global use cannot bypass the local rules");
        CheckCustody();
        CheckValidation();
        Console.WriteLine("Passed viewpoint-specific item actions, direct consumption, repeat prevention and custody.");
    }

    private static void CheckCustody()
    {
        var book = Build([Eat],constrained:false);
        var start = StoryEngine.Start(book);
        var carry = IncidentalActions.PickUp(book,start,IncidentalActions.ParsePickup("take the leftover bacon")!).State;
        var held = carry.PersonalItems.Single(i => i.SourceId == "strip");
        var use = StoryEngine.ResolveCustom(book,carry,Eat.Label)!;
        var consumed = StoryEngine.Apply(book,carry,use).PersonalItems.Single(i => i.SourceId=="strip");
        Check.That(consumed.Consumed && consumed.Id==held.Id, "using a carried prop preserves its existing item id");
        var moved = IncidentalActions.TryPlace(book,book.Scenes[0],carry,"leave the leftover bacon on the rail")!.Value.State;
        var borrowed = carry with { PersonalItems=carry.PersonalItems.Select(i =>
            i.Id==held.Id ? i with { LentBy="keeper" } : i).ToList() };
        Check.That(StoryEngine.ResolveCustom(book,moved,Eat.Label) is null &&
            StoryEngine.ResolveCustom(book,borrowed,Eat.Label) is null,
            "a moved prop or a loan cannot be consumed through the old placement");

        var legacy = Build(null,constrained:false,version:6);
        Check.That(StoryEngine.ResolveCustom(legacy,StoryEngine.Start(legacy),"Read the brass tag") is not null,
            "older books keep their ordinary edition-wide uses");
    }

    private static void CheckValidation()
    {
        Check.Throws<BookValidationException>(() => Build([Eat],constrained:false,version:6).Validate(),
            "contextual item uses require version 7");
        Check.Throws<BookValidationException>(() => Build([Eat with { ItemId="missing" }]).Validate(),
            "a contextual use must reference a local object");
        Check.Throws<BookValidationException>(() => Build([Eat, Ring with { Aliases=["I eat the scrap."] }]).Validate(),
            "overlapping use aliases cannot choose between two objects");
        Check.Throws<BookValidationException>(() => Build([Eat with { Label="Leave" }]).Validate(),
            "an item use cannot displace an authored action");
        Check.Throws<BookValidationException>(() => Build(Enumerable.Repeat(Eat,17).ToArray()).Validate(),
            "the per-scene use list is bounded");
        Check.That(new[] { Eat with { Label=new string('x',121) }, Eat with { Passage=new string('x',601) },
            Eat with { Aliases=[new string('x',121)] }, Eat with { Aliases=Enumerable.Repeat("x",9).ToArray() },
            Eat with { Passage=" " }, Eat with { Label="\n" } }.All(u => !u.IsValid),
            "Studio and package validation bound the same labels, aliases and outcomes");
    }

    private static BookEdition Build(IReadOnlyList<SceneItemUse>? uses,bool constrained=true,int version=7) => new()
    {
        Id="quay", Edition="1.0", Title="The quay", Description="At the quay.", Author="Writer", Cover="cover.png", FormatVersion=version,
        NarrativeStyle=new() { Perspective="Third person", Tense="Present", Tone="Quiet" }, IncidentalPolicy=new(),
        StartScene="steps", PhysicalItems=[new("brass tag") { UseVerb="read", UsePassage="The number is legible.", ConsumedOnUse=false }],
        Scenes=[
            new()
            {
                Id="steps", Title="At the steps", Location="Wharf", PlaceId="wharf", Passage=Placement,
                ViewpointName="Pip", People=[new() { Id="keeper", Name="Ari" }], AllowIncidentalItems=true,
                Surfaces=["step","rail"], InitialPlacements=[new("strip","leftover bacon","step"),new("chime","chime","rail")],
                LocationClaims=[new("strip","wharf","step","p1",0,Placement,"The step is empty.")],
                Possessions=[new("tag","brass tag","protagonist"),new("pass","pass","keeper")],
                Capabilities=constrained ? new() { CanCarry=false, CanUseStorage=false, CanExchange=false } : null,
                ItemUses=uses, Actions=[new() { Id="leave",Label="Leave",Passage="The tide rises.",To="path" }]
            },
            new()
            {
                Id="path", Title="On the path", Location="Path", Passage="The tide is high.",
                Actions=[new() { Id="return",Label="Return",Passage="The steps are dry.",To="steps" }]
            }
        ]
    };
}
