using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class EnvironmentRequestChecks
{
    internal static async Task RunAsync()
    {
        var book = Build();
        var reading = PreviewNavigation.Open(book,book.StartReading(null));
        static StoryWriter? NoModel() => throw new InvalidOperationException("Unexpected model lookup.");
        Task<EnvironmentCondition?> Local(string text) => EnvironmentRequests.ResolveAsync(book,reading,text,NoModel);
        foreach (var prompt in new[] { "thunder starts rolling and it begins to rain", "Rain and thunder.",
            "A thunderstorm rolls in.", "The thunder rumbles, then it starts raining!", "Le tonnerre gronde et il commence à pleuvoir." })
        {
            var condition = await Local(prompt);
            Check.That(condition is { Kind:"storm", Ambient:"rain", Effect:"thunder", IsValid:true, Revision:1 } &&
                condition.Onset.Contains("Thunder rolled"),"a whole storm direction gives rain and one roll of thunder in the book's tense");
        }
        Check.That(await Local("A thick fog rolls in.") is { Kind:"fog" } &&
            await Local("The wind picks up") is { Kind:"wind", Ambient:"wind" } &&
            await Local("It begins to snow.") is { Kind:"snow" } &&
            await Local("Darkness falls.") is { Kind:"dark" } &&
            await Local("Silence falls.") is { Kind:"quiet",Ambient:"silence" } &&
            await Local("Thunder rolls overhead.") is { Kind:"storm", Ambient:null, Effect:"thunder" },
            "distinct local changes use only appropriate sound layers");
        var storm = await PreviewNavigation.AdvanceAsync(book,reading,null,"thunder starts rolling and it begins to rain",
            ()=>null,environment:true);
        Check.That(await EnvironmentRequests.ResolveAsync(book,storm,"The thunder stops.",NoModel) is
            { Kind:"rain", Ambient:"rain", Effect:null, Revision:2 } &&
            await EnvironmentRequests.ResolveAsync(book,storm,"It stops raining.",NoModel) == null &&
            await EnvironmentRequests.ResolveAsync(book,storm,"clear",NoModel) == null,
            "a thunderstorm can ease into rain or clear completely");
        var french = Build("French");
        var original = PreviewNavigation.Open(french,french.StartReading(null));
        Check.That(await EnvironmentRequests.ResolveAsync(french,original,"Le vent se lève.",NoModel) is {Title:"Vent",Kind:"wind"},
            "a French book keeps its language for local directions");
        var sheltered = Build(location:"In the cabin");
        var inside = PreviewNavigation.Open(sheltered,sheltered.StartReading(null));
        Check.That((await EnvironmentRequests.ResolveAsync(sheltered,inside,"It begins to rain.",NoModel))!.Onset.StartsWith("Outside,"),
            "an indoor opening places the rain outside");

        foreach (var invalid in new[] { "It is not raining.", "I remember thunder.", "I clear the desk.",
            "rain and I take the key", "rain\nsnow", "rain and unlock the box", "“It rains.”", "https://example.org/rain.mp3", new string('a',601) })
            await Check.ThrowsAsync<InvalidOperationException>(() => EnvironmentRequests.ResolveAsync(book,reading,invalid,()=>null),
                "a weather word inside an unrelated command cannot authorize a change");

        const string request = "A swarm of fireflies lights the bank.";
        const string valid = """
            {"kind":"other","cue":"swarm of fireflies","title":"Fireflies","onset":"Tiny lights drifted over the bank.",
             "summary":"Fireflies flicker above the bank.","ambient":null,"effect":null}
            """;
        var proposal = valid;
        var verdict = """{"approved":true}""";
        using var provider = new ProviderStub();
        using var http = new HttpClient(provider);
        var (writer,_) = ProviderStub.Services(http,true);
        provider.Reply = (instruction,input) =>
        {
            Check.That(!input.ToString().Contains("secret departure") && input.ToString().Contains("quay"),
                "the proposal and independent review see only current context");
            return input.TryGetProperty("proposal",out _) ? verdict : proposal;
        };
        Task<EnvironmentCondition?> Ask() => EnvironmentRequests.ResolveAsync(book,reading,request,()=>writer);
        Check.That(await Ask() is { Kind:"other",Title:"Fireflies",Revision:1 } && provider.Calls == 2,
            "a new environmental event needs a grounded proposal and separate review");
        foreach (var malformed in new[] { valid.Replace("swarm of fireflies","moonlight"),valid.Replace("Tiny lights","Lina"),
            valid.Replace("Tiny lights","https://sample.org"),valid.Replace("\"effect\":null","\"effect\":\"footsteps\""),
            valid.Replace("\"ambient\":null","\"ambient\":\"remote\""), valid.Replace("\"kind\":\"other\"","\"kind\":\"storm\""),
            valid.Replace("\"cue\":","\"items\":[],\"cue\":"),valid.Replace("\"title\":\"Fireflies\"","\"title\":null") })
        {
            proposal=malformed;
            var count=provider.Calls;
            await Check.ThrowsAsync<InvalidOperationException>(Ask,"reject invalid cues, extra effects and malformed output");
            Check.That(provider.Calls==count+1,"invalid outputs cannot reach review");
        }
        proposal=valid;
        verdict="""{"approved":true,"inventory":[]}""";
        await Check.ThrowsAsync<InvalidOperationException>(Ask,"the independent reviewer cannot add effects");
        verdict="""{"approved":false}""";
        await Check.ThrowsAsync<InvalidOperationException>(Ask,"review rejection leaves the reading alone");
        Check.That(reading.State.Environment is null && reading.State.Revision==0,"planning does not commit the turn");
        Console.WriteLine("Passed environmental directions, partial clearing, language, supported sounds and independent review.");
    }

    private static PublishedBook Build(string language="English", string location="On the quay")
    {
        var book = new BookEdition
        {
            Id="evening",Edition="1.0",Title="Evening",Author="Writer",StartScene="quay",Description="A walk",Cover="cover.png",
            NarrativeStyle = new() { Tense="Past", Perspective="Third person", Tone="Calm",
                Voice = new() { Language=language,NarrativeStance="Close third", Rhythm="Even", Diction="Plain",Dialogue="Direct",Imagery="Spare" } },
            Scenes=[
                new() { Id="quay", Title="The quay", Location=location, ViewpointName="Lina", Passage="The quay was empty.",
                    Actions=[new() { Id="leave",Label="Leave",Passage="A boat arrived.",To="boat" }] },
                new() { Id="boat",Title="Across the water",Location="The river",Passage="A secret departure.",Ending=true }
            ]
        };
        book.Validate();
        return new(book,new WorldGuide(),"test",new Dictionary<string,string>());
    }
}
