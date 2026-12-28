using Numa.BookStudio;

namespace Numa.Checks;

internal static class CastNetworkChecks
{
    internal static (ImportedBook Source,StudioDraft Draft) Create()
    {
        const string first="Nia promised Joel a seat in the boat while Rosa watched the tide.";
        const string last="Nia refused Joel the seat when Rosa rang the bell.";
        string[] lines=[first,"Joel checked the waterline.","Rosa read the passenger list.",last];
        var chapters=lines.Select((line,i)=>new ImportedChapter(i+1,"The crossing",
            [new("quay-"+i,i+1,i+1,line)])).ToArray();
        var source=new ImportedBook("ferry.md",ManuscriptCast.Hash(chapters),chapters.Length,chapters,[]);
        var draft=FullBookCompiler.CreateDraft(source,new("The crossing","Writer","",["Nia","Joel","Rosa"]));
        var nia=draft.Cast.Single(c=>c.Name=="Nia");
        var joel=draft.Cast.Single(c=>c.Name=="Joel");
        var opening=new StudioEvidence("quay-0",first);
        var closing=new StudioEvidence("quay-3",last);
        var reading=new LiteraryReading(1,source.Sha256,4,4,lines.Sum(l=>l.Length),[
            new(1,opening,"relationship","source",first,["Nia","Joel","Rosa"],"Nia",3),
            new(4,closing,"relationship","source",last,["Nia","Joel","Rosa"],"Nia",3)])
        {
            WholeBook=new WholeBookReview(1,source.Sha256,4,2,2,1,0,0,[
                new("conflict","The promised seat becomes a source of dispute.","The bell may have closed boarding.",
                    "supported","The promise and refusal concern the same seat.",opening,closing,null,false)])
                { Evidence=[opening,closing] }
        };
        var study=new CharacterStudy(1,2,2,[
            new(1,"intention","source","She promises him passage.",joel.Id,true,opening,null),
            new(4,"change","source","She withdraws the offer of passage.",joel.Id,true,closing,opening)]);
        return (source,draft with { Literary=reading,Cast=draft.Cast.Select(c=>c==nia ? c with {Study=study} : c).ToList() });
    }

    internal static void Run()
    {
        var (source,draft)=Create();
        Check.That(CharacterStudies.Problems(draft,source).Count==0,"current studies pass publication checks");
        var report=CastNetwork.Build(draft,source);
        var edge=report.Pairs.Single(p=>p.Moments.Any(m=>m.To!=null));
        Check.That(report is {Chapters:4,Paragraphs:4,Roles:3,RecurringRoles:3,PairCount:3,
                DirectedPairCount:1,GroupCount:1,Gaps:2,SkippedCrowds:0} &&
            edge.Moments.Where(m=>m.To!=null).All(m=>m.From=="Nia" && m.To=="Joel") &&
            edge.Moments.Any(m=>m.Chapter==4 && m.Kind.Contains("change")) &&
            report.People.Single(p=>p.Name=="Nia") is {ReviewedChapters:2,Partners:2} &&
            report.Groups.Single() is {Chapters:2,Paragraphs:2,Names.Count:3} &&
            report.Groups.Single().Moments.Any(m=>m.Kind.Contains("conflict") && m.From==null && m.To==null) &&
            report.Priorities.Select(p=>p.Name).Distinct().Order().SequenceEqual(["Joel","Rosa"]) &&
            report.Priorities.All(p=>p.Chapter is 1 or 4 && source.Chapters[p.Chapter-1].Paragraphs[0].Text.Contains(p.Evidence.Quote)),
            "separate a cited change from shared paragraphs and prioritize unsupported recurring roles at both ends");
        var revised=source with { Chapters=source.Chapters.Select(ch=>ch.Number==4 ?
            ch with {Paragraphs=[new("quay-3",4,4,"Nia greeted Joel and Rosa.")] } : ch).ToArray() };
        Check.That(CastNetwork.Build(draft,revised).DirectedPairCount==0 &&
            CastNetwork.Build(draft,source with {Sha256="different"}).DirectedPairCount==0 &&
            CastNetwork.Build(draft with {IncludesCompleteSource=false},source).People.Count==0,
            "stale quotations and another manuscript cannot authorize directed claims");
        Check.Throws<OperationCanceledException>(()=>CastNetwork.Build(draft,source,new(true)),
            "social analysis respects cancellation");
        Names(draft,source);
        Distance(draft,source);
        Console.WriteLine("Passed whole-book cast network, cited direction, identity ambiguity, distant gaps, evidence and limits.");
    }

    private static void Names(StudioDraft draft,ImportedBook source)
    {
        CastProfile Role(string id,string name,params string[] aliases)=>new(id,name,[..aliases],"","","",[]);
        var people=new List<CastProfile>{Role("left","Robin Lake","Scout"),Role("right","Robin Wood","Scout"),
            Role("alias","Pilot"),Role("mate","Kit","Kite"),Role("other","Will")};
        var scoped=new CastIdentityReview(1,[],[
            new("left","Robin Lake","l","bound"),new("right","Robin Wood","r","bound"),
            new("alias","Pilot",null,"scoped",new Dictionary<int,string>{[1]="l",[2]="r"})],[],[]);
        var cast=draft with {Cast=people,CastIdentities=scoped,Literary=null};
        var text=source with {Chapters=[
            new(1,"First",[new("a",1,1,"Pilot watched Robin Lake while Kit stood by.")]),
            new(2,"Next",[new("b",2,2,"Pilot turned to Kite. Scout will leave.")]),
            new(3,"Last",[new("c",3,3,"Pilot spoke to Robin and Scout. The kitten slept.")])]};
        var result=CastNetwork.Build(cast,text);
        Check.That(result is {Roles:3,PairCount:2,DirectedPairCount:0,GroupCount:0,RecurringRoles:1} &&
            result.People.Single(p=>p.Name=="Robin Lake").LastChapter==1 &&
            result.People.Single(p=>p.Name=="Robin Wood").FirstChapter==2 &&
            result.People.Single(p=>p.Name=="Kit").Paragraphs==2,
            "scoped aliases collapse only in the right chapters, and ambiguous labels and embedded names stay out");
    }

    private static void Distance(StudioDraft draft,ImportedBook source)
    {
        var people=Enumerable.Range(0,20).Select(i=>new CastProfile("character-"+i,"Pilot"+i,[],"","","",[])).ToList();
        var cast=draft with {Cast=people,Literary=null};
        var crowd=string.Join(' ',people.Select(p=>p.Name));
        var longLine=new string('x',4500)+" Pilot2 met Pilot7 before the launch.";
        var chapters=Enumerable.Range(1,160).Select(i=>new ImportedChapter(i,"Relay",
            [new("p"+i,i,i,i switch {1=>crowd,160=>longLine,_=>"Pilot2 checked the cable."})])).ToArray();
        var result=CastNetwork.Build(cast,source with { Chapters=chapters });
        Check.That(result is {Chapters:160,SkippedCrowds:1,PairCount:1,GroupCount:0} &&
            result.People.Single(p=>p.Name=="Pilot2") is {Chapters:160,LastChapter:160,Moments.Count:>=6 and <=8} &&
            result.Priorities.Any(p=>p.Chapter==160 && p.Evidence.Quote.Length<=240 && longLine.Contains(p.Evidence.Quote)) &&
            !result.Pairs.Any(p=>p.First=="Pilot1" || p.Second=="Pilot1"),
            "scan to the ending of a long book and avoid allocating all pairs for a roll call");
    }
}
