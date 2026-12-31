using System.Text.Json;
using Numa.Intelligence;

namespace Numa.Checks;

internal static class LiteraryQualityChecks
{
    internal static void Run()
    {
        static QualitySample Sample(int revision,string text,string source="",string? speaker=null,
            bool callback=false,bool consequence=true) => new(revision,text,source,speaker,callback,consequence);
        static IReadOnlyList<LiteraryFinding> Read(IEnumerable<QualitySample> samples,int dormant=0) =>
            LiteraryQuality.Evaluate(samples.ToArray(),dormant);
        static bool Reports(IReadOnlyList<LiteraryFinding> findings,string name,int count) =>
            findings.Any(f => f.Name == name && f.Occurrences == count && f.Guidance.Length > 0);

        var prose=Enumerable.Range(1,3).Select(i => Sample(i,
            $"At the far window {i}, Quince nodded. Little did she know. She felt afraid because the lock turned.",
            $"The lock turned in room {i}.")).ToArray();
        var findings=Read(prose);
        var spread=Enumerable.Range(1,10).Select(i=>new EditorialSample(i,"scene"+i,
            prose[i%3] with { Revision=i })).ToArray();
        var broad=LongFormEditor.Review(spread,10,"scene10");
        Check.That(Reports(broad,"Book · Repeated openings",10) &&
            Reports(broad,"Across chapters · Repeated openings",6) &&
            !JsonSerializer.Serialize(broad).Contains("Quince") &&
            LongFormEditor.Review(spread.Select(s=>s with {Passage=s.Passage with {Source=s.Passage.Text}})
                .ToArray(),10,"scene10").Count==0,
            "A broad review counts independent chapters, exempts authored repetitions and retains no wording.");
        Check.That(Reports(findings,"Repeated openings",3) && Reports(findings,"Repeated gestures",3) &&
            Reports(findings,"Explained emotion",3) && Reports(findings,"Forced suspense",3) &&
            !JsonSerializer.Serialize(findings).Contains("Quince") && Read(prose).SequenceEqual(findings),
            "The review missed repeated prose, exposed its source or changed across identical readings.");
        Check.That(Read(prose.Select(p => p with { Source=p.Text })).Count == 0 &&
            Read([prose[0],prose[0],prose[0]]).Count == 0,
            "An approved refrain or a replay was counted as an added pattern.");
        var french=Read([
            Sample(1,"Au port, elle haussa les épaules. Tout allait changer. Elle était triste parce que le quai était vide."),
            Sample(2,"Debout, il hausse les épaules. La tension était palpable. Il avait peur parce que la nuit tombait."),
            Sample(3,"L’inconnue a haussé les épaules devant la porte.")
        ]);
        Check.That(Reports(french,"Repeated gestures",3) && Reports(french,"Forced suspense",2) &&
            Reports(french,"Explained emotion",2),"French forms were not recognized across separate passages.");
        var phrases=Read(Enumerable.Range(1,3).Select(i => Sample(i,$"Page {i}. A distant train rattled across the bridge.")));
        Check.That(Reports(phrases,"Repeated phrasing",3),"An internal phrase was missed.");

        var voices=Read(Enumerable.Range(1,6).Select(i => Sample(i,"With all due respect, I disagree.",
            "I disagree.",i%2==0 ? "speaker-a" : "speaker-b")));
        Check.That(Reports(voices,"Similar voices",6) && Reports(voices,"Repeated dialogue",3) &&
            !JsonSerializer.Serialize(voices).Contains("speaker-"),"The reviewer mixed up dialogue and narrative voice.");
        const string longLine="The gate swung back and the cart rolled down the road to the river where two men stood in the rain.";
        const string shortLines="The gate swung back. The cart rolled down. It reached the river. Two men stood there. Rain fell on them.";
        var drift=Read(Enumerable.Range(1,3).Select(i => Sample(i,shortLines,longLine)));
        Check.That(Reports(drift,"Voice drift",3),"Consistent sentence rhythm changes passed without a signal.");
        var quiet=Enumerable.Range(1,8).Select(i => Sample(i,$"I pause at gate {i}.","I wait.",consequence:false)).ToArray();
        var waiting=Read(quiet,3);
        var callbacks=Read(quiet.Select(p => p with { Callback=p.Revision%2==0, HasConsequence=true }),3);
        Check.That(Reports(waiting,"Dormant threads",3) && Reports(waiting,"Repeated actions",8) &&
            Reports(callbacks,"Frequent callbacks",4) && !callbacks.Any(f=>f.Name is "Dormant threads" or "Repeated actions"),
            "The reviewer invented a dropped thread or overlooked a sequence of unchanged actions.");
        var plain=Enumerable.Range(4,24).Select(i => Sample(i,$"The bell rings {i}.",$"The bell rings {i}."));
        Check.That(Read(prose.Concat(plain)).Count==0 && Read(prose.Take(1),5).Count==0,
            "A stale sample or an isolated passage triggered a multi-passage recommendation.");
    }
}
