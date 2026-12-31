using System.Text.Json;
using System.Text.Json.Nodes;
using Numa.Core;
using Numa.Intelligence;

namespace Numa.Checks;

internal static class PersonalModelChecks
{
    private const int Minimum=ReaderPattern.MinimumDecisions;
    private const PredictionTask Choice=PredictionTask.Choice;
    private static PredictionBatch Menu(bool first)=>new([
        new(Choice,[0,.5f,0,.5f,0,0,0,1,0,0],first?1:0,.5),
        new(Choice,[1,.5f,0,.5f,0,0,0,0,0,1],first?0:1,.5)]);
    private static PersonalModel Train(bool first,int count)=>
        PersonalModel.Empty.Learn(Enumerable.Repeat(Menu(first),count).ToArray());

    internal static void Run()
    {
        Hierarchy();
        Isolation();
        Persistence();
        Console.WriteLine("Passed personal prediction thresholds, cross-reading evidence, isolation and reload.");
    }

    private static void Hierarchy()
    {
        var empty=PersonalModel.Empty;
        var menu=Menu(true);
        PredictionAnswer Ask(PersonalModel reader,PersonalModel reading,int index=0)=>
            PredictionEngine.Disabled.WithPersonal(reader,reading,null).Ask(Choice,menu.Rows[index].Features,.5);
        var early=Train(true,Minimum-1);
        var ready=early.Learn([menu]);
        Check.That(Ask(empty,early) is {Learned:false,Score:.5} && !Ask(early,empty).Learned &&
            Ask(empty,ready) is {Learned:true,Score:>.5} && Ask(empty,ready,1).Score<.5,
            "Training counted alternatives as separate decisions or modified an earlier snapshot.");
        var half=Train(true,Minimum/2);
        var merged=PersonalModel.Merge([half,Train(true,Minimum-Minimum/2)]);
        Check.That(merged.Encode().SequenceEqual(ready.Encode()) && Ask(merged,empty).Score>.5 &&
            !Ask(half,empty).Learned,"Separate readings failed to pool the same evidence.");
        var established=Train(true,Minimum*16);
        var other=Train(false,Minimum);
        double general=Ask(established,empty).Score;
        double recent=Ask(established,other).Score;
        double sustained=Ask(established,Train(false,Minimum*16)).Score;
        Check.That(general>Ask(merged,empty).Score && general<.75 && recent<general &&
            sustained<recent && sustained is >0 and <.5 && Ask(other,empty).Score<.5,
            "A reader preference did not grow, or sustained contrary choices failed to outweigh it.");
        var global=new PredictionEngine([new(Choice,new float[10],.25f,40,.01,.25)]);
        var privateEngine=global.WithPersonal(established,ready,null);
        Check.That(privateEngine.Ask(Choice,menu.Rows[0].Features,.5).Score>.25 &&
            global.Ask(Choice,menu.Rows[0].Features,.5).Score==.25 &&
            privateEngine.Ask(Choice,[float.NaN],.4) is {Learned:false,Score:.4},
            "The personal model changed the shared forecast or scored invalid features.");
    }

    private static void Isolation()
    {
        var global=new List<PredictionBatch>();
        var first=new List<PredictionBatch>();
        var second=new List<PredictionBatch>();
        var shared=new PredictionEngine([],global.Add);
        var a=shared.WithPersonal(PersonalModel.Empty,Train(true,Minimum),first.Add);
        var b=a.WithPersonal(Train(false,Minimum),PersonalModel.Empty,second.Add);
        var menu=Menu(true);
        a.ObserveBatch(menu.Rows);
        b.ObserveBatch(Menu(false).Rows);
        a.Observe(PredictionTask.RequestDuration,new float[8],.4,.1);
        a.Observe(PredictionTask.ModelQuality,new float[10],1,0);
        b.ObserveBatch([menu.Rows[0]]);
        Check.That(global.Count==4 && first.Count==1 && second.Count==1 &&
            first[0].Rows[0].Label==1 && second[0].Rows[0].Label==0 &&
            a.Ask(Choice,menu.Rows[0].Features,.5).Score>.5 && b.Ask(Choice,menu.Rows[0].Features,.5).Score<.5 &&
            !shared.Ask(Choice,menu.Rows[0].Features,.5).Learned,
            "A scope leaked a private observation, duplicated a global sample or overrode a shared gate.");
        first[0].Rows[0].Features[0]=1;
        Check.That(global[0].Rows[0].Features[0]==0 && global[0].Rows[0].Baseline==.5,
            "A private observation shares mutable data with the global training stream.");
    }

    private static void Persistence()
    {
        PredictionTask[] general=[Choice,PredictionTask.ContextChoice,PredictionTask.DraftReuse,
            PredictionTask.Pacing,PredictionTask.ThreadInterest];
        PredictionTask[] specific=[PredictionTask.EmotionalResponse,PredictionTask.CharacterMotivation,
            PredictionTask.RelationshipChange,PredictionTask.ThreadImportance];
        static PredictionBatch Batch(PredictionTask task)
        {
            int width=PredictionSchema.Dimensions(task);
            var winner=new PredictionSample(task,Enumerable.Repeat(.7f,width).ToArray(),1,.5);
            return PredictionSchema.Ranking(task) ? new([winner,new(task,new float[width],0,.5)]) : new([winner]);
        }
        var all=general.Concat(specific).Append(PredictionTask.ModelQuality).ToArray();
        var trained=PersonalModel.Empty.Learn(all.SelectMany(t=>Enumerable.Repeat(Batch(t),Minimum)).ToArray());
        var bytes=trained.Encode();
        var restored=PersonalModel.Decode(bytes);
        var reader=PersonalModel.Merge([restored]);
        Check.That(bytes.Length<=PersonalModel.MaxBytes && bytes.SequenceEqual(restored.Encode()) &&
            general.All(reader.Ready) && specific.All(t=>restored.Ready(t) && !reader.Ready(t)) &&
            !restored.Ready(PredictionTask.ModelQuality) && PersonalModel.Decode(null)==PersonalModel.Empty,
            "A private reload lost eligible models or transferred story-specific or executor data.");
        void Reject(byte[] payload)=>Check.Throws<InvalidDataException>(()=>PersonalModel.Decode(payload),
            "An invalid personal prediction package was accepted.");
        Reject([]);
        Reject(new byte[PersonalModel.MaxBytes+1]);
        Reject(bytes[..^1]);
        var wrong=JsonNode.Parse(bytes)!;
        wrong["tasks"]![0]!["yes"]![0]=Minimum+1;
        Reject(JsonSerializer.SerializeToUtf8Bytes(wrong));
        var duplicate=JsonNode.Parse(bytes)!["tasks"]!.AsArray();
        duplicate.Add(duplicate[0]!.DeepClone());
        Reject(JsonSerializer.SerializeToUtf8Bytes(duplicate.Root));
        var extra=JsonNode.Parse(bytes)!;
        extra["owner"]="unexpected";
        Reject(JsonSerializer.SerializeToUtf8Bytes(extra));
    }
}
