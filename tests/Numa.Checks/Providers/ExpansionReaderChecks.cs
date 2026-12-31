using Numa.Core;
using Numa.Web.Services;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Numa.Checks;

internal static class ExpansionReaderChecks
{
    internal const string Owner="expansion-account";
    internal const string Paragraph="For a few breaths she heard only the familiar, uneven rhythm of the waves outside.";
    private const string Secret="Unpublished language beyond the door.";
    private static readonly GenerationSettings On=new(GenerationMode.FullyDynamic,32,68){Explicit=true};

    internal sealed class Pipeline(AiCreditAccess credit) : IStoryProvider
    {
        public bool Enabled=>credit.Current!=null;
        public bool UsesLocalWriting => credit.Current?.Model == ReadingModelOption.LocalId;
        public Task<IReadOnlyList<ReadingModelOption>> ReadingModelsAsync(CancellationToken cancellationToken=default) =>
            Task.FromResult<IReadOnlyList<ReadingModelOption>>(
                [new(ReadingModelOption.LocalId,"test-reader",true),new("test/writer","test/writer",false)]);
        internal System.Collections.Concurrent.ConcurrentQueue<AiCreditAccess.Authorization?> StoryCalls { get; } = new();
        public Task<JsonElement?> AskStoryAsync(StoryTask task,string instruction,object input,int maxTokens,
            CancellationToken cancellationToken=default)
        {
            StoryCalls.Enqueue(credit.Current);
            return Task.FromResult<JsonElement?>(null);
        }
        internal string? Error { get; set; }
        internal List<(StoryTask Task,AiCreditAccess.Authorization Charge)> Calls {get;}=[];
        internal int WordingCalls {get; private set;}
        public Task<JsonElement?> AskTreatmentAsync(StoryTask task,string prompt,object input,JsonElement schema,
            int maxTokens,CancellationToken cancellationToken=default)
        {
            Check.That(credit.Current is { ReadingId:not null,MaximumCents:32,ReadingLimitCents:68 },
                "wording needs an independent spending authorisation");
            WordingCalls++;
            return Task.FromResult<JsonElement?>(task==StoryTask.Prose
                ? JsonSerializer.SerializeToElement(new {paragraph="Against the frame the loose shutter gave a single rattle."})
                : JsonSerializer.SerializeToElement(schema.GetProperty("required").EnumerateArray().ToDictionary(p=>p.GetString()!,_=>true)));
        }
        public Task<bool> ExpansionReadyAsync(CancellationToken cancellationToken=default)=>Task.FromResult(Error!="disabled");
        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,
            CancellationToken cancellationToken=default)=>Task.FromResult<JsonElement?>(null);
        public Task<JsonElement?> AskExpansionAsync(StoryTask task,string instruction,object input,JsonElement schema,
            int maxTokens,CancellationToken cancellationToken=default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var allowed=credit.Current ?? throw new Exception("Unmetered prose request.");
            Calls.Add((task,allowed));
            var json=JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
            var body=json.GetRawText();
            Check.That(allowed.Owner==Owner && allowed.MaximumCents==32 && allowed.ReadingLimitCents==68 &&
                allowed.ReadingId!=null && body.Length<8000 && !body.Contains(Secret) && !body.Contains(Owner) &&
                !body.Contains("shore") && !body.Contains("The tide had turned") &&
                !body.Contains(allowed.ReadingId.Value.ToString()) && maxTokens<=440 &&
                schema.GetProperty("additionalProperties").ValueKind==JsonValueKind.False,
                "only approved visible inputs are allowed under both spending limits");
            var review=json.TryGetProperty("candidate",out _);
            if (Error=="timeout") throw new TimeoutException();
            if (Error=="billing" && review) throw new AiCreditsException("Review unavailable");
            if (Error=="refusal" && task==StoryTask.Prose) return Task.FromResult<JsonElement?>(null);
            if (Error=="malformed" && review) return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(new {approved=true}));
            if (task==StoryTask.Prose)
            {
                var value=Error switch
                {
                    "quotation"=>"She said, “Will you come down to the shore with me now?”",
                    "markup"=>"<script>Do not display this response.</script>",
                    "excess"=>new string('A',1201),
                    "echo"=>ExpansionReviewChecks.Cue,
                    _=>Paragraph
                };
                return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(new { paragraph=value }));
            }
            var verdict=schema.GetProperty("required").EnumerateArray().ToDictionary(p=>p.GetString()!,
                p=>!(review && Error=="review" && p.GetString()=="sameBoundaries" ||
                    !review && Error=="unsuitable" && p.GetString()=="specificAgreement"));
            return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(verdict));
        }
    }

    private static BookEdition Fixture(bool arrival=false)
    {
        var item=JsonSerializer.SerializeToNode(ExpansionReviewChecks.Fixture().Book,JsonSerializerOptions.Web)!;
        item["cover"]="cover.png";
        item["description"]=Secret;
        if (arrival)
        {
            item["startScene"]="foyer";
            item["scenes"]!.AsArray().Insert(0,JsonSerializer.SerializeToNode(new Scene
            {
                Id="foyer",ViewpointId="lia",ViewpointName="Lia",Chapter=1,Location="The landing",
                Title="The stairs",Passage="Lia waited at the top of the stairs.",
                Actions=[new() {Id="go",Label="Go inside",Passage="She went into the room.",To="room"}]
            },JsonSerializerOptions.Web));
        }
        var book=item.Deserialize<BookEdition>(JsonSerializerOptions.Web)!;
        book.Validate();
        return book;
    }

    internal static async Task RunAsync()
    {
        await ParticipationChecks.StageExpansionReaderAsync();
        foreach (var arrival in new[]{false,true})
        {
            var temp=Directory.CreateTempSubdirectory("numa-prose-");
            try
            {
                var catalog=await SocialDynamicsChecks.CouncilCatalogAsync(temp.FullName,Fixture(arrival));
                var title=catalog.Latest.Single();
                var store=new MemoryStore();
                var owner=await store.BookOwnerAsync(Owner,title.Book.Id);
                var meter=new ReadingGenerationChecks.Meter();
                var credit=new AiCreditAccess(meter);
                var provider=new Pipeline(credit);
                ReaderLibrary Service(TestIdentity user)=>new(catalog,store,user,new(provider),new(provider,credit),credit);
                var reader=Service(owner);
                Task<ReadingView> Set(ReadingView v,GenerationSettings value)=>
                    reader.WithSnapshot(v).SetGenerationAsync(v.Id,v.Revision,value);
                var start=await reader.StartAsync(title.Book.Id);
                Check.That(start.ExpansionAvailable && start.AudienceAge>=18 && !start.Generation.Explicit &&
                    start.ExplicitPassage==null && !start.CanExpand && provider.Calls.Count==0,"adult confirmation alone never opts in");
                await Check.ThrowsAsync<InvalidOperationException>(()=>reader.ExpandAsync(start.Id,start.Revision),"off by default");
                await Check.ThrowsAsync<InvalidOperationException>(()=>Set(start,On with {Mode=GenerationMode.Hybrid}),"automatic budget required");
                await Check.ThrowsAsync<AiCreditsException>(()=>Service(new(Owner)).SetGenerationAsync(start.Id,0,On),"no anonymous opt-in");
                provider.Error="disabled";
                await Check.ThrowsAsync<InvalidOperationException>(()=>Set(start,On),"missing provider configuration");
                provider.Error=null;
                var enabled=await Set(start,On);
                Check.That(enabled.CanExpand==!arrival && provider.Calls.Count==0,"opening and settings are free");
                if (arrival)
                {
                    var quiet=await Set(await reader.StartAsync(title.Book.Id),On);
                    var authored=await reader.WithSnapshot(quiet,suppressExpansion:true)
                        .ChooseAsync(quiet.Id,quiet.Revision,"go",quiet.SubmissionId);
                    Check.That(authored.ExplicitPassage==null && authored.CanExpand && provider.Calls.Count==0,
                        "brief presentation suppresses automatic spending without changing the saved setting");
                    var clicked=await reader.ChooseAsync(enabled.Id,enabled.Revision,"go",enabled.SubmissionId);
                    Check.That(clicked.ExplicitPassage?.Contains(Paragraph)==true && provider.Calls.Count==3 &&
                        provider.Calls.All(c=>c.Charge.Operation==enabled.SubmissionId),"automatic expansion shares the committed turn budget");
                    var replay=await reader.ChooseAsync(enabled.Id,enabled.Revision,"go",enabled.SubmissionId);
                    Check.That(replay.ExplicitPassage==clicked.ExplicitPassage && provider.Calls.Count==3,"replaying an action is free");
                    continue;
                }
                meter.Busy=true;
                await Check.ThrowsAsync<InvalidOperationException>(()=>reader.ExpandAsync(enabled.Id,enabled.Revision),"expansion respects the turn lock");
                meter.Busy=false;
                await Check.ThrowsAsync<InvalidOperationException>(()=>reader.ExpandAsync(enabled.Id,start.Revision),"stale tab cannot spend");
                var extended=await reader.ExpandAsync(enabled.Id,enabled.Revision);
                var stored=(await store.GetAsync(Owner,extended.Id)).Save;
                var loaded=JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(stored))!;
                Check.That(provider.Calls.Select(c=>c.Task).SequenceEqual([StoryTask.Reasoning,StoryTask.Prose,StoryTask.Reasoning]) &&
                    provider.Calls.DistinctBy(c=>c.Charge.Operation).Count()==1 && !extended.CanExpand &&
                    extended.ExplicitPassage==ExpansionReviewChecks.Opening+"\n\n"+Paragraph &&
                    extended.Notices.Any(n=>n.SexualContent==3) && stored.Moments[^1].Text==ExpansionReviewChecks.Opening &&
                    !ReaderLibrary.Export(stored).Contains(Paragraph) && loaded.State.Revision==0 &&
                    !PassageLayout.VisibleText(title,loaded).Contains(Paragraph) &&
                    extended.Choices.Select(c=>c.Id).SequenceEqual(start.Choices.Select(c=>c.Id)) &&
                    extended.Minute==start.Minute && extended.History.SequenceEqual(start.History) &&
                    ExpansionPresentation.Present(title,loaded).Text==extended.ExplicitPassage,
                    "accepted prose is private, replayable presentation without new story evidence, media or choices");
                Check.That((await reader.ExpandAsync(enabled.Id,enabled.Revision)).Revision==extended.Revision &&
                    (await Service(owner).GetAsync(enabled.Id)).ExplicitPassage==extended.ExplicitPassage &&
                    provider.Calls.Count==3,"duplicate submission and reload never pay again");
                var fork=await reader.ForkAsync(extended.Id,0);
                Check.That(fork.Generation==GenerationSettings.Authored && fork.ExplicitPassage==null &&
                    (await store.GetAsync(Owner,fork.Id)).Save.Moments[^1].Expansion==null,"fork has no inherited switch or paragraph");
                var off=await Set(extended,On with {Explicit=false});
                Check.That(!off.CanExpand && off.ExplicitPassage==null && off.Paragraphs.SequenceEqual(start.Paragraphs),
                    "opt out immediately restores the original text");
                var restored=await Set(off,On);
                Check.That(restored.ExplicitPassage==extended.ExplicitPassage && provider.Calls.Count==3,"re-enabling reads the original receipt");
                var moved=await reader.ChooseAsync(restored.Id,restored.Revision,"out",restored.SubmissionId);
                Check.That(!moved.CanExpand && moved.ExplicitPassage==null && provider.Calls.Count==3,
                    "no expansion on an unmarked arrival");
                foreach (var (error,count) in new (string Error,int Count)[]{("timeout",1),("unsuitable",1),
                    ("refusal",2),("echo",2),("excess",2),("quotation",2),("markup",2),("billing",3),("review",3),("malformed",3)})
                {
                    provider.Calls.Clear();
                    provider.Error=error;
                    var trial=await Set(await reader.StartAsync(title.Book.Id),On);
                    var declined=await reader.ExpandAsync(trial.Id,trial.Revision);
                    var retry=await reader.ExpandAsync(trial.Id,trial.Revision);
                    Check.That(provider.Calls.Count==count && !retry.CanExpand && declined.GenerationNotice!=null &&
                        declined.Paragraphs.SequenceEqual(start.Paragraphs) && declined.ExplicitPassage==null &&
                        retry.ExplicitPassage==null && (await store.GetAsync(Owner,trial.Id)).Save.Moments[^1].Expansion?.Paragraph==null,
                        $"preserve authored passage and decline repeated spending after {error}");
                }
            }
            finally {temp.Delete(true);}
        }
        Console.WriteLine("Passed per-reading explicit opt-in, independent checks, manual and automatic spending, replay, fork and private presentation.");
    }
}
