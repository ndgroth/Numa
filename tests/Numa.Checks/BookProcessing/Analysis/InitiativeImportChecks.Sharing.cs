using Numa.Core;
using Numa.BookStudio;
using Numa.Web.Services;
using System.Text.Json;

namespace Numa.Checks;

internal static partial class InitiativeImportChecks
{
    private const string Opening = "Anya opened the customs office. Rell wanted to learn the lunar tariff and planned to ask Omi, the clerk. ";
    private const string First = "Rell promised to tell Tess the lunar tariff";
    private const string Next = "Tess would then relay the lunar tariff to Jan";
    private const string Rival = "Rell could help either Tess or Jan by sharing the lunar tariff, but only one of them";
    private const string Unrelated = "Tess spoke to Jan about the festival.";
    private static Fixture Network(string middle)
    {
        var f = Create(Opening+middle+" "+Clue,"Jan");
        // Named speakers may interact. No incidental listening is assumed.
        var reading = f.Draft.Literary!;
        var draft = f.Draft with
        {
            Literary = reading with { Observations=[reading.Observations.Single() with
                { Evidence=new("public",Opening.Trim()) }] },
            Scenes=f.Draft.Scenes.Select(s => s with
                { Participants=s.Participants.Select(p => p with { HearsSpeech=false }).ToList() }).ToList()
        };
        return f with { Draft=draft };
    }

    private sealed class SocialEditor(string mode,IStoryProvider? local=null,CancellationTokenSource? cancel=null)
        : IStoryProvider
    {
        public bool Enabled => true;
        internal int Proposals, Reviews;
        private string? firstInput;

        public Task<JsonElement?> AskAsync(StoryTask task,string prompt,object input,int maxTokens,CancellationToken token=default)
        {
            if (prompt.Contains("NUMA_INDEPENDENT_GOAL_REVIEW"))
                return Result(new { actor="Rell",source="Omi",purpose="wanted to learn",visible="brass placard",
                    alreadyKnown=false,approved=true });
            if (prompt.Contains("NUMA_INDEPENDENT_GOAL"))
                return Result(new { actor="Rell",source="Omi",topic=Topic,objective=Purpose,question=Question,
                    delay=2,retryAfter=3,observation=Clue });
            throw new InvalidOperationException("Unexpected review.");
        }

        public async Task<JsonElement?> AskStructuredAsync(StoryTask task,string prompt,object input,JsonElement schema,
            int maxTokens,CancellationToken token=default)
        {
            if (!prompt.Contains("NUMA_REPORT_")) return await AskAsync(task,prompt,input,maxTokens,token);
            var review = prompt.Contains("NUMA_REPORT_REVIEW");
            var data = JsonSerializer.Serialize(input,JsonSerializerOptions.Web);
            Check.That(!data.Contains("private",StringComparison.OrdinalIgnoreCase) && !data.Contains("guest-") &&
                !data.Contains("distant quay") && schema.GetRawText().Contains("rivals"),
                "only public local evidence and eligible contacts reach the readers");
            if (review)
            {
                Reviews++;
                Check.That(firstInput == null || data == firstInput,"independent review does not receive proposed recipients");
                cancel?.Cancel();
                token.ThrowIfCancellationRequested();
                if (mode == "missing") return null;
            }
            else { Proposals++; firstInput=data; }
            if (local != null) return await local.AskStructuredAsync(task,prompt,input,schema,maxTokens,token);
            if (mode == "none") return await Result(new { rows=Array.Empty<object>() });
            var rivalry = mode == "rivals";
            var recipient = mode == "user" ? "Anya" : mode == "source" ? "Omi" :
                mode == "wrong" && review || rivalry && review ? "Jan" : "Tess";
            var evidence = rivalry ? Rival : mode == "invented" ? "a plan invented for Tess" : First;
            return await Result(new { rows=new[] { new
            {
                number=1, mode=rivalry ? "rivals" : "chain", recipient,evidence,
                other=recipient == "Jan" ? "Tess" : "Jan", additional=rivalry ? (review ? null : "Jan") : Next
            } } });
        }
        private static Task<JsonElement?> Result(object value) =>
            Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(value,JsonSerializerOptions.Web));
    }

    internal static async Task SharingAsync()
    {
        var root = Directory.CreateTempSubdirectory("numa-report-");
        try
        {
            var f = Network(First+". "+Next+".");
            async Task<StudioDraft> ReadAsync(Fixture original,IStoryProvider provider,string key,CancellationToken token=default)
            {
                var result = await InitiativeReview.EnrichAsync(original.Draft,original.Source,provider,
                    Path.Combine(root.FullName,key),null,token);
                Check.That(InitiativeReview.Problems(result,original.Source).Count == 0,"valid sharing plan");
                return result;
            }
            var editor = new SocialEditor("chain");
            var read = await ReadAsync(f,editor,"chain");
            var ids = read.Cast.ToDictionary(c => c.Name,c => c.Id);
            var sharing = read.Initiatives!.Goals.Single().Sharing!;
            Check.That(editor is { Proposals:1, Reviews:1 } && read.Initiatives.Version == 2 &&
                sharing.RecipientId == ids["Tess"] && sharing.NextId == ids["Jan"] && sharing.RivalId == null,
                "confirm both links and distinguish a sequence from competing recipients");
            var resumed = await ReadAsync(f,StudioModelCalls.CacheOnly,"chain");
            Check.That(resumed.Initiatives!.EvidenceHash == read.Initiatives.EvidenceHash,"offline review preserves the evidence");
            foreach (var mode in new[] { "none","wrong","user","source","invented","missing" })
            {
                var invalid = new SocialEditor(mode);
                var held = await ReadAsync(f,invalid,mode);
                await ReadAsync(f,invalid,mode);
                Check.That(held.Initiatives is { Version:1,Goals:[{Sharing:null}] } &&
                    invalid is { Proposals:1, Reviews:<=1 },"invalid reports never erase the independently approved goal");
            }
            var changed = read with { Scenes=read.Scenes.Select(s => s with
                { Participants=s.Participants.Where(p => p.PersonId != ids["Jan"]).ToList() }).ToList() };
            Check.That(InitiativeReview.Problems(changed,f.Source).Count != 0,
                "a missing second speaker invalidates the plan");
            using var pause = new CancellationTokenSource();
            await Check.ThrowsAsync<OperationCanceledException>(() =>
                ReadAsync(f,new SocialEditor("chain",cancel:pause),"pause",pause.Token),"pause the recipient review");
            var restart = new SocialEditor("chain");
            await ReadAsync(f,restart,"pause");
            Check.That(restart is { Proposals:0, Reviews:1 },"only the interrupted independent review is repeated");

            async Task<SavedRun> PlayAsync(Fixture fixture,StudioDraft draft,string name)
            {
                var folder = Path.Combine(root.FullName,name+"-edition");
                EditionCompiler.Write(folder,"channel","1.0","The crossing","Writer",draft,fixture.Source,[fixture.Role]);
                var published = new BookCatalog(folder).Current("channel");
                var book = published.Book;
                Check.That(book.FormatVersion == BookEdition.SocietyFormat && book.EventRules.Count == 6 &&
                    !File.ReadAllText(Path.Combine(folder,"book.json")).Contains("sharing\":",StringComparison.OrdinalIgnoreCase),
                    "publish bounded alternatives without private sharing decisions");
                var start = PreviewNavigation.Open(published,published.StartReading("as-"+fixture.Role));
                var leave = StoryEngine.Available(book,start.State).Single(ReadingControls.Continue);
                var away = await PreviewNavigation.AdvanceAsync(published,start,leave.Id,null,() => null);
                var wait = await PreviewNavigation.AdvanceAsync(published,away,null,"wait 16 minutes",() => null);
                return JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(wait))!;
            }
            var chain = await PlayAsync(f,read,"chain");
            var messages = chain.State.SocialHistory.Where(s => s.Kind == "relay").ToArray();
            Check.That(messages.Length == 2 && messages[0].SubjectId == ids["Tess"] &&
                messages[1].ActorId == ids["Tess"] && messages[1].SubjectId == ids["Jan"] &&
                messages[0].EvidenceSource == messages[1].EvidenceSource &&
                chain.State.CharacterMemories.Any(m => m.CharacterId == ids["Jan"] && m.ReportedBy == ids["Tess"] && m.Item == Clue) &&
                !chain.State.CharacterMemories.Any(m => m.CharacterId == f.Role && m.ReportedBy != null && m.Topic == Topic),
                "an imported inspection starts a delayed two-hop report outside the viewpoint");
            var rivals = Network(Rival+".");
            var sides = await ReadAsync(rivals,new SocialEditor("rivals"),"rivals");
            var decision = await PlayAsync(rivals,sides,"rivals");
            var support = decision.State.SocialHistory.Single(s => s.Kind == "relay");
            Check.That(support.SubjectId == ids["Tess"] &&
                SocialDynamics.Attitude(decision.State,ids["Tess"],f.Actor).Loyalty == 1 &&
                SocialDynamics.Attitude(decision.State,ids["Jan"],f.Actor).Loyalty == 0,
                "two mutually exclusive approved beneficiaries compete for a single intervention");
            Console.WriteLine("Passed automatic report chains, competing recipients, source checks, privacy, resume and play.");
        }
        finally { root.Delete(true); }
    }

    internal static async Task SocietyLocalAsync(string model,bool discover)
    {
        using var http = LiteraryAudit.LocalClient();
        var installed = await OllamaStoryEmbeddings.InstalledAsync(http,model);
        var local = new LiteraryAudit.LocalAnalysis(http,installed.Name);
        if (discover)
        {
            await DiscoverAsync(local,true);
            return;
        }
        int positive = 0, unsupported = 0;
        foreach (var (mode,text) in new[] { ("single",First+". Jan waited nearby."),("chain",First+". "+Next+"."),
            ("rivals",Rival+"."),("none",Unrelated) })
        {
            var f = Network(text);
            var folder = Directory.CreateTempSubdirectory("numa-social-local-");
            try
            {
                var read = await InitiativeReview.EnrichAsync(f.Draft,f.Source,new SocialEditor(mode,local),
                    folder.FullName,null,default);
                Check.That(InitiativeReview.Problems(read,f.Source).Count == 0,"valid local report study");
                var sharing = read.Initiatives!.Goals.Single().Sharing;
                var actual = sharing == null ? "none" : sharing.NextId != null ? "chain" : sharing.RivalId != null ? "rivals" : "single";
                var names = read.Cast.ToDictionary(c => c.Id,c => c.Name);
                if (mode == "none") unsupported += sharing == null ? 0 : 1;
                else if (sharing != null && actual == mode && mode switch
                {
                    "single" => names[sharing.RecipientId] == "Tess",
                    "chain" => names[sharing.RecipientId] == "Tess" && names[sharing.NextId!] == "Jan",
                    _ => new HashSet<string> { names[sharing.RecipientId],names[sharing.RivalId!] }.SetEquals(["Tess","Jan"])
                }) positive++;
                Console.WriteLine($"Expected {mode} · found {actual} · " +
                    (sharing == null ? "no report" : names[sharing.RecipientId] +
                     (sharing.NextId != null ? " to "+names[sharing.NextId] : sharing.RivalId != null ? " or "+names[sharing.RivalId] : "")));
            }
            finally { folder.Delete(true); }
        }
        Console.WriteLine($"{installed.Name} · supplied participants and goal · {positive}/3 correct sharing routes, " +
            $"{unsupported}/1 unsupported control.");
    }
}
