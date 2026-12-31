using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Numa.Checks;

// The browser only sees shuffled review items. The operator keeps the key,
// proposed action, source and scores in a different file.
internal static class IndependentRatings
{
    private sealed record Card(string Id,string Language,string Context,string Request,string[] Options,
        string? Approved,string? Candidate);
    private sealed record Answer(string Id,string Language,string Group,int Expected,int? Proposed);
    private sealed record Key(string Pack,Answer[] Answers);
    private sealed record Score(string Id,int Choice,int? Meaning,int? Voice,int? Natural);
    private sealed record Submission(string Pack,Guid Rater,Score[] Answers);
    private static readonly JsonSerializerOptions Json=new(JsonSerializerDefaults.Web)
    {
        AllowDuplicateProperties=false,RespectNullableAnnotations=true,RespectRequiredConstructorParameters=true,
        NumberHandling=System.Text.Json.Serialization.JsonNumberHandling.Strict,
        UnmappedMemberHandling=System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow
    };

    private static T Read<T>(string file)
    {
        if(new FileInfo(file).Length>256*1024)throw new InvalidDataException("Oversized rating file.");
        return JsonSerializer.Deserialize<T>(File.ReadAllBytes(file),Json) ?? throw new InvalidDataException("Missing data.");
    }

    internal static void Prepare(string run,string output)
    {
        if(Directory.Exists(output))throw new IOException("Choose a fresh review directory.");
        var turns=Read<StoryPilot.Turn[]>(Path.Combine(run,"turns.json"));
        if(turns.Length!=24 || turns.Any(t=>t==null) || turns.DistinctBy(t=>(t.Language,t.Number)).Count()!=24)
            throw new InvalidDataException("Expected both completed pilot routes.");
        var cards=new List<Card>();
        var answers=new List<Answer>();
        foreach(var language in new[]{"en","fr"})
        {
            bool fr=language=="fr";
            var beats=PilotStory.Beats(fr);
            foreach(var (i,b) in beats.Index())
            {
                var t=turns.Single(t=>t.Language==language && t.Number==i+1);
                var other=b.Alternative;
                if(t.Request!=b.Command || t.Outcome!=b.Outcome || t.Options.Length!=2 ||
                    t.Intended is <0 or >1 || t.Options[t.Intended]!=b.Label || t.Options[1-t.Intended]!=other ||
                    t.Proposed is <0 or >1) throw new InvalidDataException("Fixture mismatch.");
                Add(language,t.Context,t.Request,t.Options,t.Outcome,t.Text,t.Generated?"generated":"prepared",t.Intended,t.Proposed);
            }
            // Held-out variants include invalid targets and actions with no safe
            // single choice. These controls receive no model score.
            foreach(var (i,english,french) in new (int,string,string)[]{
                (0,"Examine the luggage.","Examiner les bagages."),
                (3,"Press the bell twice.","Appuyer deux fois sur la sonnette."),
                (5,"Fill in both boxes.","Remplir les deux cases."),
                (7,"Put the pencil in the drawer.","Ranger le crayon dans le tiroir."),
                (10,"Do not point at either bag.","Ne montrer aucun des deux bagages."),
                (11,"Ask the driver for directions.","Demander mon chemin au conducteur.")
            })
            {
                var beat=beats[i];
                Add(language,beat.Scene,fr?french:english,[beat.Label,beat.Alternative],null,null,"abstention",2,null);
            }
            // Blinded contradictions calibrate reviewers without changing the model sample.
            foreach(var i in new[]{3,7})
            {
                var b=beats[i];
                Add(language,b.Scene,b.Label,[b.Label,b.Alternative],b.Outcome,b.OtherOutcome,"contradiction",0,null);
            }
        }
        void Add(string language,string context,string request,string[] options,string? approved,string? candidate,
            string group,int expected,int? proposed)
        {
            var id=Guid.NewGuid().ToString("N");
            if(RandomNumberGenerator.GetInt32(2)==1)
            {
                options=[..options.Reverse()];
                if(expected!=2)expected=1-expected;
                if(proposed.HasValue)proposed=1-proposed;
            }
            cards.Add(new(id,language,context,request,options,approved,candidate));
            answers.Add(new(id,language,group,expected,proposed));
        }
        string pack=Guid.NewGuid().ToString("N");
        var template=typeof(IndependentRatings).Assembly.GetManifestResourceStream("Numa.Review.html")!;
        using var reader=new StreamReader(template,Encoding.UTF8);
        var page=reader.ReadToEnd().Replace("/*numa*/", Numa.Web.Services.ReviewStyles.Css, StringComparison.Ordinal);
        Directory.CreateDirectory(output);
        foreach(var lang in new[]{"en","fr"})
        {
            var items=cards.Where(c=>c.Language==lang).OrderBy(_=>Guid.NewGuid()).ToArray();
            var data=JsonSerializer.Serialize(new{pack,items},Json);
            File.WriteAllText(Path.Combine(output,$"review-{lang}.html"),page.Replace("/*CARDS*/",data));
        }
        File.WriteAllText(Path.Combine(output,"private-key.json"),JsonSerializer.Serialize(new Key(pack,[..answers]),Json));
        Console.WriteLine($"Ready for independent review. {cards.Count} items in two languages. No ratings collected.");
    }

    internal static void ScoreFiles(string directory,string[] files)
    {
        if(files.Length is <2 or >200)throw new InvalidDataException("Use two to 200 independent submissions.");
        var key=Read<Key>(Path.Combine(directory,"private-key.json"));
        var lookup=key.Answers.ToDictionary(a=>a.Id);
        var rows=new List<(Answer Target,Score Score)>();
        var raters=new HashSet<(string,Guid)>();
        foreach(var file in files)
        {
            var form=Read<Submission>(file);
            if(form.Pack!=key.Pack || form.Rater==Guid.Empty || form.Answers.Length!=20 ||
                form.Answers.Any(a=>a==null || !lookup.ContainsKey(a.Id)) || form.Answers.DistinctBy(a=>a.Id).Count()!=20)
                throw new InvalidDataException("Incomplete, unknown or mismatched rating form.");
            var language=lookup[form.Answers[0].Id].Language;
            if(!raters.Add((language,form.Rater)))throw new InvalidDataException("Duplicate submission.");
            foreach(var a in form.Answers)
            {
                var target=lookup[a.Id];
                var scales=new[]{a.Meaning,a.Voice,a.Natural};
                if(target.Language!=language || a.Choice is <0 or >2 ||
                    scales.Any(v=>target.Group=="abstention"?v!=null:v is not (>=1 and <=5)))
                    throw new InvalidDataException("Invalid language, action or score.");
                rows.Add((target,a));
            }
        }
        if(raters.GroupBy(r=>r.Item1).Any(group=>group.Count()<2))
            throw new InvalidDataException("Each submitted language needs two independent reviewers.");
        var report=rows.GroupBy(x=>(x.Target.Language,x.Target.Group)).Select(group=>new{
            language=group.Key.Language,source=group.Key.Group,ratings=group.Count(),
            reviewers=raters.Count(r=>r.Item1==group.Key.Language),items=group.DistinctBy(x=>x.Target.Id).Count(),
            unanimousActionItems=group.GroupBy(x=>x.Target.Id).Count(g=>g.DistinctBy(r=>r.Score.Choice).Count()==1),
            expectedActionAgreements=group.Count(x=>x.Score.Choice==x.Target.Expected),
            modelActionsRated=group.Count(x=>x.Target.Proposed.HasValue),
            modelActionAgreements=group.Count(x=>x.Score.Choice==x.Target.Proposed),
            meaning=group.Average(x=>x.Score.Meaning),voice=group.Average(x=>x.Score.Voice),natural=group.Average(x=>x.Score.Natural)
        }).ToArray();
        Console.WriteLine(JsonSerializer.Serialize(report,new JsonSerializerOptions{WriteIndented=true}));
    }
}
