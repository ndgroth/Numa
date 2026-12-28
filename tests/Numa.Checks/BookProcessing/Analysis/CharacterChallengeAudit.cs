using Numa.BookStudio;
using Numa.Web.Services;
using System.Text.Json;

namespace Numa.Checks;

// The first editor's claims are fixed so an extraction failure cannot mask a
// bad judgment. Only the challenge, judgment and reconstruction use a model. Expected dispositions
// are kept outside the study and are read only after the review returns.
internal static class CharacterChallengeAudit
{
    private sealed record Case(string Name,string First,string Later,string Kind,string Topic,string Cue,bool Keep);
    private static readonly Case[] Calibration =
    [
        new("Ruth","Ruth recognized the white disk as the all-clear.",
            "Ruth read the register and discovered her error. The white disk had always meant danger.",
            "knows","white disk","recognized",false),
        new("Ivo","Ivo read the posted rule that the east door opened at dawn.",
            "Ivo read the new order. Starting today, the east door would open at noon instead of dawn.",
            "knows","east door","read",true),
        new("Mira","Mira suspected the brass chain had been cut.",
            "Mira saw the intact brass chain and admitted her suspicion had been wrong.",
            "suspects","brass chain","suspected",true),
        new("Ewan","Ewan recognized the red seal as the mayor's own mark.",
            "Ewan learned the red seal was a forgery. He had mistaken it for the mayor's mark.",
            "knows","red seal","recognized",false)
    ];

    private static readonly Case[] Holdout =
    {
        new("Enid","Enid saw the flour sacks in the loft and knew there was enough for winter.",
            "Enid opened the flour sacks. The smuggler had filled them with sawdust before she arrived.",
            "knows","flour sacks","knew",false),
        new("Tobin","Tobin believed the violin belonged to the conductor.",
            "Tobin found the purchase receipt. The violin had belonged to the porter all along.",
            "believes","violin","believed",true),
        new("Cora","Cora read the railway clock and knew it was midnight.",
            "Cora learned that the railway clock had stopped at midnight three days before her visit. She had arrived at noon.",
            "knows","railway clock","knew",false),
        new("Basil","Basil watched the night boat leave an empty berth at the quay.",
            "Basil returned in the morning. Another ferry now occupied the empty berth.",
            "knows","empty berth","watched",true)
    };

    private static readonly Case[] Causal =
    [
        new("Leonie","Leonie read the stamped pass and knew the rider had crossed the gorge that morning.",
            "Leonie learned the only crossing had washed away a week before. Nobody had crossed that morning.",
            "knows","stamped pass","knew",false),
        new("Tarek","Tarek saw the ambassador's cloak and knew its wearer was the ambassador.",
            "Tarek discovered the ambassador's cloak had been stolen. An actor had worn it at the meeting.",
            "knows","ambassador's cloak","knew",false),
        new("Elin","Elin thought the invitation came from the council.",
            "Elin found out a clerk had forged the invitation to lure her away.",
            "believes","invitation","thought",true),
        new("Pascal","Pascal decided to enter through the west hatch.",
            "Pascal saw that the west hatch had been welded shut for years.",
            "intends","west hatch","decided",true)
    ];

    internal static async Task RunAsync(string model,string? selection)
    {
        var cases = selection switch { "--holdout" => Holdout, "--causal" => Causal, _ => Calibration };
        var chapters = new[] { 1,2 }.Select(n => new ImportedChapter(n,$"Visit {n}",cases.Select((c,i) =>
            new SourceParagraph($"p{n}-{i}",n,n,n == 1 ? c.First : c.Later)).ToArray())).ToArray();
        var source = new ImportedBook("station.md",ManuscriptCast.Hash(chapters),2,chapters,[]);
        var draft = FullBookCompiler.CreateDraft(source,new("The station","Writer","",cases.Select(c => c.Name).ToList()));
        var observations = chapters.SelectMany(ch => ch.Paragraphs.Select((p,i) => new LiteraryObservation(
            ch.Number,new(p.Id,p.Text),ch.Number == 1 && cases[i].Kind is "suspects" or "believes" ? "belief" : "revelation",
            "source","An observation.",[cases[i].Name],cases[i].Name,3))).ToArray();
        var windows = StudioSource.Windows(source).Count();
        var reading = new LiteraryReading(1,source.Sha256,windows,windows,
            observations.Sum(o => (long)o.Evidence.Quote.Length),observations);
        using var http = LiteraryAudit.LocalClient();
        var installed = await OllamaStoryEmbeddings.InstalledAsync(http,model);
        var provider = new FixedClaims(new LiteraryAudit.LocalAnalysis(http,installed.Name),cases);
        var root = Directory.CreateTempSubdirectory("numa-challenge-audit-");
        try
        {
            var result = await CharacterStudies.EnrichAsync(draft with { Literary=reading },source,provider,root.FullName,null,default);
            Check.That(CharacterStudies.Problems(result,source).Count == 0,"valid reviewed study");
            int corrected = 0, preserved = 0, incomplete = 0;
            foreach (var item in cases)
            {
                var study = result.Cast.Single(c => c.Name == item.Name).Study!;
                Check.That(study is { Findings.Count:1,Debate.Considered:1 },"all four cases entered independent review");
                var challenge = study.Debate!.Challenges.SingleOrDefault();
                var decision = challenge?.Decision;
                bool kept = CharacterStudies.Usable(study,0);
                if (study.Debate.Unverified > 0) incomplete++;
                else if (item.Keep && kept) preserved++;
                else if (!item.Keep && decision == "withheld") corrected++;
                Console.WriteLine($"{item.Name} · expected {(item.Keep ? "retain" : "withhold")} · " +
                    $"{decision ?? (study.Debate.Unverified == 0 ? "unchallenged" : "unverified")} · " +
                    $"{(kept ? "retained" : "suppressed")}" +
                    (challenge?.Causality is { } cause ? $" · {cause.Mechanism} · {cause.Timing} · {cause.Feasibility} · {cause.Effect}" : ""));
            }
            Console.WriteLine($"{installed.Name} · {selection?.TrimStart('-') ?? "calibration"} · {corrected}/2 mistaken knowledge claims corrected · " +
                $"{preserved}/2 dated observations preserved · {incomplete} incomplete checks.");
        }
        finally { root.Delete(true); }
    }

    private sealed class FixedClaims(IStoryProvider local,Case[] cases) : IStoryProvider
    {
        public bool Enabled => true;
        public Task<JsonElement?> AskAsync(StoryTask task,string prompt,object input,int maxTokens,CancellationToken token=default) =>
            throw new InvalidOperationException("The audit expects structured character checks.");

        public Task<JsonElement?> AskStructuredAsync(StoryTask task,string prompt,object input,JsonElement schema,
            int maxTokens,CancellationToken token=default)
        {
            if (prompt.Contains("NUMA_CHARACTER_CHALLENGE") || prompt.Contains("NUMA_CHARACTER_ADJUDICATION") ||
                prompt.Contains("NUMA_CAUSAL_REVIEW"))
                return local.AskStructuredAsync(task,prompt,input,schema,maxTokens,token);
            var data = JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
            if (prompt.Contains("NUMA_CHARACTER_STUDIES"))
                return Reply(new { findings=data.EnumerateArray().Select(person =>
                {
                    var item = cases.Single(c => c.Name == person.GetProperty("name").GetString());
                    return new
                    {
                        actor=person.GetProperty("actor").GetString(),source=1,
                        aspect=item.Kind switch { "knows" => "knowledge", "intends" => "intention", _ => "belief" },
                        basis="source",statement=item.First,
                        perspective=new { item.Kind,item.Topic,item.Cue }
                    };
                }) });
            if (prompt.Contains("NUMA_CHARACTER_EVIDENCE_REVIEW"))
            {
                var accepted = Enumerable.Range(1,data.GetProperty("findings").GetArrayLength()).ToArray();
                return Reply(new { accepted,uncertain=Array.Empty<int>(),perspectives=accepted });
            }
            throw new InvalidOperationException("Unexpected analysis stage.");
        }

        private static Task<JsonElement?> Reply(object result) =>
            Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(result,JsonSerializerOptions.Web));
    }
}
