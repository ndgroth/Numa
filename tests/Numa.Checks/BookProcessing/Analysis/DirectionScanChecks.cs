using Numa.BookStudio;

namespace Numa.Checks;

internal static class DirectionScanChecks
{
    internal static void Run()
    {
        var (source,original)=CastNetworkChecks.Create();
        var actor=original.Cast.Single(c=>c.Name=="Nia");
        var draft=original with
        {
            Scenes=[..original.Scenes.Where(s=>s.Viewpoint==FullBookCompiler.BaselineId),
                Scene(actor.Id,source.Chapters[0]),Scene(actor.Id,source.Chapters[3])]
        };
        var scan=LiteraryDirection.Scan(draft,source);
        Check.That(scan is {Chapters:4,ObservedChapters:2,RecurringRoles:1,
                Roles:[{Appearances:2,Supported:["intention"],Missing.Count:4}],Targets.Count:1} &&
            scan.Gaps.Select(g=>g.Chapter).SequenceEqual([2,3]),
            "the scan distinguishes evidence about intent from uncited dimensions and unobserved chapters");
        var target=scan.Targets.Single();
        Check.That(target.Name=="Nia" && target.EarlierChapter==1 && target.Chapter==4 &&
            LiteraryDirection.CurrentTargets(draft,source,[target]) &&
            !LiteraryDirection.CurrentTargets(draft,source,[target,target]) &&
            !LiteraryDirection.CurrentTargets(draft,source,[target with { Order=target.EarlierOrder }]) &&
            !LiteraryDirection.CurrentTargets(draft,source,[target with { ActorId="elsewhere" }]) &&
            !LiteraryDirection.CurrentTargets(draft,source,[target with { Earlier=target.Evidence }]) &&
            !LiteraryDirection.CurrentTargets(draft,source,[target with { Area="new" }]),
            "saved direction stays with the same role, section and uniquely anchored comparison");
        var uncertain=actor.Study! with
        {
            Findings=actor.Study!.Findings.Select(f=>f with { Basis="hypothesis" }).ToArray()
        };
        var speculative=draft with {Cast=draft.Cast.Select(p=>p.Id==actor.Id ? p with {Study=uncertain}:p).ToList()};
        Check.That(LiteraryDirection.Scan(speculative,source).Roles.Single().Supported.Count==0,
            "a hypothesis is not evidence that a dimension is covered");

        var altered=source with { Chapters=source.Chapters.Select(ch=>ch.Number==4 ?
            ch with { Paragraphs=[new("quay-3",4,4,"Nia inspected the planks.")] }:ch).ToArray() };
        var revised=draft with {Scenes=draft.Scenes.Select(s=>s.Viewpoint==actor.Id && s.Chapter==4 ?
            s with { Passage="Nia watched the river." }:s).ToList()};
        Check.That(!LiteraryDirection.CurrentTargets(draft,altered,[target]) &&
            !LiteraryDirection.CurrentTargets(revised,source,[target]) &&
            LiteraryDirection.Scan(draft,source with {Sha256="different"}).Targets.Count==0 &&
            LiteraryDirection.Scan(draft with {IncludesCompleteSource=false},source).Roles.Count==0,
            "a stale source, altered role or partial manuscript cannot supply an approved comparison");
        Check.Throws<OperationCanceledException>(()=>LiteraryDirection.Scan(draft,source,new(true)),
            "cancel before walking role passages");
        Distance();
        Console.WriteLine("Passed literary direction coverage, chronology, omissions, current evidence, aliases and limits.");
    }

    private static AdaptedScene Scene(string actor,ImportedChapter chapter)
    {
        var p=chapter.Paragraphs.Single();
        return new(chapter.Number*10,chapter.Number,actor,chapter.Title,"Pier",p.Text,[],[],
            [new(p.Id,p.Text)],[],[new("Continue","The day passes.","",null,null,"","")])
            {SourceContext="Private material outside the role."};
    }

    private static void Distance()
    {
        string[] places=["kennel","woodpile","hearth","door","ledger","bridge","bowl","wagon",
            "clock","button","key","courtyard","river","trail","tent","bench"];
        var chapters=Enumerable.Range(1,160).Select(n=>new ImportedChapter(n,$"Visit {n}",
            [new($"m-{n}",n,n,$"Tess looked at the {places[(n-1)%places.Length]} by the gate.")])).ToArray();
        var source=new ImportedBook("visits.md",ManuscriptCast.Hash(chapters),chapters.Length,chapters,[]);
        var citation=new StudioEvidence("m-1",chapters[0].Paragraphs.Single().Text);
        var actor=new CastProfile("role","Tessa",["Tess"],"","Private objective","Private history",[citation]);
        var draft=new StudioDraft(new("","",[],[],[citation]),[actor],chapters.Select(ch=>Scene(actor.Id,ch)).ToList())
            { IncludesCompleteSource=true };
        var scan=LiteraryDirection.Scan(draft,source);
        Check.That(scan is {Chapters:160,ObservedChapters:0,Gaps.Count:24,Targets.Count:8} &&
            scan.Gaps.First().Chapter==1 && scan.Gaps.Last().Chapter==160 &&
            scan.Targets.Select(t=>t.Area).Distinct().Count()==3 &&
            scan.Targets.Any(t=>t.Chapter-t.EarlierChapter>100) &&
            scan.Targets.All(t=>t.Name=="Tess" && t.Evidence.Quote!=t.Earlier.Quote &&
                !t.Evidence.Quote.Contains("Private") && !t.Earlier.Quote.Contains("Private")) &&
            LiteraryDirection.CurrentTargets(draft,source,scan.Targets),
            "rereads use all three areas, include distant passages, stay bounded and expose only a visible alias");
        var other=new CastProfile("other","Tessa Wood",["Tess"],"","","",[citation]);
        var ambiguous=draft with {Cast=[actor,other]};
        Check.That(LiteraryDirection.Scan(ambiguous,source).Targets.Count==0 &&
            !LiteraryDirection.CurrentTargets(ambiguous,source,scan.Targets),
            "a reused alias cannot authorize a comparison");
        var two=draft with { Scenes=draft.Scenes.Take(2).ToList(), CastIdentities=new(1,[],
            [new(actor.Id,actor.Name,null,"scoped",new Dictionary<int,string>{[1]="one",[2]="two"})],[],[]) };
        Check.That(LiteraryDirection.Scan(two,source).Targets.Count==0,
            "a local label assigned to different people must not create one personal arc");
        var repeated=draft with {Scenes=[draft.Scenes[0],draft.Scenes[places.Length]]};
        Check.That(LiteraryDirection.Scan(repeated,source).Targets.Count==0,
            "two copies of the same words add no evidence for a new comparison");
    }
}
