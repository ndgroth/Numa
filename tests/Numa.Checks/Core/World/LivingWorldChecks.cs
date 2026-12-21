using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class LivingWorldChecks
{
    private sealed class TestCredits : IAiCreditStore, IAsyncDisposable
    {
        public Task<IAsyncDisposable?> TryLockAiOperationAsync(string owner,Guid operation) =>
            Task.FromResult<IAsyncDisposable?>(this);
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        public Task<Guid?> ReserveAiCreditsAsync(string owner,Guid operation,int maximumCents,int reservationCents,CancellationToken token) =>
            throw new InvalidOperationException("The simulated provider cannot spend credits.");
        public Task SettleAiCreditsAsync(Guid reservation,int chargedCents,string? generationId,decimal? providerCostUsd) =>
            throw new InvalidOperationException("The simulated provider cannot spend credits.");
    }

    private const string Request = "Trace the passage past the console";
    private const string Addition = """
        {"accepted":true,"title":"Explore the passage","location":"Forward window","objectChanges":[],
         "passage":"A ladder leads down to the loft. On the loft rail a free chalk stick lies within reach. In the loft Rin greets me in our ordinary language.",
         "additions":[
           {"kind":"place","name":"loft","evidence":"console","observation":"A ladder leads down to the loft.",
            "recall":"Remember the loft","memory":"I remember the ladder to the loft.",
            "route":{"evidence":"A ladder leads down","go":{"label":"Climb down to the loft","outcome":"I climb down the ladder."},
             "back":{"label":"Climb back up","outcome":"I climb back up the ladder."},"minutes":3,"blockedBy":["storm"]}},
           {"kind":"object","name":"chalk stick","at":"loft","evidence":"console",
            "observation":"On the loft rail a free chalk stick lies within reach.",
            "recall":"Remember the chalk stick","memory":"I remember a chalk stick.",
            "object":{"evidence":"free chalk stick lies within reach","consumed":true,
             "take":{"label":"Take the chalk stick","outcome":"I pick up the chalk stick."},
             "leave":{"label":"Leave the chalk stick","outcome":"I leave the chalk stick here."},
             "use":{"label":"Use the chalk stick","outcome":"I use the last of the chalk stick."}}},
           {"kind":"person","name":"Rin","at":"loft","evidence":"silent station",
            "observation":"In the loft Rin greets me in our ordinary language.",
            "recall":"Remember Rin","memory":"I remember Rin by the ladder.",
            "resident":{"evidence":"Rin greets me in our ordinary language","communication":{"speaks":["ordinary"],"understands":["ordinary"]},
             "exchange":{"label":"Ask Rin about the shift","question":"Can we share the shift?",
                "answer":"I will share the shift with you.","relationship":"I will share the shift with you."}}}],
         "choices":[{"label":"Listen to the ventilation","outcome":"A fan rattles."}]}
        """;
    private const string Approved = """{"opening":true,"additions":[true,true,true],"choices":[true]}""";
    private const string Branch = """
        {"accepted":true,"title":"Consider the crossing","location":"Flight deck","objectChanges":[],
         "passage":"Our last chance to turn comes now.",
         "choices":[{"label":"Leave the station behind","outcome":"We leave orbit forever. We need a new port.",
          "commitment":"We leave orbit forever.","objective":"We need a new port.",
          "next":[{"label":"Settle at the first port","outcome":"We find a welcome and stay."}]}]}
        """;

    internal static async Task RunAsync()
    {
        var catalog = new BookCatalog(Program.Fixture());
        var book = catalog.Current("station-at-dawn");
        using var provider = new ProviderStub();
        using var http = new HttpClient(provider);
        var (writer,menus) = ProviderStub.Services(http,true);
        var proposed = Addition;
        var verdict = Approved;
        int chapter = 0;
        bool reject = false;
        var access = new AiCreditAccess(new TestCredits());
        Guid? authorizedChapter = null;
        provider.Reply = (instruction,input) =>
        {
            if (input.TryGetProperty("addressee",out var recipient) && recipient.GetString() == "Rin")
            {
                Check.That(input.GetProperty("location").GetString() == "loft" &&
                    !input.GetRawText().Contains("Chen",StringComparison.Ordinal) &&
                    !input.GetRawText().Contains("The ship settles",StringComparison.Ordinal),
                    "only the current room and shared conversation reach a newly discovered speaker");
                return input.TryGetProperty("proposedReply",out _) ? """{"approved":true}""" :
                    """{"reply":"Is the next shift yours?"}""";
            }
            bool review = input.TryGetProperty("context",out var context) && input.TryGetProperty("choices",out _) &&
                input.TryGetProperty("passage",out _);
            if ((review ? context : input).TryGetProperty("nextChapter",out var next) && next.ValueKind == JsonValueKind.True)
            {
                var facts = review ? context : input;
                if (authorizedChapter.HasValue)
                    Check.That(access.Current?.Operation == authorizedChapter.Value && access.Current.Owner == "living-world",
                        "chapter drafting and review use only the authorized custom prompt receipt");
                Check.That(facts.GetProperty("activeCommitment").GetString() == "We leave orbit forever." &&
                    facts.GetProperty("chapters").GetArrayLength() is > 0 and <= 8 &&
                    !facts.GetRawText().Contains("We find a welcome",StringComparison.Ordinal) &&
                    !facts.GetRawText().Contains("The ship settles",StringComparison.Ordinal),
                    "a chapter gets a bounded record of commitments without the unread fallback or published ending");
                if (review) return reject ? """{"opening":true,"choices":[true],"chapter":false}""" :
                    """{"opening":true,"choices":[true],"chapter":true}""";
                chapter++;
                var objective = $"We need a chart for crossing {chapter+1}.";
                var progress = $"We reach port {chapter}.";
                return JsonSerializer.Serialize(new { accepted=true, title=$"Crossing {chapter}", location=$"Port {chapter}",
                    objectChanges=Array.Empty<string>(), passage=progress+" "+objective, chapter=new { objective,progress },
                    choices=new[]{ new { label="Stay at this port", outcome=$"We stay in port {chapter}." } } });
            }
            if (review) return verdict;
            return instruction.Contains("optional side scene",StringComparison.Ordinal) ? proposed : "{}";
        };
        var start = PreviewNavigation.Open(book,book.StartReading(null));
        foreach (var invalid in new[]{ Addition.Replace("\"minutes\":3","\"minutes\":0"),
            Addition.Replace("\"at\":\"loft\"","\"at\":\"hidden port\""),
            Addition.Replace("\"speaks\":[\"ordinary\"]","\"speaks\":[\"unknown\"]"),
            Addition.Replace("\"understands\":[\"ordinary\"]","\"understands\":[]"),
            Addition.Replace("\"evidence\":\"free chalk stick lies within reach\"","\"evidence\":\"No such prop\"") })
        {
            proposed = invalid;
            Check.That(await writer.ImagineDetourAsync(book,start,Request) == null,
                "bad time, unknown occupancy, unsupported speech, language barriers and missing reach evidence fail closed");
        }
        proposed = Addition;
        const string owner = "living-world";
        var store = new MemoryStore();
        var library = new ReaderLibrary(catalog, store, await store.BookOwnerAsync(owner, book.Book.Id), writer, menus);
        var run = await library.StartAsync(book.Book.Id);
        run = await library.CustomAsync(run.Id,run.Revision,Request);
        Check.That(run.Contacts.Count == 0 && !run.Choices.Any(a => a.Id == "world-1-take"),
            "visible remote people and objects are inaccessible before travel");
        var open = (await store.GetAsync(owner,run.Id)).Save.State;
        var storm = open with { Environment=new("Storm","A storm is building.","The sky darkens.",null,null,1) { Kind="storm" } };
        Check.That(!StoryEngine.Available(book.Book,storm).Any(a => a.Id == "world-0-go"),
            "an established access condition removes the route");
        Check.Throws<InvalidOperationException>(() => ReadingWorld.Perform(book.Book,storm,"world-0-go"),
            "an unavailable route cannot be forced");
        var visited = await library.ChooseAsync(run.Id,run.Revision,"world-0-go");
        Check.That(visited.Location == "loft" && visited.Minute == open.Minute+3 && visited.Contacts.Single().Name == "Rin" &&
            visited.Choices.Count <= 4 && visited.Choices.Any(c => c.Id == "world-0-back"),
            "movement changes local contacts, reach, clock and ways out");
        var talk = await library.SpeakAsync(run.Id,visited.Revision,visited.Contacts.Single().Id,"Can we share the shift?");
        var spoken = (await store.GetAsync(owner,run.Id)).Save.State;
        Check.That(talk.Paragraphs.Last().Contains("I will share",StringComparison.Ordinal) &&
            spoken.CharacterMemories.Any(m => m.CharacterId == "world:2" && m.Kind == "heard-from") &&
            spoken.CharacterMemories.All(m => m.CharacterId != "engineer-chen") &&
            talk.KnownFacts.Contains("Rin · I will share the shift with you."),
            "the exchange updates both participants and keeps a remote authored contact out of its audience");
        talk = await library.SpeakAsync(run.Id,talk.Revision,talk.Contacts.Single().Id,"When should I come back?");
        Check.That(talk.Paragraphs.Last().Contains("Is the next shift yours?",StringComparison.Ordinal),
            "free dialogue with a resident receives the independently checked reply");
        run = await library.CustomAsync(run.Id,talk.Revision,"Take the chalk stick");
        run = await library.CustomAsync(run.Id,run.Revision,"Leave the chalk stick");
        run = await library.CustomAsync(run.Id,run.Revision,"Climb back up");
        run = await library.CustomAsync(run.Id,run.Revision,"return");
        Check.That(run.Inventory.Count == 0 && run.Contacts.All(c => c.Name != "Rin") &&
            run.KnownFacts.Contains("Rin · I will share the shift with you."),"departure preserves memory and removes access");
        await Check.ThrowsAsync<InvalidOperationException>(() => library.CustomAsync(run.Id,run.Revision,"Take the chalk stick"),
            "a remote item cannot be generated again by a pickup prompt");
        run = await library.CustomAsync(run.Id,run.Revision,"Climb down to the loft");
        run = await library.CustomAsync(run.Id,run.Revision,"Take the chalk stick");
        var carried = run;
        run = await library.CustomAsync(run.Id,run.Revision,"Use the chalk stick");
        var used = (await store.GetAsync(owner,run.Id)).Save.State;
        Check.That(run.Inventory.Count == 0 && used.PersonalItems.Single().Consumed &&
            !StoryEngine.Available(book.Book,used).Any(a => a.WorldAction?.Kind == "take"),
            "revisiting recovers the same object and consumption is final");
        var fork = await library.ForkAsync(run.Id,carried.History.Count-1);
        Check.That(fork.Inventory.Count == 1 && fork.Location == "loft" && fork.Contacts.Count == 1,
            "a fork restores graph position, contacts and custody");
        var preview = await PreviewNavigation.AdvanceAsync(book,start,null,Request,()=>writer);
        var blocked = preview with { State=storm };
        int beforeBlocked = provider.Calls;
        await Check.ThrowsAsync<InvalidOperationException>(() =>
            PreviewNavigation.AdvanceAsync(book,blocked,null,"Climb down to the loft",()=>writer),
            "a typed route request cannot bypass a block");
        Check.That(provider.Calls == beforeBlocked,"an unavailable typed route never asks for new prose");
        preview = await PreviewNavigation.AdvanceAsync(book,preview,"world-0-go",null,()=>null);
        preview = await PreviewNavigation.AdvanceAsync(book,preview,"world-2-talk",null,()=>null);
        Check.That(preview.State.WorldHistory[^1].Relationship != null,"Studio can play the reviewed exchange offline");
        var signalOnly = preview.State.Additions.ToList();
        var rin = signalOnly[2];
        signalOnly[2] = rin with { Detail = rin.Detail with
            { Resident=new("waves",new CommunicationProfile { Speaks=[],Understands=[],Signal="waves" }) } };
        var quiet = preview.State with { Additions=signalOnly };
        Check.Throws<InvalidOperationException>(() => ReadingWorld.Speak(book.Book,quiet,"world:2","Hello","speech"),
            "no speech mode can be forced on a resident without a shared language");
        var signal = ReadingWorld.Speak(book.Book,quiet,"world:2","waves","signal");
        Check.That(signal.Action.Speech.Count == 0 && signal.State.CharacterMemories.Last().Kind == "observed-signal",
            "an evidenced signal conveys no spoken words");

        proposed = """
            {"accepted":true,"title":"Inspect the rail","location":"loft","objectChanges":[],
             "passage":"Steps lead from the loft to a landing.",
             "additions":[{"kind":"place","name":"landing","evidence":"share the shift",
              "observation":"Steps lead from the loft to a landing.","recall":"Remember the landing","memory":"I remember the landing.",
              "route":{"evidence":"Steps lead from the loft","minutes":2,
              "go":{"label":"Descend to the landing","outcome":"I follow the steps."},
              "back":{"label":"Return to the loft","outcome":"I climb the steps."}}}],
             "choices":[{"label":"Listen to the ventilation","outcome":"The fan stops."}]}
            """;
        verdict = """{"opening":true,"additions":[true],"choices":[true]}""";
        preview = await PreviewNavigation.AdvanceAsync(book,preview,null,"Inspect the rail",()=>writer);
        preview = await PreviewNavigation.AdvanceAsync(book,preview,null,"Descend to the landing",()=>null);
        Check.That(preview.Moments[^1].Location=="landing" && !ReadingWorld.Encounter(book.Scene(preview.State.SceneId),preview.State).People.Any(),
            "a new connection can originate at a previously discovered place");
        preview = await PreviewNavigation.AdvanceAsync(book,preview,null,"Return to the loft",()=>null);
        Check.That(ReadingWorld.Position(preview.State)==0 && preview.Moments[^1].Location=="loft",
            "a nested return follows its actual edge");

        proposed = Branch;
        verdict = """{"opening":true,"choices":[true,true]}""";
        run = await library.StartAsync(book.Book.Id);
        run = await library.CustomAsync(run.Id,run.Revision,"Consider another crossing");
        run = await library.ChooseAsync(run.Id,run.Revision,"detour-0");
        Check.That(run.Chapter == 2 && run.KnownFacts.Contains("We need a new port."),"a commitment begins its own chapter");
        reject = true;
        await Check.ThrowsAsync<InvalidOperationException>(() =>
            library.ChooseAsync(run.Id,run.Revision,ReaderDetours.ContinueChapter),"rejected chapters cannot change the branch");
        reject = false;
        for (int i=0;i<10;i++)
        {
            var before = run;
            var token = Guid.NewGuid();
            run = await library.ChooseAsync(run.Id,run.Revision,ReaderDetours.ContinueChapter,token);
            int calls = provider.Calls;
            var repeated = await library.ChooseAsync(before.Id,before.Revision,ReaderDetours.ContinueChapter,token);
            Check.That(provider.Calls == calls && repeated.Chapter == run.Chapter && run.Chapter == i+3,
                "a continuation and its replay produce exactly one chapter");
        }
        var savedCalls = provider.Calls;
        var ending = await library.ChooseAsync(run.Id,run.Revision,"detour-0");
        var early = await library.ForkAsync(ending.Id,2);
        Check.That(ending.Ended && early.Chapter == 2 && early.KnownFacts.Contains("We need a new port.") &&
            !early.KnownFacts.Any(f => f.Contains("chart for crossing",StringComparison.Ordinal)) &&
            (await library.ChooseAsync(early.Id,early.Revision,"detour-0")).Ended && provider.Calls == savedCalls,
            "long branches and earlier forks retain distinct offline endings and objectives");
        var metered = new ReaderLibrary(catalog,store,new TestIdentity(owner,registered:true),writer,menus,access);
        var paid = await metered.ForkAsync(ending.Id,2);
        Check.That(paid.CanRequestChapter && paid.Choices.Single().Id == "detour-0",
            "metered readers always get a free saved ending and a separate prompt for generation");
        await Check.ThrowsAsync<AiCreditsException>(() =>
            metered.ChooseAsync(paid.Id,paid.Revision,ReaderDetours.ContinueChapter,paid.SubmissionId),
            "a forged prepared choice cannot authorize a chapter");
        await Check.ThrowsAsync<AiCreditsException>(() =>
            metered.CustomAsync(paid.Id,paid.Revision,ReaderDetours.ChapterRequest,paid.SubmissionId),
            "an unchecked custom prompt cannot authorize a chapter");
        Check.That(savedCalls == provider.Calls && access.Current == null,"refusals never call a model or grant credit access");
        authorizedChapter = paid.SubmissionId;
        var generated = await metered.CustomAsync(paid.Id,paid.Revision,ReaderDetours.ChapterRequest,paid.SubmissionId,paidAi:true);
        savedCalls = provider.Calls;
        var retry = await metered.CustomAsync(paid.Id,paid.Revision,ReaderDetours.ChapterRequest,paid.SubmissionId,paidAi:true);
        Check.That(retry.Chapter == 3 && retry.Revision == generated.Revision && access.Current == null &&
            (await metered.ChooseAsync(retry.Id,retry.Revision,retry.Choices.Single().Id,retry.SubmissionId)).Ended &&
            savedCalls == provider.Calls,"retries and the offline ending do not request new model work");
        Console.WriteLine("Passed interactive world additions, travel, communication, custody, chapter progression and rollback.");
    }
}
