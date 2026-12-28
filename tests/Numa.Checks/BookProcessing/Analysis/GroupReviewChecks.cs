using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;
using System.Text.Json;

namespace Numa.Checks;

internal static class GroupReviewChecks
{
    private const string Glass="Ros and Finn joined the Glass Guild.";
    private const string Metal="Ned and Oona joined the Metal Guild.";
    private const string Both="Rosa and Oona joined the Metal Guild.";
    private const string Opposed="The Glass Guild and Metal Guild competed for the last warehouse.";
    private const string Together="The Glass Guild and Metal Guild pooled their wagons to deliver medicine.";
    private const string Reading="The joint delivery may have eased the earlier rivalry over storage space.";
    private const string Private="A private editorial note about the guilds.";
    private const string Hidden="The later source passage has no place in this role.";

    private static (ImportedBook Source,StudioDraft Draft,string Actor) Create(bool conflict=false)
    {
        string[] lines=[$"Ellie watched the signing. {Glass}",$"Ellie went to the hall. {(conflict ? Both : Metal)}",
            $"Ellie watched from the steps. {Opposed}","Ellie saw Ros and Finn talking to Ned beside a gate.",
            "Ellie watched Ned and Oona carry the medicine.",$"Ellie waited beside the road. {Together}",
            "Ellie walked back to the docks."];
        var chapters=lines.Select((line,i)=>new ImportedChapter(i+1,$"Day {i+1}",
            [new("guild-"+(i+1),i+1,i+1,i==0 ? line+" "+Hidden : line)])).ToArray();
        var source=new ImportedBook("Guilds.md",ManuscriptCast.Hash(chapters),chapters.Length,chapters,[]);
        var draft=FullBookCompiler.CreateDraft(source,new("The two guilds","Writer","",["Ellie"]));
        var host=draft.Cast.Single(c=>c.Name=="Ellie");
        var cast=draft.Cast.Where(c=>c.Id==host.Id || c.Id==FullBookCompiler.BaselineId).ToList();
        var proof=lines.Select((text,i)=>new StudioEvidence("guild-"+(i+1),text)).ToArray();
        cast.Add(new("craft-r","Rosa",["Ros"],"A glassblower.",Private,Private,[proof[0]]));
        cast.Add(new("craft-f","Finn",[],"A polisher.",Private,Private,[proof[0]]));
        cast.Add(new("craft-n","Ned",[],"A smith.",Private,Private,[proof[4]]));
        cast.Add(new("craft-o","Oona",[],"A jeweller.",Private,Private,[proof[1]]));
        var scenes=draft.Scenes.Where(s=>s.Viewpoint==FullBookCompiler.BaselineId).ToList();
        foreach (var (i,text) in lines.Index())
            scenes.Add(new(10*(i+1),i+1,host.Id,chapters[i].Title,"Town",text,[],[],[proof[i]],[],
                [new("Continue as Ellie","The moment passes.","",null,null,"","")])
            { SourceContext=chapters[i].Paragraphs.Single().Text });
        var windows=StudioSource.Windows(source).Count();
        var literary=new LiteraryReading(1,source.Sha256,windows,windows,
            chapters.Sum(c=>(long)c.Paragraphs.Single().Text.Length),[]) { EmptyWindows=windows };
        return (source,draft with { Scenes=scenes,Cast=cast,Literary=literary },host.Id);
    }

    internal static async Task<(ImportedBook Source,StudioDraft Draft,string Actor)> PrepareAsync(string folder)
    {
        var (source,draft,actor)=Create();
        var provider=new Editor();
        var result=await GroupReview.PrepareAsync(draft,source,provider,folder,null,default);
        Check.That(provider is {Writes:1,Reviews:1} && result.Groups is { Version:1,Relation:"cooperate",
            First.Members:[{RoleId:"craft-r",Name:"Ros"},{RoleId:"craft-f"}],
            Second.Members:[{RoleId:"craft-n"},{RoleId:"craft-o"}],
            EarlierChapter:3,LaterChapter:6,Interpretation:Reading } && GroupReview.Valid(result,source),
            $"four distinct people have grounded assignments and a change of purpose ({provider.Writes} proposals, {provider.Reviews} reviews)");
        return (source,result,actor);
    }

    internal static async Task RunAsync()
    {
        var temp=Directory.CreateTempSubdirectory("numa-groups-");
        try
        {
            var (source,draft,actor)=await PrepareAsync(temp.FullName);
            var baseline=Create().Draft;
            var study=draft.Groups!;
            var saved=JsonSerializer.Deserialize<StudioDraft>(JsonSerializer.Serialize(draft,StudioModelCalls.Options),
                StudioModelCalls.Options)!;
            var cached=await GroupReview.PrepareAsync(baseline,source,StudioModelCalls.CacheOnly,temp.FullName,null,default);
            Check.That(cached.Groups?.Fingerprint==study.Fingerprint && GroupReview.Valid(saved,source) &&
                CastNetwork.Build(saved,source).ReviewedGroups?.Fingerprint==study.Fingerprint,
                "the study is reproducible offline and available to the private review after reload");
            var book=EditionCompiler.Rehearse(saved,source,[actor]).Book;
            Check.That(!JsonSerializer.Serialize(book).Contains(Reading),
                "the group interpretation is never published in the reading");
            var altered=study with {Interpretation="A different interpretation has replaced the original."};
            var stale=source with { Chapters=source.Chapters.Select(c=>c.Number==6 ? c with
                { Paragraphs=[c.Paragraphs.Single() with { Text="Ellie found the road empty." }] } : c).ToArray() };
            var ambiguous=saved with {Cast=saved.Cast.Select(c=>c.Name=="Ned" ? c with {Aliases=["Ros"]} : c).ToList()};
            var hidden=saved with {Scenes=saved.Scenes.Where(s=>s.Viewpoint!=actor || s.Chapter!=3).ToList()};
            Check.That(!GroupReview.Valid(saved with {Groups=altered},source) && !GroupReview.Valid(saved,stale) &&
                !GroupReview.Valid(ambiguous,source) && !GroupReview.Valid(hidden,source) &&
                CastNetwork.Build(hidden,source).ReviewedGroups==null,
                "edits, changed names and lost access to a citation invalidate a private interpretation");

            foreach (var mode in new[]{"conflict","decline","empty","wrong-cue","wrong-order","veto","one-side"})
            {
                var (text,fresh,_)=Create(mode=="conflict");
                var calls=new Editor(mode);
                var folder=Path.Combine(temp.FullName,mode);
                var kept=await GroupReview.PrepareAsync(fresh,text,calls,folder,null,default);
                var retry=await GroupReview.PrepareAsync(fresh,text,calls,folder,null,default);
                Check.That(kept.Groups==null && retry.Groups==null && calls.Writes==1 &&
                    calls.Reviews==(mode is "conflict" or "decline" or "empty" or "wrong-order" ? 0 : 1),
                    $"an unsupported study leaves the original reading in place without repeat calls ({mode})");
            }
            var idle=new Editor();
            var excerpt=baseline with { IncludesCompleteSource=false };
            await GroupReview.PrepareAsync(excerpt,source,idle,temp.FullName,null,default);
            Check.That(idle.Writes==0 && idle.Reviews==0,"selected scenes cannot author a whole-book group interpretation");
            Console.WriteLine("Passed private group memberships, rivalry, cooperation, evidence integrity, alias conflicts and offline fallback.");
        }
        finally { temp.Delete(true); }
    }

    private sealed class Editor(string mode="") : IStoryProvider
    {
        public bool Enabled=>true;
        public int Writes,Reviews;

        public Task<JsonElement?> AskAsync(StoryTask task,string prompt,object input,int maxTokens,CancellationToken token=default)
        {
            token.ThrowIfCancellationRequested();
            var json=JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
            var text=json.GetRawText();
            var excerpts=json.GetProperty("passages").EnumerateArray().ToArray();
            int Locate(string phrase)=>excerpts.Single(p=>p.GetProperty("text").GetString()!
                .Contains(phrase,StringComparison.Ordinal)).GetProperty("number").GetInt32();
            Check.That(maxTokens is >0 and <=1400 && excerpts.Length<=12 && !text.Contains("craft-") &&
                !text.Contains(Private) && !text.Contains(Hidden),
                "only a bounded set of public role excerpts and visible names enter the request");
            if (prompt.StartsWith("NUMA_GROUPS_REVIEW",StringComparison.Ordinal))
            {
                Reviews++;
                return Reply(new
                {
                    first="Glass Guild",second="Metal Guild",firstOne="joined the Glass Guild",
                    firstTwo="joined the Glass Guild",secondOne="joined the Metal Guild",
                    secondTwo=mode=="wrong-cue"?"inherited membership":"joined the Metal Guild",
                    earlier="competed for the last warehouse",later="pooled their wagons to deliver medicine",
                    relation="cooperate",assigned=mode!="one-side",distinct=true,jointAction=true,
                    progression=true,compatible=true,approved=mode!="veto"
                });
            }
            Check.That(prompt.StartsWith("NUMA_GROUPS",StringComparison.Ordinal),"unexpected request");
            Writes++;
            if (mode=="empty") return Task.FromResult<JsonElement?>(null);
            if (mode=="decline") return Reply(new {study=(object?)null});
            object Member(string name,string quote)=>new {name,source=Locate(quote),quote};
            var metal=mode=="conflict"?Both:Metal;
            return Reply(new { study=new
            {
                first=new {name="Glass Guild",one=Member("Ros",Glass),two=Member("Finn",Glass)},
                second=new {name="Metal Guild",one=Member(mode=="conflict"?"Rosa":"Ned",metal),two=Member("Oona",metal)},
                earlier=new { source=Locate(mode=="wrong-order"?Together:Opposed),quote=mode=="wrong-order"?Together:Opposed },
                later=new { source=Locate(mode=="wrong-order"?Opposed:Together),quote=mode=="wrong-order"?Opposed:Together },
                relation="cooperate",interpretation=Reading
            } });
        }

        private static Task<JsonElement?> Reply(object answer) =>
            Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(answer,JsonSerializerOptions.Web));
    }
}
