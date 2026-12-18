using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ProgressiveStudyChecks
{
    private const string Request = "Study: forward window";
    private const string Inference = "The forward window may help the crew judge their approach.";

    internal static async Task RunAsync()
    {
        var root=Directory.CreateTempSubdirectory("numa-study-");
        try
        {
            var fixture=Program.Fixture("station");
            var folder=root.CreateSubdirectory("station");
            File.Copy(Path.Combine(fixture,"world","characters.json"),Path.Combine(folder.CreateSubdirectory("world").FullName,"characters.json"));
            File.Copy(Path.Combine(fixture,"assets","cover.png"),Path.Combine(folder.CreateSubdirectory("assets").FullName,"cover.png"));
            var source=await File.ReadAllTextAsync(Path.Combine(fixture,"book.json"));
            source=source.Replace("I check the silent receiver while the captain waits nearby.",
                "I watch the silent station through the forward window.",StringComparison.Ordinal);
            await File.WriteAllTextAsync(Path.Combine(folder.FullName,"book.json"),source);
            await File.WriteAllTextAsync(Path.Combine(folder.FullName,"world.json"),"""
                {"entries":[
                 {"id":"indicator","kind":"object","name":"Indicator","status":"established","publicFrom":1,
                  "description":"The indicator glows amber.","detail":"Private working note","source":"Private source file",
                  "tags":["scene:flight-deck"]},
                 {"id":"secret","kind":"object","name":"Hidden key","status":"established","publicFrom":3,
                  "description":"The key opens the safe.","source":"Private source file","tags":["scene:flight-deck"]}
                ]}
                """);
            var catalog=new BookCatalog(root.FullName);
            var book=catalog.Current("station-at-dawn");
            using var provider=new ProviderStub();
            using var http=new HttpClient(provider);
            var (writer,menus)=ProviderStub.Services(http,true);
            var store=new MemoryStore();
            const string owner="local-study";
            var reader=new ReaderLibrary(catalog,store,new TestIdentity(owner),writer,menus);
            bool approve=true;
            int calls=0;
            provider.Reply=(instruction,input)=>
            {
                if (!instruction.Contains("visible detail",StringComparison.Ordinal)) return "{}";
                calls++;
                var json=input.GetRawText();
                Check.That(!json.Contains("The key opens",StringComparison.Ordinal) &&
                    !json.Contains("Private",StringComparison.Ordinal) && !json.Contains("The ship settles",StringComparison.Ordinal),
                    "the targeted investigation sends no working notes, locked detail or later scene");
                if (instruction.Contains("Independently verify",StringComparison.Ordinal))
                    return approve ? """{"approved":true}""" : """{"approved":false}""";
                return JsonSerializer.Serialize(new { evidence="forward window",inference=Inference });
            };
            var run=await reader.StartAsync(book.Book.Id);
            var opened=(await store.GetAsync(owner,run.Id)).Save.State;
            int initial=provider.Calls;
            await Check.ThrowsAsync<InvalidOperationException>(()=>reader.CustomAsync(run.Id,run.Revision,"Study: hidden key"),
                "an unavailable target is rejected before drafting");
            var known=await reader.CustomAsync(run.Id,run.Revision,"Study: the indicator");
            var detail=string.Join(' ',known.Paragraphs);
            Check.That(detail.Contains("glows amber",StringComparison.Ordinal) && !detail.Contains("Private",StringComparison.Ordinal) &&
                provider.Calls==initial,"a disclosed guide entry costs no model call");
            var first=await reader.CustomAsync(run.Id,known.Revision,Request,known.SubmissionId);
            var replay=await reader.CustomAsync(run.Id,known.Revision,Request,known.SubmissionId);
            Check.That(calls==2 && first.Revision==replay.Revision &&
                first.Paragraphs.Last().Contains(Inference,StringComparison.Ordinal),
                "the requested detail is reviewed once and a replay uses its receipt");
            var again=await reader.CustomAsync(run.Id,first.Revision,"study: Forward Window");
            var saved=(await store.GetAsync(owner,run.Id)).Save.State;
            Check.That(provider.Calls==initial+2 && again.Paragraphs.SequenceEqual(first.Paragraphs) &&
                saved.Studies.Count==2 && saved.Minute==opened.Minute && saved.Facts.SequenceEqual(opened.Facts) &&
                saved.PersonalItems.SequenceEqual(opened.PersonalItems) && saved.CharacterMemories.SequenceEqual(opened.CharacterMemories),
                "the cache survives serialization and cannot create inventory, facts or a clock change");
            var fork=await reader.ForkAsync(run.Id,0);
            Check.That((await store.GetAsync(owner,fork.Id)).Save.State.Studies.Count==0,
                "an earlier fork cannot inherit a later interpretation");
            var other=await reader.CustomAsync(run.Id,again.Revision,"Follow Chen");
            Check.That(!JsonSerializer.Serialize(other.KnownFacts).Contains(Inference,StringComparison.Ordinal),
                "another viewpoint does not inherit the original interpretation");
            await reader.CustomAsync(run.Id,other.Revision,Request);
            Check.That(calls==4,"an identical excerpt under a different observer needs a fresh review");

            var initialPreview=PreviewNavigation.Open(book,book.StartReading(null));
            var excerpt=await PreviewNavigation.AdvanceAsync(book,initialPreview,null,Request,()=>null);
            Check.That(excerpt.State.Studies.Single().Interpretation==null &&
                excerpt.Moments[^1].Text.Contains("I watch the silent station",StringComparison.Ordinal),
                "offline study cites the passage without inventing an explanation");
            var live=await PreviewNavigation.AdvanceAsync(book,excerpt,null,Request,()=>writer);
            Check.That(live.State.Studies.Last().Interpretation==Inference && calls==6,
                "a later explicit review can enrich the plain excerpt");
            var restored=JsonSerializer.Deserialize<SavedRun>(JsonSerializer.Serialize(live))!;
            var cached=await PreviewNavigation.AdvanceAsync(book,restored,null,Request,()=>null);
            Check.That(cached.Moments[^1].Text==live.Moments[^1].Text && calls==6,
                "Studio reuses a saved finding offline");
            approve=false;
            var changed=restored with { State=restored.State with { Environment=new("Fog","Fog covers the glass.",
                "Fog gathers.",null,null,restored.State.Revision) { Kind="fog" } } };
            var rejected=await PreviewNavigation.AdvanceAsync(book,changed,null,Request,()=>writer);
            Check.That(calls==8 && rejected.State.Studies.Last().Interpretation==null &&
                !rejected.Moments[^1].Text.Contains(Inference,StringComparison.Ordinal),
                "a changed environment invalidates the cache and an unapproved inference falls back to the excerpt");
            Console.WriteLine("Passed on-demand study, visible evidence, cache scope, controlled review and earlier forks.");
        }
        finally { root.Delete(true); }
    }
}
