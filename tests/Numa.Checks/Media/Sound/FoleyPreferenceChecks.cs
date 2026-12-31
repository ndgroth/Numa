using Numa.Intelligence;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class FoleyPreferenceChecks
{
    internal static void Run()
    {
        SoundClip Clip(char id,string tags,bool loop=false) =>
            new(new(id,64),"Room recording",loop ? 15:2,loop,"fixture",true,DateTime.UnixEpoch){Keywords=tags};
        var a=Clip('a',"paper, dry, pageturn");
        var b=Clip('b',"paper, soft, pageturn");
        var need=new FoleyNeed("private-place","paper:120","paper","dry paper pageturn",2,false,Material:"paper");
        var observations=new ReadingPredictions();
        var select=new FoleyPreferences(observations);
        var prior=new Dictionary<string,int>();
        var clips=new[]{a,b};
        Check.That(select.Choose("edition",need,clips,prior,null)==a && observations.Drain().Count==0,
            "library selection alone is not approval");
        prior[a.Id]=2;
        Check.That(select.Choose("edition",need,clips,prior,null)==b,"repeated take loses to a compatible one");
        select.Choose("edition",need,clips,prior,b.Id);
        select.Choose("edition",need,clips,prior,b.Id);
        select.Choose("edition",need,clips,prior,a.Id);
        var log=observations.Drain();
        var samples=log.Select(x=>PredictionFiles.DecodeBatch(x)).ToArray();
        Check.That(samples.Length==2 && samples.All(x=>PredictionSchema.Valid(x) &&
            x.Rows.All(r=>r.Task==PredictionTask.FoleyPreference)) && samples[0].Rows[1].Label==1 &&
            samples[1].Rows[0].Label==1 && !System.Text.Encoding.UTF8.GetString(log[0]).Contains("private-place"),
            "numeric feedback is deduplicated and a correction supplies a new label");
        var file=new PredictionModel(PredictionTask.FoleyPreference,[-8,0,0,0,0,0,0,0,0,0],8,60,.01,.3);
        var learned=new FoleyPreferences(new ReadingPredictions(new PredictionEngine([file])));
        Check.That(learned.Choose("edition",need,clips,new Dictionary<string,int>(),null)==b,
            "a qualified recording preference can rerank the compatible shortlist");

        var lib=new ListeningLibrary([Clip('c',"source:hull",true),Clip('d',"public-bed:ship",true),
            Clip('e',"public-bed:ship, public-bed:outdoor",true), Clip('f',"public-bed:ship")],select);
        Check.That(lib.LoopSetting(new('c',64))==null && lib.LoopSetting(new('d',64))=="ship" &&
            lib.LoopSetting(new('e',64))==null && lib.LoopSetting(new('f',64))==null,
            "only explicitly reviewed, unambiguous ambient loops can cross viewpoints");
        Console.WriteLine("Passed compatible sound preferences, repeated takes, corrections, feedback privacy and reviewed loops.");
    }
}
