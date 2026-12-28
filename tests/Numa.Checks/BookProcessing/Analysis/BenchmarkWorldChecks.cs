using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;
using System.Text.Json;

namespace Numa.Checks;

internal static class BenchmarkWorldChecks
{
    private const string Opening="Alda entered the observatory, where a brass quadrant hung on the north wall.";
    private const string Ending="Alda entered the courtyard at noon.";
    private const string ObjectName="brass quadrant";
    private const string Command="Examine "+ObjectName;

    internal static (ImportedBook Source,StudioDraft Draft,string Actor) Create() => Create([Opening,Ending]);

    private static (ImportedBook Source,StudioDraft Draft,string Actor) Create(string[] lines)
    {
        var chapters=lines.Select((line,i)=>new ImportedChapter(i+1,$"Day {i+1}",
            [new("day-"+(i+1),i+1,i+1,line)])).ToArray();
        var source=new ImportedBook("Instruments.md",ManuscriptCast.Hash(chapters),lines.Length,chapters,[]);
        var draft=FullBookCompiler.CreateDraft(source,new("The observatory","Writer","",["Alda"]));
        var host=draft.Cast.Single(c=>c.Name=="Alda");
        var windows=StudioSource.Windows(source).Count();
        var reading=new LiteraryReading(1,source.Sha256,windows,windows,lines.Sum(l=>l.Length),[])
            {EmptyWindows=windows};
        return (source,draft with { Literary=reading },host.Id);
    }

    private sealed class NoCalls : IStoryProvider
    {
        public bool Enabled=>true;
        public Task<JsonElement?> AskAsync(StoryTask task,string prompt,object input,int maxTokens,
            CancellationToken token=default)=>throw new InvalidOperationException("Source-only inspection requested a provider.");
    }

    internal static async Task<(ImportedBook Source,StudioDraft Draft,string Actor)> PrepareAsync(string folder)
    {
        var (source,draft,actor)=Create();
        var result=await BenchmarkWorld.RevisitAsync(draft,source,new NoCalls(),folder,null,default);
        Check.That(result.Scenes.Single(s=>s.Viewpoint==actor && s.Chapter==1).Details is
            [{ Name:ObjectName,Kind:"object",Basis:"source",Description:Opening,InitialSurface:null,
                PlacedItemId:null,Evidence:[{ Quote:Opening }] }],
            "the observation can be inspected without assuming ownership or mobility");
        return (source,result,actor);
    }

    private static async Task CheckExchangesAsync(string cache)
    {
        const string first="Nora asked Alda to check the green seal.";
        const string last="Nora told Alda that the parcel was empty.";
        var (source,_,_)=Create([first,"Alda walked into the yard.",last]);
        var draft=FullBookCompiler.CreateDraft(source,new("The parcel","Writer","",["Nora","Alda"]));
        int count=StudioSource.Windows(source).Count();
        draft=draft with {Literary=new(1,source.Sha256,count,count,
            source.Chapters.Sum(c=>c.Paragraphs[0].Text.Length),[])};
        var roles=draft.Scenes.Select(s=>s.Viewpoint).Distinct().ToArray();
        var revised=await BenchmarkReview.PrepareAsync(draft,source,roles,null,new NoCalls(),cache,null,default);
        var actor=draft.Cast.Single(c=>c.Name=="Alda").Id;
        var scene=revised.Scenes.Single(s=>s.Viewpoint==actor && s.Chapter==1);

        Check.That(revised.BenchmarkReview is {ExchangeAdditions:1} && scene.Choices.Last() is
            {ChoiceEvidence.Quote:first,CallbackTarget.Evidence.Quote:last} &&
            !scene.Choices.Last().Outcome.Contains("empty") && BenchmarkReview.Valid(revised,source),
            "A listener can earn a comparison across two direct exchanges without hearing future words early. "+
            string.Join(" / ",revised.Scenes.Where(s=>s.Viewpoint==actor).Select(s=>s.Passage+" "+s.Choices.Count)));
        var names=ManuscriptCast.UniqueNames(draft.Cast);
        var identity=new ParticipationImport(draft,source);
        var uncertain=scene with {SourceContext="He imagined that "+first};
        Check.That(ExchangeReview.Read(uncertain,names,identity)==null,"A reported exchange cannot supply an actor's own comparison.");
    }

    internal static async Task RunAsync()
    {
        var temp=Directory.CreateTempSubdirectory("numa-world-completeness-");
        try
        {
            var (source,draft,actor)=Create();
            Task<StudioDraft> Revisit(StudioDraft input,ImportedBook? manuscript=null,CancellationToken token=default)=>
                BenchmarkWorld.RevisitAsync(input,manuscript??source,new NoCalls(),temp.FullName,null,token);
            var restored=await Revisit(draft);
            var prior=draft.Scenes.Single(s=>s.Viewpoint==actor && s.Chapter==1);
            Check.That(prior.Details.Count==0 && ReferenceEquals(await Revisit(restored),restored) &&
                !temp.EnumerateFileSystemInfos().Any() && restored.Scenes.Zip(draft.Scenes).All(p=>
                    p.First.Passage==p.Second.Passage && p.First.Choices.SequenceEqual(p.Second.Choices) &&
                    p.First.Possessions.SequenceEqual(p.Second.Possessions) &&
                    (p.First.Viewpoint==actor && p.First.Chapter==1 || p.First==p.Second)),
                "source-only repair does not mutate an earlier draft, a control or the original narration");

            var basePackage=EditionCompiler.Rehearse(draft,source,[actor]);
            var package=EditionCompiler.Rehearse(restored,source,[actor]);
            var start=package.StartReading($"as-{actor}");
            var earlier=basePackage.StartReading($"as-{actor}");
            var original=StoryEngine.Available(basePackage.Book,earlier);
            var menu=StoryEngine.Available(package.Book,start);
            var inspect=menu.Single(m=>m.Label==Command);
            Check.That(original.All(action=>menu.Any(m=>m.Id==action.Id && m.Label==action.Label)) &&
                StoryEngine.ResolveCustom(package.Book,start,"inspect "+ObjectName)==inspect.Id &&
                menu.Count==original.Count+1 && package.Book.FindScene(start.SceneId) is
                    { InitialPlacements.Count:0,IncidentalItems.Count:0,Possessions.Count:0 },
                "ordinary commands and typed inspection use the same local gate without adding a prop");
            var inspected=EditionPlaytest.Restore(StoryEngine.Apply(package.Book,start,inspect.Id));
            var onward=StoryEngine.Available(package.Book,inspected).Single(ReadingControls.Continue);
            var later=StoryEngine.Apply(package.Book,inspected,onward.Id);
            Check.That(inspected.Turns[^1].Passage==Opening && inspected.SceneId==start.SceneId &&
                later.SceneId!=start.SceneId && !StoryEngine.Available(package.Book,later).Any(m=>m.Id==inspect.Id),
                "the observation survives reload, leaves the original continuation and does not travel as an action");
            static async Task<int> World(StoryPackage edition)=>(await EditionBenchmark.MeasureAsync(edition))
                .Measures.Single(m=>m.Area=="World completeness").Passed;
            Check.That(await World(package)==1+await World(basePackage),"a reachable inspection closes one measured gap");

            StudioDraft Replace(AdaptedScene edited) => draft with
                { Scenes=draft.Scenes.Select(s=>s==prior?edited:s).ToList() };
            var authored=prior with { Choices=[prior.Choices[0] with {Label="Return to the garden"}] };
            var conflict=prior with { RoleEnriched=true, Choices=[prior.Choices[0] with {Label=Command}] };
            var veto=prior with { WorldPrepared=true,WorldPreparationNote="Retain the original scene." };
            foreach (var excluded in new[]{Replace(authored),Replace(conflict),Replace(veto),
                Replace(prior with {World=new()}),Replace(prior with {ReviewFindings=["Check the attribution"]}),
                Replace(prior with {Passage="Alda entered the observatory."}),draft with {IncludesCompleteSource=false},
                draft with {Setting=draft.Setting with {ExcludedTerms=["quadrant"]}},
                draft with {PhysicalItems=[new(ObjectName)]}})
                Check.That(ReferenceEquals(await Revisit(excluded),excluded),
                    "authored wording, direct commands, review vetoes, existing protections and physical identities prevail");
            var changed=source with {Chapters=source.Chapters.Select(c=>c.Number==1 ?
                c with {Paragraphs=[c.Paragraphs.Single() with { Text="Alda entered the observatory." }]}:c).ToArray()};
            Check.That(ReferenceEquals(await Revisit(draft,changed),draft),"a stale citation cannot restore a detail");
            foreach (var line in new[]{
                "Alda entered the observatory, where a brass quadrant hung on the north wall until yesterday.",
                "Alda entered the observatory, where her brass quadrant hung on the north wall.",
                "Alda entered the observatory, where a brass quadrant hung on the north wall, hidden from her.",
                "Alda entered the observatory, where a brass quadrant hung on the north wall if the owner allowed it." })
            {
                var (text,fresh,_)=Create([line,Ending]);
                Check.That(ReferenceEquals(await Revisit(fresh,text),fresh),
                    "hypothetical, past, restricted and possessive statements are not plain observations");
            }
            var (many,dispersed,role)=Create([
                "Alda entered the observatory, where a brass quadrant hung on the north wall.",
                "Alda entered the kitchen, and a silver spoon lay on the table.",
                "Alda entered the pantry, where a green cup rested on the shelf.",
                "Alda entered the hall, where a copper bell hung on the wall.",Ending]);
            var revision=await BenchmarkReview.PrepareAsync(dispersed,many,[role],null,new NoCalls(),
                temp.FullName,null,default);
            Check.That(revision.BenchmarkReview is {WorldAdditions:4,Rounds:[{Kept:3},{Kept:1}]} &&
                BenchmarkReview.Valid(revision,many),"An independently rehearsed second pass can retain the final supported inspection. "+
                    JsonSerializer.Serialize(revision.BenchmarkReview?.Rounds)+" "+string.Join(" / ",revision.Scenes.Where(s=>s.Viewpoint==role).Select(s=>s.Location+" "+s.Details.Count)));
            await CheckExchangesAsync(temp.FullName);
            await Check.ThrowsAsync<OperationCanceledException>(()=>Revisit(draft,token:new(true)),
                "cancellation precedes any repair");
            Console.WriteLine("Passed grounded world repair, measured inspection, preserved controls, stale evidence and reload.");
        }
        finally { temp.Delete(true); }
    }
}
