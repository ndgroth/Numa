using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Text.Json;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class TurnBudgetChecks
{
    // Use the reader service and a serializing store with a local provider stub.
    internal static async Task RunAsync(BookCatalog catalog, int rounds = 2)
    {
        using var stub = new ProviderStub();
        using var http = new HttpClient(stub);
        var local = ProviderStub.Services(http,false);
        var online = ProviderStub.Services(http,true);
        var measures = new Dictionary<string,List<double>>();
        void Record(string key, double value)
        {
            if (!measures.TryGetValue(key,out var list)) measures.Add(key,list=[]);
            list.Add(value);
        }
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument,l) =>
        {
            if (instrument.Meter.Name=="Numa.Story") l.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<int>((metric,value,tags,_)=>Record(metric.Name,value));
        listener.SetMeasurementEventCallback<double>((metric,value,tags,_)=>
        {
            var key = metric.Name;
            foreach (var tag in tags)
                if (tag.Key=="stage") key = (string)tag.Value!;
            Record(key,value);
        });
        listener.Start();
        foreach (var id in new[]{"gold-rush","tom-sawyer","war-and-peace"})
        {
            if (catalog.Latest.FirstOrDefault(b=>b.Book.Id==id) is not { } book) continue;
            var scenario = book.Book.Scenarios.FirstOrDefault(s=>s.Id=="as-source-narrator")?.Id;
            var reference = new List<string>();
            foreach (var custom in new[]{false,true})
            {
                var store = new MemoryStore();
                const string owner = "timing";
                await store.GrantBookAsync(owner,id,CancellationToken.None);
                // Prepared buttons must remain local even when a provider is
                // available. Typed comparisons deliberately run offline.
                var (writer,menus)=custom ? local : online;
                var reader = new ReaderLibrary(catalog,store,new TestIdentity(owner,registered:true),writer,menus);
                for (int round=-1;round<rounds;round++)
                {
                    var current = await reader.StartAsync(id,scenario);
                    if (round==0) measures.Clear();
                    for (int index=0;index<4;index++)
                    {
                        var choice = current.Choices.First();
                        // This benchmark submits an end-of-section menu choice in both modes.
                        var part=Math.Max(0,current.SourceSegments.Count-1);
                        var start = Stopwatch.GetTimestamp();
                        current = custom
                            ? await reader.CustomAsync(current.Id,current.Revision,choice.Id,current.SubmissionId,sourcePart:part)
                            : await reader.ChooseAsync(current.Id,current.Revision,choice.Id,current.SubmissionId,sourcePart:part);
                        Record("turn",Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                        if (!custom && round==-1) reference.Add(current.History[^1].Text);
                        Check.That(current.History[^1].Text==reference[index],"typed and prepared commands retain identical consequences");
                    }
                    var save = (await store.GetAsync(owner,current.Id)).Save;
                    Record("bytes",JsonSerializer.SerializeToUtf8Bytes(save).Length);
                    await store.DeleteAsync(owner,current.Id);
                }
                Check.That(stub.Calls==0 && !measures.ContainsKey(StoryMetrics.ProviderRequests.Name) &&
                    measures["bytes"].Max() < 1024*1024 && measures["resolve"].Count==rounds*4,
                    "an offline four-turn sample has no generation calls and stays under the save budget");
                if (rounds>2)
                {
                    string Stats(string stage)
                    {
                        var list = measures[stage].Order().ToArray();
                        var p95 = (int)Math.Ceiling(.95*list.Length)-1;
                        return $"{stage} {list[(list.Length-1)/2]:F3}/{list[p95]:F3}";
                    }
                    Console.WriteLine($"{id} {(custom ? "custom" : "prepared")} n={rounds*4} ms median/p95 " +
                        string.Join(", ",new[]{"turn","resolve","render","menu","save"}.Select(Stats)) +
                        $", {measures["bytes"].Max()} bytes, 0 requests/retries/tokens/USD, 0 mismatches");
                }
            }
        }

    }
}
