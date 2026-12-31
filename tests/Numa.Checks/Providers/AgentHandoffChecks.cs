using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Numa.Intelligence;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class AgentHandoffChecks
{
    private const string Model="fixture/handoff";
    private const string Owner="watcher";
    private const string Outcome="Sol guided the ferry through the channel.";
    private const string Entry="I guided the ferry through the channel.";
    private enum Verdict { Accepted,Rejected,Unavailable,Disabled }

    private sealed class Provider(AiCreditAccess credit,PublishedBook book,Verdict result,bool local=false) : IStoryProvider
    {
        internal readonly List<string> Calls=[];
        internal bool Linked;
        internal Guid Id,Operation;
        public bool UsesLocalWriting=>local;
        public string? LocalWritingModel=>local ? "fixture-memory" : null;
        private string IdModel=>local ? ReadingModelOption.LocalId : Model;
        public bool Enabled => credit.Current?.Model==IdModel;
        public Task<IReadOnlyList<ReadingModelOption>> ReadingModelsAsync(CancellationToken token=default) =>
            Task.FromResult<IReadOnlyList<ReadingModelOption>>([new(IdModel,"Handoff",local)]);

        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,
            CancellationToken token=default)
        {
            static Task<JsonElement?> Answer(object value)=>Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(value));
            if (!token.CanBeCanceled) return Task.FromResult<JsonElement?>(null);
            var data=JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
            var raw=data.GetRawText();
            Check.That(credit.Current is { Owner:Owner } a && a.Model==IdModel && a.Operation==Operation && a.ReadingId==Id &&
                ReadingWork.Current?.Identity.ReadingId==Id && !raw.Contains(book.Scene("jetty").Passage) &&
                !raw.Contains(book.Scene("home").Passage),"An agent left the confirmed reading or saw another route.");
            if (data.TryGetProperty("candidates",out var candidates))
            {
                Calls.Add("memory");
                if (result==Verdict.Unavailable) throw new IOException("Synthetic memory failure.");
                return Answer(new { relation="promise-kept",candidate=candidates[0].GetProperty("number").GetInt32(),
                    quote=book.Scene("east").Passage });
            }
            if (data.TryGetProperty("characterJournal",out var material))
            {
                Calls.Add("journal");
                Linked=material.TryGetProperty("memory",out var memory);
                Check.That(material.GetProperty("outcome").GetString()==Outcome &&
                    (!Linked || memory.GetProperty("earlier").GetString()==book.Scene("west").Passage &&
                        memory.GetProperty("current").GetString()==book.Scene("east").Passage &&
                        !raw.Contains("promise-kept")),"The journal received a score or invented an event.");
                return Answer(new { evidence="guided the ferry",entry=Entry });
            }
            if (data.TryGetProperty("journalCheck",out _))
            {
                Calls.Add("journal-review");
                return Answer(new {firstPerson=true,faithful=true,@private=true,voice=true,noNewFacts=true,noPrediction=true});
            }
            Calls.Add("memory-review");
            return Answer(new {approved=result==Verdict.Accepted});
        }
    }

    private static async Task InterruptedMemoryAsync(BookCatalog catalog)
    {
        var book=catalog.Latest.Single();
        var store=new MemoryStore();
        var identity=await store.BookOwnerAsync(Owner,book.Book.Id);
        var credit=new AiCreditAccess(new ReadingGenerationChecks.Meter());
        var provider=new Provider(credit,book,Verdict.Accepted,true);
        var ledger=new ParallelArrivalChecks.TestLedger("Memory");
        var reader=new ReaderLibrary(catalog,store,identity,new(provider),new(provider,credit),credit);
        var opening=await reader.StartAsync(book.Book.Id);
        var ready=await reader.SetGenerationAsync(opening.Id,opening.Revision,new(GenerationMode.FullyDynamic,30,80)
            {Model=ReadingModelOption.LocalId,ReviewMemories=true,CharacterJournal=true});
        provider.Id=ready.Id;
        provider.Operation=ready.SubmissionId;
        var committed=await reader.WithSnapshot(ready).ChooseAsync(ready.Id,ready.Revision,"sail",ready.SubmissionId);
        var job=new ReadingJob(Owner,ready.Id,committed.Revision,book.Digest,ready.SubmissionId);
        await ledger.OfferAsync(ReviewRecovery.Request(job,committed.Arrival!,ready.Generation,provider.LocalWritingModel)!,default);
        async Task Attempt()
        {
            await using var services=new ServiceCollection().AddSingleton(catalog).AddSingleton<IReadingStore>(store)
                .AddSingleton(credit).AddScoped(_=>new StoryWriter(provider)).BuildServiceProvider(validateScopes:true);
            using var recovery=new ReviewRecovery(ledger,services.GetRequiredService<IServiceScopeFactory>(),new(),
                Microsoft.Extensions.Logging.Abstractions.NullLogger<ReviewRecovery>.Instance);
            Check.That(await recovery.RecoverOneAsync(default),"Lost the authorised review.");
        }
        await Attempt();
        Check.That(!ledger.Finished && provider.Calls.SequenceEqual(["memory","memory-review"]) &&
            (await reader.GetAsync(ready.Id)).Revision==committed.Revision,
            "The journal ran before its memory dependency recovered.");
        await Attempt();
        var final=await reader.GetAsync(ready.Id);
        Check.That(ledger.Finished && ledger.Resumed==1 && provider.Linked &&
            provider.Calls.SequenceEqual(["memory","memory-review","journal","journal-review"]) &&
            final.Connections.Count==1 && ReaderLibrary.Reflections(final) is [{ Text:Entry }] &&
            final.Revision==committed.Revision+1 && final.Minute==committed.Minute,
            "Recovery repeated a completed model request, lost the approved connection or committed twice.");
    }

    internal static async Task RunAsync()
    {
        var source=UnmarkedMemoryChecks.Catalog().Latest.Single().Book;
        source.Scenes[0].Actions[0]=new() { Id="sail",Label="Guide the ferry",Passage=Outcome,To="east" };
        var catalog=ProviderAccountingChecks.CreateCatalog(JsonSerializer.SerializeToUtf8Bytes(source,JsonSerializerOptions.Web));
        var book=catalog.Latest.Single();
        await InterruptedMemoryAsync(catalog);
        foreach (var verdict in Enum.GetValues<Verdict>())
        {
            var store=new MemoryStore();
            var identity=await store.BookOwnerAsync(Owner,book.Book.Id);
            var credit=new AiCreditAccess(new ReadingGenerationChecks.Meter());
            var model=new Provider(credit,book,verdict);
            await using var services=new ServiceCollection().AddSingleton(catalog).AddSingleton<IReadingStore>(store)
                .AddSingleton(credit).AddScoped(_=>new StoryWriter(model)).AddSingleton<ArrivalCoordinator>()
                .BuildServiceProvider(validateScopes:true);
            var reader=new ReaderLibrary(catalog,store,identity,new(model),new(model,credit),credit,
                arrivals:services.GetRequiredService<ArrivalCoordinator>());
            var opening=await reader.StartAsync(book.Book.Id);
            var ready=await reader.SetGenerationAsync(opening.Id,opening.Revision,new(GenerationMode.FullyDynamic,30,80)
                { Model=Model,ReviewMemories=verdict!=Verdict.Disabled,CharacterJournal=true });
            model.Id=ready.Id;
            model.Operation=ready.SubmissionId;
            var next=await reader.WithSnapshot(ready).ChooseAsync(ready.Id,ready.Revision,"sail",ready.SubmissionId);
            Check.That(next.Arrival?.Scheduled!=null,"Missing confirmed review.");
            await next.Arrival!.Scheduled!.WaitAsync(TimeSpan.FromSeconds(8));
            var final=await reader.GetAsync(next.Id);
            var dashboard=await reader.AiActivityAsync(final);
            var messages=dashboard.Exchanges;
            var journal=AgentNames.Display(AgentRole.Journal);
            var memory=AgentNames.Display(AgentRole.Memory);
            var coordinator=AgentNames.Display(AgentRole.Orchestrator);
            var question=messages.SingleOrDefault(e=>e.Sender==journal && e.Recipient==memory &&
                e.Topic=="Find a witnessed connection");
            Check.That((question!=null)==(verdict!=Verdict.Disabled) &&
                (verdict!=Verdict.Unavailable || question?.Status==AgentExchangeStatus.Failed) &&
                messages.Any(e=>e.Sender==journal && e.Recipient==coordinator &&
                    e.Status==AgentExchangeStatus.Delivered) &&
                messages.Any(e=>e.Sender==memory && e.Recipient==coordinator &&
                    e.ParentId==question?.Id && e.Status==AgentExchangeStatus.Delivered)==(verdict==Verdict.Accepted) &&
                dashboard.Jobs.All(j=>messages.Any(e=>e.Id==j.ExchangeId && e.Recipient==j.Agent)) &&
                dashboard.Jobs.Any(j=>j.Agent==AgentNames.Display(AgentRole.Reviewer) &&
                    j is {Task:"Review reflection",DependsOn:"Write reflection",Priority:"Reflection"}) &&
                !JsonSerializer.Serialize(dashboard).Contains(Outcome,StringComparison.Ordinal),
                "A declined result was broadcast, an exchange was unlinked or private evidence was displayed.");
            string[] expected=verdict switch
            {
                Verdict.Disabled=>["journal","journal-review"],
                Verdict.Unavailable=>["memory","journal","journal-review"],
                _=>["memory","memory-review","journal","journal-review"]
            };
            Check.That(model.Calls.SequenceEqual(expected) && model.Linked==(verdict==Verdict.Accepted) &&
                final.Connections.Count==(verdict==Verdict.Accepted ? 1 : 0) && final.Revision==next.Revision+1 &&
                ReaderLibrary.Reflections(final) is [{ Text:Entry }] && final.Minute==next.Minute,
                $"Journal evidence diverged for {verdict} ({string.Join(',',model.Calls)}, link={model.Linked}, " +
                $"connections={final.Connections.Count}, journal={ReaderLibrary.Reflections(final).Count}).");
        }
        Console.WriteLine("Passed reviewed memory to journal handoff, rejection, disabled permission and independent fallback.");
    }
}
