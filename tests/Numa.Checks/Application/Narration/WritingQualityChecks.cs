using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class WritingQualityChecks
{
    private const string Outcome = "I raised the latch.";
    private const string Draft = "The latch rose under my thumb.";
    private const string Secret = "The oldest ledger lies under the jetty.";
    private const string Later = "A sail appeared in the channel.";
    internal const string Literary = """{"outcome":true,"continuity":true,"disclosure":true,"literary":{"voice":true,"dialogue":true,"emotion":true,"specificity":true}}""";
    internal static readonly JsonElement Approval=JsonSerializer.Deserialize<JsonElement>(Literary);

    internal static PublishedBook Edition(int version,string outcome=Outcome)
    {
        var book = new BookEdition
        {
            Id="harbour", FormatVersion=version, Edition="1.0", Title="The quay", Author="Writer",
            Description="A day at the quay.", StartScene="pier", Cover="cover.png",
            NarrativeStyle=new() { Perspective="First person", Tense="Past", Tone="Measured" }, IncidentalPolicy=new(),
            Facts=[new() { Id="ledger",Kind="event",Label=Secret }],
            Scenes=[
                new() { Id="pier",Title="Early",Location="The pier",ViewpointName="Jo",Passage="My thumb rested on the latch.",
                    Actions=[new() { Id="raise",Label="Raise the latch",To="channel",Passage=outcome }] },
                new() { Id="channel", Title="Late", Location="The channel", Passage=Later, Ending=true }
            ]
        };
        return new(book,new WorldGuide(),"test",new Dictionary<string,string>());
    }

    private sealed class Controlled(params string?[] replies) : IStoryProvider
    {
        public readonly List<(StoryTask Task,string Prompt,JsonElement Input)> Calls=[];
        public bool Enabled => true;
        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,CancellationToken token=default)
        {
            var data=JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
            Check.That(Calls.Count<replies.Length && !data.ToString().Contains(Secret) && !data.ToString().Contains(Later),
                "drafts and verdicts stay within the authorized evidence and request count");
            Check.That(WritingContract.Schema(task,data).HasValue && (task==StoryTask.Prose ? maxTokens is >=420 and <=1800 : maxTokens==350),
                "the local protocol gets the same bounded schema as production");
            var reply=replies[Calls.Count];
            Calls.Add((task,instruction,data));
            return Task.FromResult<JsonElement?>(reply==null ? null : JsonSerializer.Deserialize<JsonElement>(reply));
        }
    }

    internal static async Task RunAsync()
    {
        var events = new List<WritingDiagnostic>();
        static string Passage(string text) => JsonSerializer.Serialize(new { passage=text });
        async Task<SavedRun> Try(int version,Controlled provider,string approved=Outcome)
        {
            events.Clear();
            var book = Edition(version,approved);
            var start = PreviewNavigation.Open(book,book.StartReading(null));
            var writer = new StoryWriter(provider,diagnostics:events.Add);
            var result = await PreviewNavigation.AdvanceAsync(book,start,null,"Raise the latch",()=>writer);
            Check.That(result.State.Revision==1 && result.State.Turns.Single().Passage==approved &&
                events.Count(e=>e.Final)==1 && result.Moments[^1].Text.EndsWith(Later,StringComparison.Ordinal) &&
                !JsonSerializer.Serialize(events).Contains(approved),
                "one committed outcome and a single terminal diagnostic survive any repairs");
            return result;
        }
        foreach (var version in new[]{1,2,9,10,11,12})
        {
            var old = new Controlled(Passage(Outcome),Passage(Draft),Literary);
            Check.That((await Try(version,old)).Moments[^1].Source=="ai" && old.Calls.Count==3 &&
                events.First() is { Reason:"verbatim", Stage:"compose",Final:false } &&
                old.Calls.Last().Input.GetProperty("literaryRequired").GetBoolean(),
                "every edition can repair a copy and requires full review");
        }
        foreach (var (bad,reason) in new[]
        {
            (Passage(Outcome),"verbatim"), (Passage("I  RAISED the latch!"),"cosmetic"),
            (Passage(new string('x',2401)),"invalid-shape"),
            ("""{"passage":8}""","invalid-shape"), ("""{"passage":"A wrong shape.","extra":false}""","invalid-shape"),
            ("""{"passage":"“Leave now.”","speech":[{"characterId":"unknown","quote":"“Leave now.”"}]}""","speech"),
            (Passage("My thumb rested on the latch."),"repetition")
        })
        {
            var provider=new Controlled(bad,Passage(Draft),Literary);
            var run = await Try(11,provider);
            Check.That(run.Moments[^1].Source=="ai" && events.SequenceEqual([
                new WritingDiagnostic(1,"compose",reason,false),new WritingDiagnostic(2,"accepted","approved",true)]) &&
                provider.Calls.Count==3 && provider.Calls[0].Input.GetRawText()==provider.Calls[1].Input.GetRawText() &&
                provider.Calls[2].Input.GetProperty("resolution").GetRawText()==provider.Calls[0].Input.GetRawText() &&
                provider.Calls[1].Prompt.Contains("Recompose") && !provider.Calls[1].Prompt.Contains(bad),
                "a repairable "+reason+" gets one fresh composition with frozen evidence and an independent verdict");
        }
        foreach (var (replies,stage,reason) in new (string?[],string,string)[]
        {
            ([null],"compose","no-response"),
            ([Passage(Secret)],"compose","disclosure"),
            ([Passage(Draft),null],"review","no-response"),
            ([Passage(Draft),"""{"outcome":"true","continuity":true,"disclosure":true}"""],"review","invalid-verdict"),
            ([Passage(Draft),"""{"outcome":true,"continuity":true,"disclosure":true}"""],"review","invalid-verdict"),
            ([Passage(Draft),Literary.Replace("\"disclosure\":true","\"disclosure\":false")],"review","disclosure")
        })
        {
            var refused=await Try(11,new Controlled(replies));
            Check.That(refused.Moments[^1].Text==Outcome+"\n\n"+Later && events.Single()==new WritingDiagnostic(1,stage,reason,true),
                "an unavailable or unsafe "+stage+" stops immediately with an exact authored result");
        }
        var noDialogue = Literary.Replace("\"dialogue\":true", "\"dialogue\":false");
        var terms = SentenceRepair.FixedDescriptions("There was a ring of brass on the lid. There were two rows of red tiles.");
        var located = SentenceRepair.FixedDescriptions("There was a strip of tape where the seam opened.");
        Check.That(terms.Select(d => d.Text).SequenceEqual(["ring of brass", "two rows of red tiles"]) &&
            SentenceRepair.KeepsDescriptions(located, "A strip of tape marked the open seam.") &&
            !SentenceRepair.KeepsDescriptions(located, "A strip of tape remained.") &&
            SentenceRepair.KeepsDescriptions(terms, "Two rows of red tiles surrounded the ring of brass.") &&
            SentenceRepair.KeepsDescriptions(terms, "Red tiles stood in two rows around a ring of brass.") &&
            !SentenceRepair.KeepsDescriptions(terms, "Red tiles covered the roof. Two rows of pegs held the ring of brass.") &&
            !SentenceRepair.KeepsDescriptions(terms, "Two rows of red tiles surrounded a ring of wood.") &&
            SentenceRepair.FixedDescriptions("Il y avait une rangée de tuiles rouges sur le toit.")
                .Select(d => d.Text).SequenceEqual(["rangée de tuiles rouges"]) &&
            SentenceRepair.FixedDescriptions("There was no sound. I let the door close.").Length == 0,
            "An explicit material or grouping is held constant without locking the sentence around it.");
        var setup = "The old stone house stood beside the mill.";
        var result = "Jo passed the key to Nell.";
        Check.That(LiteraryReview.ActionDrift("The old stone house stood beside the mill. Jo handed Nell the key.",
                result, setup, "", 24) == "repetition" &&
            LiteraryReview.ActionDrift("Jo handed Nell the key.", result, setup, setup, 16) == null &&
            LiteraryReview.ActionDrift("Jo gave Nell the key beside the old stone house on the bank.",
                "Jo handed Nell the key beside the old stone house on the bank.", "",
                "They waited beside the old stone house on the bank.", 18) == null,
            "The previous setting cannot be pasted into a rewrite. A description repeated in the approved result remains available.");
        const string continuation = "I raised the latch and crossed the courtyard. A man at the well was drawing water. " +
            "I stopped to ask him for the time, then ran up the stairs to the top of the tower. " +
            "From the parapet I could see the last of the fishing boats returning to the quay.";
        var lengthy = new Controlled(Passage(continuation), Passage(Draft), Literary);
        Check.That((await Try(11, lengthy)).Moments[^1].Source == "ai" &&
            events.First() is { Reason: "overlong", Final: false } && lengthy.Calls.Count == 3,
            "An oversized continuation is rejected locally. Only the corrected action reaches the reviewer.");
        var different = Edition(11);
        var origin = different.StartReading(null);
        var lifted = StoryEngine.Apply(different.Book, origin, "raise");
        var history = new Controlled(Passage(Draft), Literary);
        await new StoryWriter(history).NarrateWithSpeakersAsync(different, origin, different.Scene("pier").Actions[0],
            lifted, "I stepped up to the gate.");
        Check.That(history.Calls[0].Input.GetProperty("previous").GetString() == "I stepped up to the gate." &&
            history.Calls[0].Input.GetProperty("currentPublishedPassage").GetString() == different.Scene("pier").Passage,
            "A distinct preceding passage and the published passage are both retained.");
        var silent = new Controlled(Passage(Draft), noDialogue, Passage(Draft), noDialogue);
        var kept = await Try(11, silent);
        Check.That(kept.Moments[^1].Source == "authored" && kept.Moments[^1].Text == Outcome+"\n\n"+Later &&
            silent.Calls.Count == 4 && silent.Calls[1].Prompt.Contains("narration-only") &&
            silent.Calls[2].Prompt.Contains("no lines of speech") &&
            silent.Calls[1].Prompt == silent.Calls[3].Prompt &&
            events.Last() == new WritingDiagnostic(2, "review", "dialogue", true),
            "A speech-free draft receives explicit review criteria. A negative judgment still vetoes it.");
        var literary=new Controlled(Passage(Draft),Literary.Replace("\"emotion\":true","\"emotion\":false"),Passage(Draft),Literary);
        var checkedAgain=await Try(12,literary);
        Check.That(checkedAgain.Moments[^1].Source=="ai" && literary.Calls.Count==4 &&
            events[0] is { Reason:"emotion",Final:false } && literary.Calls[2].Prompt.Contains("feeling"),
            "a failed literary criterion directs the bounded repair and receives an independent second review");
        var french = new Controlled(Passage("Sous mon pouce, le loquet se leva."),Literary);
        Check.That((await Try(11,french,"Je levai le loquet.")).Moments[^1].Source=="ai",
            "the contract permits fresh phrasing in the language of the receipt");
        await CheckProtocol();
        Console.WriteLine("Passed prose contracts, precise refusal diagnostics, independent reviews and bounded repairs.");
    }

    private static async Task CheckProtocol()
    {
        using var transport = new Capture();
        using var http = new HttpClient(transport);
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
        {
            ["Numa:Ai:Enabled"]="true", ["Numa:Ai:ApiKey"]="fixture", ["Numa:Ai:Endpoint"]="https://numa.invalid/mock"
        }).Build();
        var models = new TestTaskSettings(new Dictionary<StoryTask,ModelTaskSettings>
        {
            [StoryTask.Prose]=new("test/compose",null,null),[StoryTask.Reasoning]=new("test/review",null,null)
        });
        OpenRouterClient Client() => new(http,config,models,NullLogger<OpenRouterClient>.Instance);
        async Task Write()
        {
            var book=Edition(12);
            var scene=book.Scene("pier");
            var writer=new StoryWriter(Client());
            Check.That(await writer.NarrateAsync(book,book.StartReading(null),scene.Actions[0],null,scene.Passage)==Draft,
                "OpenRouter composition and review use independently checked responses");
        }
        await Write();
        var first = transport.Formats[0].GetProperty("json_schema");
        var second = transport.Formats[1].GetProperty("json_schema");
        Check.That(first.GetProperty("strict").GetBoolean() && !first.GetProperty("schema").GetProperty("additionalProperties").GetBoolean() &&
            first.GetProperty("schema").GetProperty("required").GetArrayLength()==1 &&
            first.GetProperty("schema").GetProperty("properties").GetProperty("passage").EnumerateObject().Count()==1 &&
            second.GetProperty("schema").GetProperty("properties").GetProperty("literary").GetProperty("required").GetArrayLength()==4,
            "production requests require a passage and the complete format 12 verdict");
        await Client().AskAsync(StoryTask.Reasoning,"A separate request",new { selection=true },100);
        config["Numa:Ai:StructuredWriting"]="false";
        await Write();
        Check.That(transport.Formats.Skip(2).All(f=>f.GetProperty("type").GetString()=="json_object"),
            "other model tasks and compatible object-only endpoints keep their original response format");
        config["Numa:Ai:Tasks:Reasoning:StructuredWriting"]="true";
        await Write();
        Check.That(transport.Formats[^2].GetProperty("type").GetString()=="json_object" &&
            transport.Formats[^1].GetProperty("type").GetString()=="json_schema",
            "schema support can be configured independently on the writing and reviewing models");
    }

    private sealed class Capture : HttpMessageHandler
    {
        public List<JsonElement> Formats { get; }=[];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            var body=await request.Content!.ReadFromJsonAsync<JsonElement>(token);
            Formats.Add(body.GetProperty("response_format"));
            string content=body.GetProperty("model").GetString()=="test/compose" ? JsonSerializer.Serialize(new{passage=Draft}) : Literary;
            return new(HttpStatusCode.OK) { Content=JsonContent.Create(new { choices=new[] { new { message=new { content } } } }) };
        }
    }
}
