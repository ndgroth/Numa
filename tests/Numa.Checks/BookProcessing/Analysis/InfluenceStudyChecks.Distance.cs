using System.Text.Json;
using Numa.BookStudio;
using Numa.Web.Services;

namespace Numa.Checks;

internal static partial class InfluenceStudyChecks
{
    internal static async Task DistanceAsync()
    {
        const string earlier = "Niko once trusted Mara to choose the glass ferry.";
        const string bystander = "Tavi passed Niko while walking to school.";
        const string unrelated = "Tavi bought new paint for the glass ferry.";
        const string firstLink = "Niko collected a copy of the passenger register.";
        const string laterLink = "Niko found an extra row in the blue ledger.";
        const string withheld = "Niko waited for the baker to open the shop.";
        static Line Event(string person,string text) => new(person,text,"","","");
        static IEnumerable<Line> Noise(int start,int count) => Enumerable.Range(start,count).Select(i =>
            Event("Niko",$"Niko helped Mara unload crate {i} from the glass ferry."));
        Line[] lines =
        [
            Event("Mara","Mara handed Niko a glass ferry ticket."),Event("Niko",earlier),
            Lines[0],Lines[1],Event("Tavi",bystander),Event("Tavi",unrelated),
            ..Noise(1,29),Lines[2],Event("Niko",firstLink),Event("Niko",withheld),..Noise(30,60),
            Event("Niko",laterLink),Lines[3],Lines[4],Lines[5],..Noise(91,20),Lines[6],Lines[7]
        ];
        var (source,draft) = Crossing(lines);
        var reading = draft.Literary!;
        var observations = reading.Observations.Select(o => o.Evidence.Quote switch
        {
            firstLink or laterLink or withheld or unrelated => o with { People=[o.Observer!] },
            _ when o.Chapter >= 99 || o.Evidence.Quote == Lines[2].Text => o with { Importance=1 },
            _ => o
        }).ToArray();
        LiteraryObservation At(string text) => observations.Single(o => o.Evidence.Quote == text);
        DevelopmentReview Link(string? id,string decision,string from,string to) =>
            new(id,decision,Private,At(from).Evidence,At(to).Evidence,"consequence",Private);
        // The intermediate and final documents share no vocabulary with
        // the opening. The review records deliberately arrive out of order.
        var input = draft with { Literary = reading with
        {
            Observations=observations,
            Reviews=[
                Link("ledger","arc",firstLink,laterLink),Link("register","accept",Attempt,firstLink),
                Link("message","arc",Attempt,Lines[1].Text),Link(null,"withhold",firstLink,withheld)]
        } };
        var folder = Directory.CreateTempSubdirectory("numa-distant-influence-");
        try
        {
            var editor = new DistantEditor();
            var result = await CharacterStudies.EnrichAsync(input,source,editor,folder.FullName,null,default);
            var chapters = editor.Chapters;
            bool Selected(string text) => chapters.Contains(At(text).Chapter);
            Check.That(chapters.Length == 16 && chapters.SequenceEqual(chapters.Distinct().Order()) &&
                chapters.All(n => n > At(Attempt).Chapter) && chapters.Any(n => n is > 50 and < 85),
                "a crowded history sends at most sixteen unique later passages in chronology across the book");
            Check.That(Selected(firstLink) && Selected(laterLink) && !Selected(withheld) &&
                !Selected(earlier) && !Selected(unrelated) && !Selected(bystander),
                "reviewed links can cross vocabulary changes without following rejected links or unrelated mentions");
            var episode = result.Literary!.Influence!.Episodes.Single();
            Check.That(episode.Steps.Select(s => s.Value).SequenceEqual(
                    new[] { "heard","accepted","gained","doubted","fell","suspects","deflects" }) &&
                CharacterStudies.Problems(result,source).Count == 0,
                "a distant beneficiary, trust reversal, discovery and deflection remain available for independent review");
            var resumed = await CharacterStudies.EnrichAsync(input,source,StudioModelCalls.CacheOnly,folder.FullName,null,default);
            Check.That(resumed.Literary!.Influence!.Episodes.Single().Steps.SequenceEqual(episode.Steps),
                "the same distant evidence reopens offline");
            Console.WriteLine("Passed distant influence across 124 sections, reviewed connections and bounded selection.");
        }
        finally { folder.Delete(true); }
    }

    private sealed class DistantEditor : IStoryProvider
    {
        private readonly Editor primary = new(Review.Complete);
        public bool Enabled => true;
        internal int[] Chapters { get; private set; } = [];

        public Task<JsonElement?> AskAsync(StoryTask task,string prompt,object input,int maxTokens,
            CancellationToken token=default)
        {
            static Task<JsonElement?> Reply(object value) =>
                Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(value,JsonSerializerOptions.Web));
            if (prompt.Contains("NUMA_INFLUENCE_CONSEQUENCE")) return Reply(new { rows=Array.Empty<object>() });
            if (!prompt.Contains("NUMA_INFLUENCE_STUDY")) return primary.AskAsync(task,prompt,input,maxTokens,token);
            var data = JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
            Check.That(!data.ToString().Contains(Private),"review decisions stay out of social evidence requests");
            var passages = data.GetProperty("passages").EnumerateArray().ToArray();
            Chapters = passages.Select(p => p.GetProperty("chapter").GetInt32()).ToArray();
            var steps = from passage in passages
                        join line in Lines.Skip(1) on passage.GetProperty("quote").GetString() equals line.Text
                        select new { source=passage.GetProperty("source").GetInt32(),line.Kind,line.Value,line.Cue };
            return Reply(new { intendedBelief=Goal,steps });
        }
    }
}
