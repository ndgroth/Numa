using Numa.BookStudio;
using Numa.Web.Services;
using System.Text.Json;

namespace Numa.Checks;

internal static class EvidenceGapChecks
{
    private const string Journal = "Lina unlocked the postbox.";
    private const string Missed = "Snow covered the footprints by the river.";
    private const string Return = "Lina tied the envelope to the railing.";
    private const string Private = "PRIVATE inference about the postmaster.";
    private const string Question = "No one answered the door.";

    internal static async Task RunAsync()
    {
        var temp = Directory.CreateTempSubdirectory("numa-evidence-gap-");
        try
        {
            var source = new ImportedBook("Delivery.md","delivery",4,[
                new(1,"Morning",[new("opening",1,1,Journal)]),
                new(2,"Snowfall",[new("empty",2,2,Missed)]),
                new(3,"Return",[new("seen",3,3,Question),new("letter",3,3,Return)]),
                new(4,"A question",[new("private",4,4,"The postmaster did not attend.")])],[]);
            var original = Initial(source,[
                new(1,new("opening",Journal),"event","source",Journal,["Lina"],"Lina",2),
                new(3,new("seen",Question),"event","source",Question,[],null,1),
                new(4,new("private","The postmaster did not attend."),"event","proposal",Private,[],null,1)
            ]) with { EmptyWindows=1 };
            Task<LiteraryReading> Recover(IStoryProvider provider,string cache) =>
                EvidenceGaps.RevisitAsync(source,original,provider,cache,null,default);

            var actor = new Editor();
            var recovered = await Recover(actor,temp.FullName);
            Check.That(actor.Calls == 2 && recovered.EmptyWindows == 0 && recovered.RejectedObservations == 0 &&
                recovered.Observations is [_,{ Summary:Missed,Observer:null,People.Count:0,Basis:"source" },_,
                    { Summary:Return,Observer:null,People:["Lina"],Evidence.ParagraphId:"letter",Importance:2 },_] &&
                recovered.Observations[0] == original.Observations[0] &&
                recovered.Observations[^1] == original.Observations[^1] &&
                LiteraryAnalysis.Problems(recovered,source).Count == 0,
                "Reread only missing and weak source evidence and keep attribution separate from participation.");
            var restored = await Recover(StudioModelCalls.CacheOnly,temp.FullName);
            Check.That(JsonSerializer.Serialize(restored) == JsonSerializer.Serialize(recovered),
                "Both steps reopen offline without submitting another request.");

            foreach (var mode in new[] { "declined","actor","category","duplicate","invented","private","unavailable" })
            {
                var folder = temp.CreateSubdirectory(mode).FullName;
                var judge = new Editor(mode);
                var reading = await Recover(judge,folder);
                Check.That(reading.Observations.All(o => o.Evidence.ParagraphId != "letter") &&
                    (mode == "unavailable" ? reading.EmptyWindows == 1 : reading.EmptyWindows == 0) &&
                    reading.RejectedObservations == (mode == "declined" ? 0 : 1),
                    $"A {mode} reply cannot assign a participant or an unverified source passage.");
                var replay = await Recover(StudioModelCalls.CacheOnly,folder);
                Check.That(JsonSerializer.Serialize(reading) == JsonSerializer.Serialize(replay),
                    "An editorial rejection and an invalid reply survive checkpoint replay.");
            }
            await Check.ThrowsAsync<OperationCanceledException>(() => EvidenceGaps.RevisitAsync(source,original,
                actor,temp.FullName,null,new(true)),"Cancellation precedes provider work.");
            await Check.ThrowsAsync<InvalidDataException>(() => EvidenceGaps.RevisitAsync(
                source,original with { SourceHash="other" },actor,temp.FullName,null,default),
                "Stale readings cannot supply source names.");
            var reviewed = original with { Assessment=new ReadingAssessment(1,[],2,0,null) };
            Check.That(ReferenceEquals(reviewed,await EvidenceGaps.RevisitAsync(source,reviewed,actor,temp.FullName,null,default)) &&
                actor.Calls == 2,"An already reviewed manuscript cannot reintroduce a previously withheld interpretation.");
            await Limits(temp);
        }
        finally { temp.Delete(true); }
        Console.WriteLine("Passed bounded evidence rereading, independent source checks, attribution safety and resume.");
    }

    private static LiteraryReading Initial(ImportedBook source,LiteraryObservation[] notes)
    {
        int count = StudioSource.Windows(source).Count();
        return new(1,source.Sha256,count,count,source.Chapters.SelectMany(c => c.Paragraphs).Sum(p => (long)p.Text.Length),notes);
    }

    private static async Task Limits(DirectoryInfo temp)
    {
        var full = Enumerable.Range(1,13).Select(i => new SourceParagraph($"row-{i}",1,1,$"Card {i} was returned.")).ToArray();
        var source = new ImportedBook("Cards.md","cards",1,[new(1,"Cards",full)],[]);
        var reading = Initial(source,full.Take(12).Select(p => new LiteraryObservation(1,new(p.Id,p.Text),"event","source",
            p.Text,[],null,1)).ToArray());
        var editor = new Editor();
        Check.That(ReferenceEquals(reading,await EvidenceGaps.RevisitAsync(source,reading,editor,temp.FullName,null,default))
            && editor.Calls == 0,"A full source window cannot acquire another observation.");

        var chapters = Enumerable.Range(1,80).Select(i => new ImportedChapter(i,"Walk",
            [new($"day-{i}",i,i,$"The courier delivered parcel {i}.")])).ToArray();
        var longBook = source with { Sha256="walk",Chapters=chapters };
        editor = new Editor("many");
        var recovered = await EvidenceGaps.RevisitAsync(longBook,Initial(longBook,[]) with { EmptyWindows=80 },editor,
            temp.CreateSubdirectory("walk").FullName,null,default);
        Check.That(editor.Calls == 2 && recovered.EmptyWindows == 72 && recovered.Observations.Count == 8 &&
            recovered.Observations.First().Chapter == 1 && recovered.Observations.Last().Chapter == 80,
            "The bounded reread samples distant sections rather than stopping at the first gap.");
    }

    private sealed class Editor(string mode="normal") : IStoryProvider
    {
        public int Calls { get; private set; }
        public bool Enabled => true;
        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,
            CancellationToken cancellationToken=default)
        {
            Calls++;
            var data = JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
            var text = data.GetRawText();
            Check.That(!text.Contains(Private) && !text.Contains("postmaster") &&
                !text.Contains(Journal) && !text.Contains(Question),"Only uncited original excerpts enter this check.");
            object response;
            if (instruction.StartsWith("NUMA_EVIDENCE_GAPS",StringComparison.Ordinal))
            {
                var rows = data.GetProperty("entries").EnumerateArray().ToArray();
                var picks = rows.Select(e => new { entry=e.GetProperty("entry").GetInt32(),
                    quote=e.GetProperty("text").GetString()!,kind="event" }).ToList();
                if (mode == "invented") picks[1] = picks[1] with { quote="A newly invented account." };
                if (mode == "private") picks[1] = picks[1] with { quote=Question };
                response = new { picks };
            }
            else
            {
                Check.That(instruction.StartsWith("NUMA_EVIDENCE_CHECK",StringComparison.Ordinal) &&
                    !text.Contains("\"kind\"") && !text.Contains("\"person\""),
                    "The independent critic does not receive a proposed category or attributed actor.");
                if (mode == "unavailable") return Task.FromResult<JsonElement?>(null);
                var accepted = data.GetProperty("excerpts").EnumerateArray()
                    .Where(e => mode != "declined" || e.GetProperty("quote").GetString() != Return)
                    .Select(e => new { entry=e.GetProperty("entry").GetInt32(),
                        kind=mode == "category" && e.GetProperty("quote").GetString() == Return ? "routine" : "event",
                        person=e.GetProperty("quote").GetString() == Return ? mode == "actor" ? "Nell" : "Lina" : null }).ToList();
                if (mode == "duplicate") accepted.Add(accepted[1]);
                response = new { accepted };
            }
            return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(response,JsonSerializerOptions.Web));
        }
    }
}
