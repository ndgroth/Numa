using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Configuration;
using Numa.BookStudio;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class PromptEfficiencyChecks
{
    private const string Model = "reader-fixture";

    private sealed class Server : HttpMessageHandler, IHttpClientFactory
    {
        internal readonly List<JsonElement> Requests = [];
        internal int Calls { get; private set; }
        public HttpClient CreateClient(string name) => new(this,false) { BaseAddress = new("http://127.0.0.1:18180") };

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            Calls++;
            var path = request.RequestUri!.AbsolutePath;
            if (request.Method == HttpMethod.Post)
                Requests.Add(await request.Content!.ReadFromJsonAsync<JsonElement>(token));
            object reply = path switch
            {
                "/v1/models" => new { data = new[] { new { id=Model, owned_by="llamacpp", meta=new { size=1, digest="local" } } } },
                "/v1/chat/completions" => LlamaFixture.Completion(Model,"{}"),
                _ => throw new InvalidOperationException("Unexpected transport.")
            };
            return new(HttpStatusCode.OK) { Content=JsonContent.Create(reply) };
        }
    }

    internal static async Task RunAsync()
    {
        PreparationBenchmark.VerifyProjection();
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
        {
            ["Numa:Ai:LocalModels:Enabled"]="true", ["Numa:Ai:LocalModels:Reader"]=Model
        }).Build();
        var frame = JsonSerializer.SerializeToElement(new
        {
            scene="Workshop", previous="The brass gears are still.", environment=(string?)null, sceneFocus=(string?)null,
            currentPublishedPassage=(string?)null, traits=Array.Empty<string>(), known=Array.Empty<string>(),
            context=Array.Empty<string>(), memories=Array.Empty<string>(), beliefs=Array.Empty<string>(),
            storyBeats=Array.Empty<string>(), situations=new[] { "The lock is closed." },
            carriedItems=Array.Empty<string>(), fixedQuotes=Array.Empty<string>(),
            approvedOutcome="I do not touch the gear.", result=new
            {
                elapsedMinutes=0, moved=false, holder=(string?)null, visibleReactions=Array.Empty<string>(),
                evidence=new[] { new { line=2, quote="same" },new { line=1, quote="same" } }
            }
        });
        var expected = JsonNode.Parse(frame.GetRawText())!.AsObject();
        foreach (var key in new[] { "environment","sceneFocus","currentPublishedPassage","traits","known","context",
            "memories","beliefs","storyBeats" }) expected.Remove(key);
        var review = JsonSerializer.SerializeToElement(new { resolution=frame, candidatePassage="I leave the gear alone.",
            literaryRequired=true, dialogue=Array.Empty<string>() });
        var unrelated = JsonSerializer.SerializeToElement(new { known=Array.Empty<string>(), environment=(string?)null,
            evidence=new { index=0, present=false } });

        using var server = new Server();
        var client = new LlamaTextClient(server,config);
        foreach (var input in new[] { frame,review,unrelated })
        {
            var task = input.TryGetProperty("resolution",out _) ? StoryTask.Reasoning : StoryTask.Prose;
            var schema = WritingContract.Schema(task,input);
            Check.That(await client.AskAsync(LocalTextTask.Reader,"Fixture",input,96,default,schema) != null,
                "The local transport rejected a valid envelope.");
            var sent = server.Requests[^1];
            Check.That(sent.GetProperty("cache_prompt").GetBoolean() &&
                sent.GetProperty("messages")[0].GetProperty("role").GetString()=="system" &&
                sent.GetProperty("messages")[1].GetProperty("role").GetString()=="user" &&
                !sent.TryGetProperty("id_slot",out _),"Prefix reuse changed the message boundary or pinned a user slot.");
            var wire = sent.GetProperty("messages")[1].GetProperty("content").GetString()!;
            var actual = JsonSerializer.Deserialize<JsonElement>(wire);
            if (input.Equals(unrelated))
            {
                Check.That(JsonElement.DeepEquals(actual,unrelated),"Compaction changed an unrelated contract.");
                continue;
            }
            var compact = task == StoryTask.Reasoning ? actual.GetProperty("resolution") : actual;
            Check.That(Encoding.UTF8.GetByteCount(wire) < Encoding.UTF8.GetByteCount(input.GetRawText()) &&
                JsonNode.DeepEquals(JsonNode.Parse(compact.GetRawText()),expected) &&
                (task == StoryTask.Prose || actual.GetProperty("dialogue").GetArrayLength() == 0 &&
                    actual.GetProperty("literaryRequired").GetBoolean()) && schema is { } contract &&
                JsonElement.DeepEquals(contract,sent.GetProperty("response_format")
                    .GetProperty("json_schema").GetProperty("schema")),
                "Prompt compaction dropped a negative fact, reference, ordering constraint or schema.");
        }
        var tooLong = JsonSerializer.SerializeToElement(new { approvedOutcome=new string('x',16384), result=new { } });
        Check.That(await client.AskAsync(LocalTextTask.Reader,"Fixture",tooLong,96,default) == null &&
            server.Requests.Count == 3 && server.Calls == 6,"Compaction bypassed the input budget or issued extra requests.");
    }
}
