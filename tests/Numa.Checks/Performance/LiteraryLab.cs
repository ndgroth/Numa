using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

// Deterministic authored state, injected transport faults and a separate
// expectation of the reader-visible result. No actual provider or database.
internal static class LiteraryLab
{
    private const string Secret="The concealed package holds an emerald.";
    private const string Closed="The outer hatch is closed.",Open="The outer hatch is open.";
    private const string Shut="La trappe extérieure est fermée.",Ajar="La trappe extérieure est ouverte.";
    private enum Behaviour { Direct, Cautious, Reversing, Custom, Quiet, Exploratory }
    private enum Move { Close, Open, Pause }
    private readonly record struct Command(Move Move,bool Typed,string Fault);
    private sealed record Settings(int Readers,int Turns,int Seed,int Budget,string Faults,int Case,string? Trace);
    private sealed class Violation(string check) : Exception(check);
    private sealed class Counts
    {
        internal int Calls,Faults,Rejected,Generated,Fallbacks,Reloads,Retries,Stale,Turns,Removed,Shared;
        internal long PeakBytes;
    }

    private static void Require(bool ok,string check)
    {
        if (!ok) throw new Violation(check);
    }

    private static Settings Parse(string[] args)
    {
        var values=new Dictionary<string,string>(StringComparer.Ordinal);
        for (int i=0;i<args.Length;i+=2)
            if (i+1>=args.Length || args[i] is not ("--readers" or "--turns" or "--seed" or "--budget" or "--faults" or "--case" or "--trace") ||
                !values.TryAdd(args[i],args[i+1]))
                throw new ArgumentException("Supply each literary lab option once, followed by its value. Use --help for ranges.");
        int Number(string name,int fallback,int min,int max)
        {
            if (!values.TryGetValue(name,out var raw)) return fallback;
            return int.TryParse(raw,NumberStyles.None,CultureInfo.InvariantCulture,out int value) &&
                value>=min && value<=max ? value : throw new ArgumentException($"Choose {name} between {min} and {max}.");
        }
        var settings=new Settings(Number("--readers",12,1,1000),Number("--turns",12,2,500),
            Number("--seed",173,0,int.MaxValue),Number("--budget",512,0,32768),values.GetValueOrDefault("--faults","mixed"),
            Number("--case",0,1,1000),values.GetValueOrDefault("--trace"));
        if (settings.Case>0)
        {
            if (values.ContainsKey("--readers")) throw new ArgumentException("Choose --case or --readers.");
            settings=settings with {Readers=1};
        }
        if (settings.Trace!=null && (settings.Case==0 || settings.Trace.Length<2 || settings.Trace.Length%2!=0 ||
            settings.Trace.Length>settings.Turns*2))
            throw new ArgumentException("A trace needs a case number and two characters per attempted turn.");
        if (settings.Readers*settings.Turns>8000 || settings.Faults is not ("mixed" or "none" or "timeout" or "invalid"))
            throw new ArgumentException("Allow up to 8,000 solo turns. Choose mixed, none, timeout or invalid for --faults.");
        return settings;
    }

    internal static async Task RunAsync(string[] args)
    {
        if (args is ["--help"])
        {
            Console.WriteLine("""
                --literary-lab [--readers 1..1000] [--turns 2..500] [--seed 0..2147483647]
                    [--budget 0..32768] [--faults mixed|none|timeout|invalid]
                Replay a reduced example with --case N --trace CODE in place of --readers.
                --self-check demonstrates failure reduction on an intentionally wrong test expectation.
                Up to 8,000 solo turns, plus bounded shared sessions. Budget counts simulated model calls.
                Defaults are 12 readers, 12 turns, seed 173, 512 calls and mixed faults.
                """);
            return;
        }
        using var limit=new CancellationTokenSource(TimeSpan.FromMinutes(3));
        var token=limit.Token;
        if (args is ["--self-check"])
        {
            await SelfCheckAsync(token);
            return;
        }
        var settings=Parse(args);
        var totals=new Counts();
        var stopwatch=Stopwatch.StartNew();
        var steps=settings.Trace?.Length/2 ?? settings.Turns;
        var trial=settings.Trace!=null ? "trace" : settings.Faults;
        Console.WriteLine($"Literary lab · seed {settings.Seed} · {settings.Readers} independent readers × {steps} turns · {trial} faults · {settings.Budget} simulated calls");
        var editions=new[]{Edition(settings.Turns,false),Edition(settings.Turns,true)};
        var profiles=Enum.GetValues<Behaviour>();
        var selected=new HashSet<Behaviour>();
        for (int i=0;i<settings.Readers;i++)
        {
            token.ThrowIfCancellationRequested();
            int reader=settings.Case==0 ? i : settings.Case-1;
            var profile=profiles[reader%profiles.Length];
            selected.Add(profile);
            bool french=(reader/2+reader)%2!=0;
            var commands=settings.Trace==null ? Plan(settings,reader,profile) : Decode(settings.Trace);
            var edition=editions[french ? 1 : 0];
            var remaining=settings.Budget-totals.Calls;
            try { await SoloAsync(edition,reader,profile,commands,french,remaining,totals,token); }
            catch (Violation failure)
            {
                var diagnostics=new Counts();
                var minimal=await MinimizeAsync(commands,async test=>
                {
                    var left=settings.Budget-totals.Calls-diagnostics.Calls;
                    if (left<remaining && remaining>0 && left<test.Length*3) return false;
                    try { await SoloAsync(edition,reader,profile,test,french,Math.Min(remaining,left),diagnostics,token); }
                    catch (Violation replay) when (replay.Message==failure.Message) {return true;}
                    catch (Violation) {return false;}
                    return false;
                },token);
                throw new InvalidOperationException($"Failed {failure.Message} for {profile} ({(french ? "FR" : "EN")}). " +
                    $"Replay --literary-lab --case {reader+1} --turns {settings.Turns} --budget {remaining} --seed {settings.Seed} --trace {Encode(minimal)}");
            }
        }
        var shared=SharedRealityApplicationChecks.Edition(3);
        for (int i=0;settings.Case==0 && i<Math.Clamp(settings.Readers/2,1,64);i++)
            await SharedAsync(shared,settings.Seed,i,totals,token);
        Require(totals.Removed==settings.Readers && totals.Turns==settings.Readers*steps &&
            totals.Calls<=settings.Budget,"cleanup, budget or turn count");
        Console.WriteLine($"Profiles · {string.Join(", ",selected.Order())}");
        Console.WriteLine($"{totals.Turns} turns · {totals.Generated} reviewed drafts · {totals.Fallbacks} authored outcomes · " +
            $"{totals.Calls} simulated calls · {totals.Faults} injected faults · {totals.Rejected} budget refusals");
        Console.WriteLine($"{totals.Reloads} reloads · {totals.Retries} exact retries · {totals.Stale} stale rejections · " +
            $"{totals.Shared} shared sessions · {totals.Removed} test readings deleted");
        Console.WriteLine($"Peak sampled save {totals.PeakBytes} JSON bytes · {stopwatch.Elapsed.TotalSeconds:F2} s · no network, provider spend or database writes.");
    }

    private static string Encode(Command[] commands)=>string.Concat(commands.Select(c=>
    {
        char verb=c.Move.ToString()[0];
        char fault=c.Fault switch {"timeout"=>'t',"invalid"=>'i',"reject"=>'r',_=>'n'};
        return $"{(c.Typed ? char.ToLowerInvariant(verb) : verb)}{fault}";
    }));

    private static Command[] Decode(string trace)
    {
        var commands=new List<Command>();
        for (int i=0;i<trace.Length;i+=2)
        {
            var move=char.ToUpperInvariant(trace[i]) switch
            {
                'C'=>Move.Close,'O'=>Move.Open,'P'=>Move.Pause,_=>throw new ArgumentException("Use C, O or P in a trace.")
            };
            string fault=trace[i+1] switch
            {
                'n'=>"none",'t'=>"timeout",'i'=>"invalid",'r'=>"reject",_=>throw new ArgumentException("Use n, t, i or r in a trace.")
            };
            commands.Add(new(move,char.IsLower(trace[i]),fault));
        }
        return commands.ToArray();
    }

    private static async Task SelfCheckAsync(CancellationToken token)
    {
        const string trace="PnCnPnOnPn";
        var book=Edition(5,false);
        var totals=new Counts();
        async Task<bool> Detect(Command[] commands)
        {
            var closed=await SoloAsync(book,0,Behaviour.Direct,commands,false,0,totals,token);
            // Deliberately wrong oracle. The hatch is not supposed to stay
            // closed after a later reader action opens it again.
            return commands.Any(c=>c.Move==Move.Close) && !closed;
        }
        var original=Decode(trace);
        var reduced=await MinimizeAsync(original,Detect,token);
        Require(Encode(reduced)=="CnOn" && await Detect(reduced) && totals.Calls==0,
            "The reducer failed to isolate the two-action reversal.");
        Console.WriteLine($"Reducer self-check · intentional expectation error · {trace} reduced to {Encode(reduced)} · {totals.Removed} in-memory readings removed.");
    }

    private static Command[] Plan(Settings settings,int reader,Behaviour profile)
    {
        var random=new Random(unchecked(settings.Seed+reader*1009));
        return Enumerable.Range(0,settings.Turns).Select(i=>
        {
            var move=profile switch
            {
                Behaviour.Direct=>Move.Close,
                Behaviour.Cautious=>i%3==0 ? Move.Open : Move.Pause,
                Behaviour.Reversing=>i%2==0 ? Move.Close : Move.Open,
                Behaviour.Quiet=>Move.Pause,
                _=>(Move)random.Next(3)
            };
            string fault=settings.Faults=="mixed" ? ((i+reader)%7) switch
                {1=>"timeout",3=>"invalid",5=>"reject",_=>"none"} : settings.Faults;
            return new Command(move,profile==Behaviour.Custom,fault);
        }).ToArray();
    }

    private sealed class Provider(AiCreditAccess credit,Counts totals,int budget,bool french) : IStoryProvider
    {
        internal int Remaining=budget;
        internal string? Error;
        internal Guid Reading,Operation;
        internal string Fault="none";
        public bool Enabled=>credit.Current?.Model==ReadingModelOption.LocalId;
        public bool UsesLocalWriting=>true;
        public string LocalWritingModel=>"offline-rehearsal";
        public Task<IReadOnlyList<ReadingModelOption>> ReadingModelsAsync(CancellationToken cancellationToken=default)=>
            Task.FromResult<IReadOnlyList<ReadingModelOption>>([new(ReadingModelOption.LocalId,"Fixture",true)]);

        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,
            CancellationToken cancellationToken=default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!Enabled || credit.Current is not {MaximumCents:20,ReadingLimitCents:50} permit ||
                permit.ReadingId!=Reading || permit.Operation!=Operation) Error="cross-reading or unapproved call";
            var data=JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
            if (data.GetRawText().Contains(Secret,StringComparison.Ordinal)) Error="private fact in model evidence";
            if (Remaining==0) {totals.Rejected++;return Task.FromResult<JsonElement?>(null);}
            Remaining--;
            totals.Calls++;
            if (Fault=="timeout") { totals.Faults++;throw new TimeoutException("Scripted local timeout."); }
            if (Fault=="invalid")
            {
                totals.Faults++;
                return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(new {passage=42}));
            }
            if (task==StoryTask.Reasoning)
            {
                if (Fault=="reject") { totals.Faults++;return Task.FromResult<JsonElement?>(null); }
                return Task.FromResult<JsonElement?>(WritingQualityChecks.Approval);
            }
            var line=data.TryGetProperty("approvedOutcome",out var outcome) ? outcome.GetString() : "";
            var words=line switch
            {
                "The hatch clicked shut."=>"The hatch shut with a soft click.",
                "The hatch swung open."=>"The hatch opened on its hinges.",
                "I paused."=>"I stood still a moment.",
                "La trappe se ferma."=>"La trappe se referma doucement.",
                "La trappe s’ouvrit."=>"La trappe pivota en s’ouvrant.",
                _=>french ? "Je restai immobile un instant." : "I paused."
            };
            return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(new {passage=words}));
        }
    }

    private static async Task<bool> SoloAsync(BookCatalog catalog,int number,Behaviour behaviour,
        Command[] commands,bool french,int budget,Counts totals,CancellationToken token)
    {
        var owner="test-"+number;
        var book=catalog.Latest.Single().Book;
        var store=new MemoryStore();
        var account=await store.BookOwnerAsync(owner,book.Id);
        var credit=new AiCreditAccess(new ReadingGenerationChecks.Meter());
        var provider=new Provider(credit,totals,budget,french);
        var library=new ReaderLibrary(catalog,store,account,new(provider),new(provider,credit),credit);
        var view=await library.StartAsync(book.Id);
        var id=view.Id;
        try
        {
            bool dynamic=behaviour!=Behaviour.Quiet && budget>0;
            if (dynamic)
                view=await library.SetGenerationAsync(id,view.Revision,new(GenerationMode.FullyDynamic,20,50)
                    {Model=ReadingModelOption.LocalId});
            bool closed=false;
            for (int index=0;index<commands.Length;index++)
            {
                token.ThrowIfCancellationRequested();
                var item=commands[index];
                var before=view;
                var choices=view.Choices.Where(c=>c.Id==item.Move.ToString()).ToArray();
                Require(choices.Length==1 && view.Choices.Count<=4,"unavailable or duplicate choice");
                var choice=choices[0];
                provider.Reading=id;
                provider.Operation=view.SubmissionId;
                provider.Fault=item.Fault;
                Task<ReadingView> Commit()=>item.Typed
                    ? library.WithSnapshot(before).CustomAsync(id,before.Revision,choice.Label,before.SubmissionId)
                    : library.WithSnapshot(before).ChooseAsync(id,before.Revision,choice.Id,before.SubmissionId);
                view=await Commit();
                totals.Turns++;
                if (item.Move!=Move.Pause) closed=item.Move==Move.Close;
                var current=view.Snapshot!.Save;
                Require(view.Id==id && current.State.Revision==index+1 && view.Minute==index+1 &&
                    view.Revision==before.Revision+1 && view.History.Count==index+2 &&
                    current.State.Turns[^1].ActionId==choice.Id,"clock, action or identity changed");
                Require(current.State.Facts.Contains("sealed")==closed &&
                    view.Paragraphs.Contains(french ? closed ? Shut : Ajar : closed ? Closed : Open),"stale consequence");
                Require(!view.KnownFacts.Concat(view.Paragraphs).Any(s=>s.Contains(Secret,StringComparison.Ordinal)),
                    "private fact disclosed");
                Require(provider.Error==null,provider.Error ?? "invalid scope");
                bool generated=current.Moments[^1].Source=="ai";
                if (generated) totals.Generated++; else totals.Fallbacks++;
                if (!dynamic || item.Fault!="none") Require(!generated,"unreviewed or unapproved text accepted");
                if (index==0 || index%5==4 || index==commands.Length-1)
                {
                    int calls=totals.Calls;
                    var retry=await Commit();
                    var loaded=await library.GetAsync(id);
                    Require(loaded.Revision==view.Revision && loaded.Paragraphs.SequenceEqual(view.Paragraphs) &&
                        loaded.Choices.SequenceEqual(view.Choices) && retry.Revision==view.Revision &&
                        retry.Paragraphs.SequenceEqual(view.Paragraphs) && calls==totals.Calls,"retry or reload divergence");
                    totals.Retries++;
                    totals.Reloads++;
                    totals.PeakBytes=Math.Max(totals.PeakBytes,JsonSerializer.SerializeToUtf8Bytes(loaded.Snapshot!.Save).LongLength);
                    bool stale=false;
                    try { await library.ChooseAsync(id,before.Revision,choice.Id,Guid.NewGuid()); }
                    catch (InvalidOperationException) { stale=true; }
                    Require(stale && totals.Calls==calls,"a stale selection executed");
                    totals.Stale++;
                }
            }
            return closed;
        }
        catch (Exception ex) when (ex is InvalidOperationException or JsonException or KeyNotFoundException or
            IOException or TimeoutException)
        { throw new Violation("reader path "+ex.GetType().Name); }
        finally
        {
            await library.DeleteAsync(id);
            Require((await store.ListAsync(owner)).Count==0 && credit.Current==null,"temporary reading survived cleanup");
            totals.Removed++;
        }
    }

    private static async Task SharedAsync(PublishedBook edition,int seed,int index,Counts totals,CancellationToken token)
    {
        var session=new SharedRealityApplicationChecks.Room(edition,index%2==0);
        var room=session.Start();
        bool first=(index+seed)%2==0;
        bool grant=index%3!=1;
        for (int phase=0;phase<2;phase++)
        {
            token.ThrowIfCancellationRequested();
            int one=first ? 0 : 1,other=1-one;
            int choose=phase==0 && !grant ? 1 : 0;
            var waiting=await session.Submit(room,one,session.View(room,one).Command(SharedMove.Choose,choose));
            Require(waiting.State!.Minute==room.State!.Minute && waiting.State.Journal.Length==phase,"shared clock advanced on one vote");
            room=await session.Submit(waiting,other,session.View(waiting,other).Command(SharedMove.Choose,0));
            var left=session.View(room,0);
            var right=session.View(room,1);
            Require(left.StoryMinute==right.StoryMinute && left.StoryMinute==(phase==0 ? 4 : 11) &&
                left.Observations.Count==(grant ? phase+1 : 0) && right.Observations.Count==(grant ? 1 : 0) &&
                !left.Observations.Select(o=>o.Text).Intersect(right.Observations.Select(o=>o.Text)).Any(),
                "shared time or private observation divergence");
            first=!first;
        }
        Require(room.Finished && room.State!.Journal.Length==2,"shared ending or journal divergence");
        totals.Shared++;
    }

    private static async Task<Command[]> MinimizeAsync(Command[] trace,Func<Command[],Task<bool>> reproduces,
        CancellationToken token)
    {
        int attempts=0;
        // Keep the original edition and scripted faults. Delete contiguous
        // ranges, then individual steps, only if the same check still fails.
        for (int width=Math.Max(1,trace.Length/2);width>=1 && attempts<32;width/=2)
            for (int start=0;start+width<=trace.Length && trace.Length>1 && attempts<32;)
            {
                token.ThrowIfCancellationRequested();
                var test=trace[..start].Concat(trace[(start+width)..]).ToArray();
                attempts++;
                if (test.Length>0 && await reproduces(test)) trace=test;
                else start+=width;
            }
        return trace;
    }

    private static BookCatalog Edition(int turns,bool french)
    {
        string T(string en,string fr)=>french ? fr : en;
        var book=new BookEdition
        {
            Id=french ? "evening-fr" : "evening-en",Edition="1.0",FormatVersion=BookEdition.DeliberationFormat,
            Title=T("Night shift","La garde de nuit"),Author="Fixture",Cover="cover.png",StartScene="s0",
            Description=T("A watch.","Une garde."),IncidentalPolicy=new(),
            NarrativeStyle=new() { Tense="Past",Perspective="First person",Tone="Quiet" },
            Facts=[new() {Id="sealed",Kind="event",Label=T(Closed,Shut),ReaderVisible=true},
                new() {Id="private",Kind="event",Label=Secret}]
        };
        for (int i=0;i<=turns;i++)
        {
            string next="s"+(i+1);
            book.Scenes.Add(new()
            {
                Id="s"+i,Title=T("Deck","Pont")+" "+i,Chapter=i+1,Location=T("Ship","Navire"),ViewpointName="Camille",
                Passage=T(Open,Ajar),Ending=i==turns,
                Arrivals=[new() {Requires=["sealed"],Passage=T(Closed,Shut)}],
                Actions=i==turns ? [] : [
                    new() {Id="Close",Label=T("Close the hatch","Fermer la trappe"),
                        Passage=T("The hatch clicked shut.","La trappe se ferma."),Add=["sealed","private"],To=next,Minutes=1},
                    new() {Id="Open",Label=T("Open the hatch","Ouvrir la trappe"),
                        Passage=T("The hatch swung open.","La trappe s’ouvrit."),Remove=["sealed"],To=next,Minutes=1},
                    new() {Id="Pause",Label=T("Pause for a moment","Faire une pause"),
                        Passage=T("I paused.","Je fis une pause."),Quiet=true,To=next,Minutes=1}
                ]
            });
        }
        return ProviderAccountingChecks.CreateCatalog(JsonSerializer.SerializeToUtf8Bytes(book,JsonSerializerOptions.Web));
    }
}
