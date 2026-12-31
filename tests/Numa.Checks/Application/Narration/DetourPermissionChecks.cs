using System.Text.Json;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class DetourPermissionChecks
{
    private const string Request = "Listen to the drops";
    private const string Original = "Rain draws fine lines on the glass. Lin waits near me.";
    private static readonly ReaderDetour Aside = new("A pause","Shelter","The drops drum against the roof.",
        [new("Listen again","The rhythm falters.")]);

    private static PublishedBook Edition(AuthorPolicy? policy)
    {
        var book = new BookEdition
        {
            Id="rain", Edition="1.0", Title="Rain", Description="A pause before dusk.", Author="Fixture",
            FormatVersion=BookEdition.AuthorPolicyFormat, AuthorPolicy=policy, Cover="cover.png", StartScene="shelter",
            IncidentalPolicy=new(), NarrativeStyle=new() { Tense="Present", Perspective="First person", Tone="Quiet" },
            Facts=[new() { Id="passed", Kind="knowledge", Label="The square is empty.", ReaderVisible=true }],
            Scenes=[
                new() { Id="shelter", Chapter=1, Title="A shower", Location="Shelter", ViewpointName="Alix",
                    Passage=Original, People=[new() { Id="lin", Name="Lin", CanConverse=true, SubjectName="Alix" }],
                    Actions=[new() { Id="walk", Label="Cross the square", Passage="I walk across the square.",
                        Add=["passed"], To="end" }] },
                new() { Id="end", Chapter=2, Title="Evening", Location="Square", ViewpointName="Alix",
                    Passage="There is no one here.", Ending=true }
            ]
        };
        return new(book,new(),"rain-fixture",new Dictionary<string,string>());
    }

    private static SavedRun Open(PublishedBook book) => ReaderTurn.Open(book,book.StartReading(null),
        [new("walk","Cross the square")]);
    private static Task<List<ChoiceCard>> Menu(PublishedBook book,Reading state) =>
        Task.FromResult(MenuComposer.Local(book,state));

    private sealed class Proposal : IStoryProvider
    {
        public bool Enabled => true;
        internal int Calls;
        internal bool Branch;
        internal bool? MayDiverge;
        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,
            CancellationToken cancellationToken=default)
        {
            Calls++;
            var prompt = JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
            if (task == StoryTask.Reasoning)
                return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(new { opening=true, choices=new[] { true } }));
            MayDiverge = prompt.GetProperty("permitDivergence").GetBoolean();
            var choices = Branch ? """
                [{"label":"Partir","outcome":"Je pars pour toujours.","commitment":"Je pars pour toujours.",
                  "next":[{"label":"Regarder","outcome":"La place disparaît."}]}]
                """ : """[{"label":"Listen again","outcome":"The rhythm falters."}]""";
            return Task.FromResult<JsonElement?>(JsonSerializer.Deserialize<JsonElement>($$"""
                {"accepted":true,"title":"A pause","location":"Shelter","passage":"The drops drum against the roof.",
                 "objectChanges":[],"choices":{{choices}}}
                """));
        }
    }

    internal static async Task RunAsync()
    {
        var provider = new Proposal();
        var writer = new StoryWriter(provider);
        foreach (var policy in new AuthorPolicy[]
        {
            new() { PreserveProse=true }, new() { AlternativeSequences=false }, new() { AdditionalDialogue=false },
            new() { NewCharacters=false }, new() { NewRelationships=false }, new() { HistoricalChanges=false },
            new() { AutonomousBehaviour=false }, new() { CentralDeaths=false }, new() { PersonalityChanges=false },
            new() { ProtectedScenes=["shelter"] }, new() { ProtectedCharacters=["lin"] }, new() { ProtectedFacts=["passed"] }
        })
        {
            var book = Edition(policy);
            var start = Open(book);
            Check.That(await writer.ImagineDetourAsync(book,start,Request) == null && provider.Calls == 0,
                "A restricted scene reached free-form generation.");
            var offered = start with { Moments=[start.Moments[0] with { OfferedDetour=Aside }] };
            await Check.ThrowsAsync<InvalidOperationException>(() => ReaderDetours.ContinueAsync(writer,offered,book,
                null,ReaderDetours.FollowDetour,Menu),"An older generated offer bypassed the edition's current permissions.");
            var authored = ReaderActions.ApplyChoice(book.Book,start.State,StoryEngine.Available(book.Book,start.State),"walk",null);
            Check.That(authored.State.SceneId == "end" && authored.State.Facts.Contains("passed") && start.State.Revision == 0,
                "The policy removed an authored route or changed the source reading.");
        }

        var allowed = Edition(null);
        var first = Open(allowed);
        var local = await writer.ImagineDetourAsync(allowed,first,Request);
        Check.That(local != null && provider.MayDiverge == true && provider.Calls == 2,
            "An edition without permissions lost its existing side-scene workflow.");
        var opened = await ReaderDetours.RecordAsync(first,allowed,Menu,Aside,Aside.Title,Aside.Passage,Request,false);
        var locked = Edition(new() { AlternativeSequences=false });
        await Check.ThrowsAsync<InvalidOperationException>(() => ReaderDetours.ContinueAsync(writer,opened,locked,
            null,"detour-0",Menu),"A saved generated outcome escaped the policy.");
        var exit = opened.Moments[^1].Menu!.Single(c=>c.Label == "Return to the story");
        var resumed = await ReaderDetours.ContinueAsync(null,opened,locked,null,exit.Id,Menu);
        Check.That(resumed.Moments[^1] is { Detour:null, Text:Original } && resumed.State.Branch == null &&
            resumed.State.CharacterMemories.Count == opened.State.CharacterMemories.Count && resumed.State.Revision == 2,
            "Disabling additional writing trapped the reader or added a new memory.");
        await Check.ThrowsAsync<InvalidOperationException>(() => ReaderDetours.RecordAsync(opened,locked,Menu,null,
            exit.Label,"An unreviewed substitute.",null,false),"A return smuggled in a replacement passage.");

        var limited = Edition(new() { AlternativeEndings=false, Reconvergence=false });
        var startLimited = Open(limited);
        provider.Branch = true;
        Check.That(await writer.ImagineDetourAsync(limited,startLimited,Request) == null &&
            provider.MayDiverge == false && provider.Calls == 3,
            "A prohibited independent ending reached another generation or review request.");
        provider.Branch = false;
        Check.That(await writer.ImagineDetourAsync(limited,startLimited,Request) != null && provider.Calls == 5,
            "A reversible local scene was lost when independent endings were disabled.");
        var branch = Aside with { Choices=[new("Leave","I leave for good.")
            { Commitment="I leave for good.", Next=[new("Look back","The shelter is far behind.")] }] };
        await Check.ThrowsAsync<InvalidOperationException>(() => ReaderDetours.RecordAsync(startLimited,limited,Menu,
            branch,branch.Title,branch.Passage,Request,false),"An irreversible choice was offered without an authorized ending.");
        var route = Aside with { ReturnAction=new(1,1,"shelter","walk","Cross the square") };
        await Check.ThrowsAsync<InvalidOperationException>(() => ReaderDetours.RecordAsync(startLimited,limited,Menu,
            route,route.Title,route.Passage,Request,false),"A stale reconnection shortcut was accepted.");
        var noSpeech = Edition(new() { AdditionalDialogue=false });
        var resident = new WorldDetail("person","Tali","Rain","Tali waits.","Remember Tali","Tali waited.")
            { Resident=new("Rain",new() { Speaks=["ordinary"], Understands=["ordinary"] }) };
        var state = first.State with { Additions=[new(0,"shelter","protagonist","Shelter",resident)] };
        var scene = noSpeech.Scene(state.SceneId);
        Check.That(ReaderDetours.Contacts(scene,state,first.Moments[0],noSpeech.Book).Count == 0 &&
            ReaderDetours.Contacts(allowed.Scene(state.SceneId),state,first.Moments[0],allowed.Book).Any(c=>c.Name=="Lin"),
            "Restricted speech exposed a free-form contact or changed the original edition.");
        await Check.ThrowsAsync<InvalidOperationException>(() => ReaderDetours.TryWorldSpeechAsync(noSpeech,state,
            ReadingWorld.Identity(0),"Hello.",null,()=>writer),"A generated resident accepted forbidden dialogue.");
        Check.That(provider.Calls == 5,"A rejected interaction reached a model.");
        Console.WriteLine("Passed detour permissions, stored offers, independent endings, safe return and local contacts.");
    }
}
