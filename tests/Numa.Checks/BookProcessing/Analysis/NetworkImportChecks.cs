using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;
using System.Text.Json;

namespace Numa.Checks;

internal static class NetworkImportChecks
{
    private const int Chapters=64;
    private const string Private="Private background from the harbour office.";

    private sealed record Work(string Person,string Purpose,string Claim,string Trace,
        string Inspect,string Alias,string Result);
    private sealed record Account(string Report,string Testimony,string Aim,string Objective,
        string Response,string Reaction,string Trust,string Interpretation);

    private sealed record Visit(int Chapter,string Place,string Machine,string Limit,string Sign,
        Work First,Work Second,Account? Link=null)
    {
        internal int Discovery=>Chapter switch {1=>16,22=>32,41=>51,_=>Chapter+1};
        public string Scarcity=>$"The {Machine} had time for {Limit}.";
        public string Return=>$"Dana checked the {Machine} for {Sign}.";
        public string Interest(Work work)=>work==First
            ? $"{work.Person} had first choice to {work.Purpose}."
            : $"{work.Person} hoped to {work.Purpose}.";
        public string Opening=>$"Dana entered the {Place}. {Scarcity} {Interest(First)} {Interest(Second)} " +
            (Link is {} link ? $"{link.Report} {link.Aim} {link.Trust} {link.Response} Nina, Liv and Rob watched Dana."
                : "Liv and Rob watched Dana.");

        public object Proposal(Work work,Work other)=>new
        {
            actor=work.Person,evidence=Interest(work),aim=$"{work.Person} wants to {work.Purpose}.",
            encourage=new PreparedTurn($"Nod to {work.Person} at the {Machine}",[$"Back {work.Person} at the {Machine}"],
                $"Dana nodded to {work.Person} beside the {Machine}."),
            work.Claim,assist=$"{work.Person} stepped aside so {other.Person} could use the {Machine}.",
            withdraw=$"{work.Person} drew back from the {Machine}.",work.Trace,
            followup=new PreparedTurn(work.Inspect,[work.Alias],work.Result)
        };
    }

    private static readonly Visit[] Visits=
    [
        new(1,"print shop","map press","one final sheet","traces of ink",
            new("Liv","print a tide chart","Liv printed the chart in violet.",
                "A violet tide line ran along the margin of the press bed.",
                "Trace the violet line","Examine the violet edge","Dana found a sharp bend at the end of the line."),
            new("Rob","print a storm notice","Rob printed the notice in green.",
                "Green letters lay backwards on the press roller.",
                "Read the green letters","Decipher the green print","Dana read the word storm in reverse.")),
        new(22,"yard","stone saw","one last cut","stone chips",
            new("Nina","cut a slate sill","Nina cut a block of slate.",
                "Flat grey flakes of slate filled the trough.",
                "Count the slate flakes","Inspect the grey chips","Dana counted six grey flakes."),
            new("Liv","cut a marble lintel","Liv cut the marble into a long bar.",
                "A white marble shard gleamed beside the blade.",
                "Turn over the marble shard","Inspect the white shard","Dana saw a vein of pink in the marble."),
            new("Rob would tell Nina if Liv made room for him at the map press.","tell Nina if Liv made room for him",
                "Nina and Liv worked together to repair the beacon entrance.","repair the beacon entrance",
                "Nina offered her place to anyone who had helped a printer.","helped a printer",
                "Nina trusted Rob on workshop matters.",
                "Word of the printing favour might lead Nina to let Liv cut the lintel.")),
        new(41,"smithy","bending jig","one more bend","metal filings",
            new("Liv","bend a copper hoop","Liv bent the copper into a circle.",
                "Fine copper curls lay in the jaws of the jig.",
                "Collect a copper curl","Examine the copper spiral","Dana found a point like a thorn."),
            new("Rob","shape an iron rail","Rob curved the iron into a rail.",
                "Three iron splinters stood upright in the grease.",
                "Measure the iron splinters","Compare the iron shards","Dana found the middle splinter longest.")),
        new(62,"mill","pattern loom","one last length","loose threads",
            new("Nina","weave a red streamer","Nina wove a red streamer on the loom.",
                "Long red ends trailed over the treadle.",
                "Separate the red ends","Sort the scarlet threads","Dana separated two knotted strands."),
            new("Liv","weave a blue pennant","Liv wove a blue pennant by the window.",
                "Blue threads clung to the shuttle.",
                "Check the blue threads","Examine the blue fibres","Dana spotted a strand of silver in the blue."),
            new("Rob planned to tell Nina if Liv gave him her turn at the bending jig.","tell Nina if Liv gave him her turn",
                "Liv and Nina both wanted to dress the harbour for the opening.","dress the harbour for the opening",
                "Nina liked to give her turn to someone who had helped a smith.","helped a smith",
                "Nina believed Rob about the work in the smithy.",
                "Hearing how Liv helped in the smithy might persuade Nina to wait for the pennant."))
    ];

    private static (ImportedBook Source,StudioDraft Draft,string Actor) Create()
    {
        // Every intervening chapter has a real, distinct continuation on the same viewpoint.
        var lines=Enumerable.Range(1,Chapters).Select(n=>$"Dana checked mooring number {n} on the quay.").ToArray();
        foreach (var visit in Visits)
        {
            lines[visit.Chapter-1]=visit.Opening;
            lines[visit.Discovery-1]=$"Dana returned to the {visit.Place}. {visit.Return}";
        }
        var chapters=lines.Select((line,i)=>new ImportedChapter(i+1,$"Day {i+1}",
            [new("harbour-"+(i+1),i+1,i+1,line)])).ToArray();
        var source=new ImportedBook("Harbour.md",ManuscriptCast.Hash(chapters),chapters.Length,chapters,[]);
        var draft=FullBookCompiler.CreateDraft(source,new("The harbour","Writer","",["Dana"]));
        var host=draft.Cast.Single(c=>c.Name=="Dana");
        var cast=draft.Cast.Where(c=>c.Id==host.Id || c.Id==FullBookCompiler.BaselineId).ToList();
        var proof=lines.Select((text,i)=>new StudioEvidence("harbour-"+(i+1),text)).ToArray();
        cast.Add(new("role-l","Liv",[],"A keeper.",Private,Private,[proof[0]]));
        cast.Add(new("role-r","Rob",[],"An apprentice.",Private,Private,[proof[0]]));
        cast.Add(new("role-n","Nina",[],"A mason.",Private,Private,[proof[21]]));
        var scenes=draft.Scenes.Where(s=>s.Viewpoint==FullBookCompiler.BaselineId).ToList();
        foreach (var (i,text) in lines.Index())
        {
            var visit=Visits.FirstOrDefault(v=>v.Chapter==i+1 || v.Discovery==i+1);
            List<string> present=visit==null || visit.Chapter!=i+1 ? [] : visit.Link==null
                ? ["role-l","role-r"] : ["role-n","role-l","role-r"];
            var place=visit?.Place ?? "quay";
            scenes.Add(new(10*(i+1),i+1,host.Id,chapters[i].Title,place,text,present,[],[proof[i]],[],
                [new("Continue as Dana","The moment passes.","",null,null,"","")])
            {
                SourceContext=text,PlaceId=place.Replace(' ','-'),
                Participants=present.Select(p=>new SceneParticipant(p,true,null,[proof[i]])
                    { CanConverse=true,HearsSpeech=true }).ToList()
            });
        }
        int windows=StudioSource.Windows(source).Count();
        var reading=new LiteraryReading(1,source.Sha256,windows,windows,lines.Sum(s=>s.Length),[])
            { EmptyWindows=windows };
        return (source,draft with { Scenes=scenes,Cast=cast,Literary=reading },host.Id);
    }

    internal static async Task<(ImportedBook Source,StudioDraft Draft,string Actor)> PrepareAsync(string folder)
    {
        var (source,draft,actor)=Create();
        var editor=new Editor();
        var prepared=await AmbitionReview.PrepareAsync(draft,source,[actor],editor,folder,null,default);
        Check.That(editor is { Writes:4,Reviews:4,Links:2,Verdicts:2 } &&
            prepared.Ambitions is { Version:4,Circle:null,Development:null,
                Plans:[{ Chapter:1,LaterChapter:16 },{ Chapter:22,LaterChapter:32 },
                    { Chapter:41,LaterChapter:51 },{ Chapter:62,LaterChapter:63 }],
                Segments:[{ Version:3,Circle:{} earlier },{ Version:3,Circle:{} later }] } &&
            earlier is {HelperId:"role-l",WitnessId:"role-r",ListenerId:"role-n"} &&
            later.HelperId==earlier.HelperId && later.WitnessId==earlier.WitnessId && later.ListenerId==earlier.ListenerId &&
            earlier.Report.Quote==Visits[1].Link!.Report && later.Report.Quote==Visits[3].Link!.Report &&
            AmbitionReview.Problems(prepared,source).Count==0,
            $"two independently supported exchanges survive a long reading ({editor.Writes} proposals, " +
            $"{editor.Reviews} reviews, {editor.Links} links, {editor.Verdicts} verdicts, " +
            $"{prepared.Ambitions?.Plans.Count ?? 0} playable encounters)");
        return (source,prepared,actor);
    }

    internal static async Task RunAsync()
    {
        var temp=Directory.CreateTempSubdirectory("numa-network-");
        try
        {
            var folder=temp.FullName;
            var (source,prepared,actor)=await PrepareAsync(folder);
            var initial=Create().Draft;
            var study=prepared.Ambitions!;
            var segments=study.Segments!;
            var saved=JsonSerializer.Deserialize<StudioDraft>(JsonSerializer.Serialize(prepared,StudioModelCalls.Options),
                StudioModelCalls.Options)!;
            var cached=await AmbitionReview.PrepareAsync(initial,source,[actor],StudioModelCalls.CacheOnly,folder,null,default);
            Check.That(cached.Ambitions?.Fingerprint==study.Fingerprint &&
                saved.Ambitions?.Segments?.Count==2 && EditionCompiler.Check(saved,source,[actor]).Count==0,
                "a complete network survives both an offline resume and the ordinary saved draft reader");

            var path=Path.Combine(folder,"edition");
            EditionCompiler.Write(path,"harbour","1.0","The harbour","Writer",saved,source,[actor]);
            var package=StoryPackage.Load(path);
            var published=JsonSerializer.Serialize(package.Book);
            Check.That(package.Book.EventRules.Count(r=>r.Initiative?.Relay?.Circle!=null)==2 &&
                !published.Contains(Private) && Visits.Where(v=>v.Link!=null).All(v=>!published.Contains(v.Link!.Interpretation)) &&
                study.Plans.SelectMany(p=>new[]{p.First,p.Second}).All(s=>!published.Contains(s.Aim) && published.Contains(s.Trace)),
                "both reports and every visible trace survive without exposing private notes or interpretations");
            Check.That(AmbitionReview.Measure(package,saved,default) is { Version:4,Verified:4,Consequences:8,
                Segments:[{Circle.Verified:true},{Circle.Verified:true}],
                Network:{Readings:1,Encounters:4,ChapterSpan:62,Reports:2,ReputationGains:2,PeakReputation:>=2,Verified:true} },
                "the ordinary playtest follows the recurring cast through four encounters and two distinct reports");

            var second=segments[1];
            var swapped=second with { Circle=second.Circle! with { Confidence=segments[0].Circle!.Confidence } };
            foreach (var invalid in new[]{study with { Segments=[segments[0],swapped] },
                study with { Segments=[segments[0],segments[0]] },study with { Segments=segments.Reverse().ToArray() },
                study with { Plans=study.Plans.Take(3).ToArray() },study with { Circle=segments[0].Circle }})
                Check.That(AmbitionReview.Problems(saved with { Ambitions=invalid },source).Count>0,
                    "an earlier approval cannot be substituted or repeated at a later encounter");
            var changed=source with { Chapters=source.Chapters.Select(c=>c.Number==62 ? c with
                { Paragraphs=[c.Paragraphs.Single() with { Text="Dana found the mill empty." }] } : c).ToArray() };
            Check.That(AmbitionReview.Problems(saved,changed).Count>0,
                "edited late evidence invalidates the combined study even if the source hash was reused");
            var firstSite=saved.Scenes.Single(s=>s.Viewpoint==actor && s.Chapter==1);
            var earlierReturn=saved with { Scenes=saved.Scenes.Select(s=>s.Viewpoint==actor && s.Chapter==6 ?
                s with { PlaceId=firstSite.PlaceId,Location=firstSite.Location } : s).ToList() };
            Check.That(AmbitionReview.Problems(earlierReturn,source).Count>0,
                "a new intervening return must be reviewed before a later result can be used");

            var veto=new Editor(rejectLast:true);
            var cache=Path.Combine(folder,"partial");
            var partial=await AmbitionReview.PrepareAsync(initial,source,[actor],veto,cache,null,default);
            var resume=await AmbitionReview.PrepareAsync(initial,source,[actor],StudioModelCalls.CacheOnly,cache,null,default);
            Check.That(veto.Verdicts==2 && partial.Ambitions is {} retained &&
                retained.Plans.Any(p=>p.Chapter==1) && retained.Plans.Any(p=>p.Chapter==22) &&
                retained.Plans.All(p=>p.Chapter!=62) && AmbitionReview.Segments(retained).Count(s=>s.Circle!=null)==1 &&
                resume.Ambitions?.Fingerprint==retained.Fingerprint && AmbitionReview.Problems(partial,source).Count==0,
                "a late veto preserves the earlier approved pair, including during offline recovery");
            Console.WriteLine("Passed recurring network import, 64 chapters, two circles, cumulative reputation, evidence and late veto.");
        }
        finally { temp.Delete(true); }
    }

    private sealed class Editor(bool rejectLast=false) : IStoryProvider
    {
        public bool Enabled=>true;
        public int Writes,Reviews,Links,Verdicts;

        public Task<JsonElement?> AskAsync(StoryTask task,string prompt,object input,int maxTokens,CancellationToken token=default)
        {
            token.ThrowIfCancellationRequested();
            var json=JsonSerializer.Serialize(input,JsonSerializerOptions.Web);
            Check.That(maxTokens is >0 and <=4096 && !json.Contains(Private) && !json.Contains("role-") &&
                !json.Contains("checked mooring number"),"requests omit private identifiers and intervening chapters");
            if (prompt.StartsWith("NUMA_SOCIAL_CIRCLE",StringComparison.Ordinal))
            {
                var visit=Visits.Single(v=>v.Link!=null && json.Contains(v.Link.Report));
                var link=visit.Link!;
                Check.That(json.Contains(link.Aim) && json.Contains(link.Trust) && json.Contains(link.Response),
                    "the witness, shared project, credibility and response come from the right encounter");
                if (prompt.StartsWith("NUMA_SOCIAL_CIRCLE_REVIEW",StringComparison.Ordinal))
                {
                    Verdicts++;
                    return Reply(new
                    {
                        helper="Liv",witness="Rob",listener="Nina",link.Testimony,link.Objective,link.Reaction,
                        confidence=link.Trust,firsthand=true,voluntary=true,collective=true,credible=true,compatible=true,
                        approved=!rejectLast || visit.Chapter!=62
                    });
                }
                Links++;
                return Reply(new { circle=new
                {
                    helper="Liv",witness="Rob",listener="Nina",link.Report,sharedAim=link.Aim,
                    link.Response,link.Interpretation
                } });
            }

            var site=Visits.Single(v=>json.Contains(v.Scarcity));
            if (prompt.StartsWith("NUMA_PRACTICAL_AMBITION_REVIEW",StringComparison.Ordinal))
            {
                Reviews++;
                return Reply(new
                {
                    first=site.First.Person,second=site.Second.Person,resource=site.Machine,
                    firstPurpose=site.First.Purpose,secondPurpose=site.Second.Purpose,
                    opportunity=site.Limit,continuity=site.Sign,
                    scarce=true,priority=true,independent=true,credible=true,observable=true,
                    distinct=true,@private=true,compatible=true,approved=true
                });
            }
            Check.That(prompt.StartsWith("NUMA_PRACTICAL_AMBITION",StringComparison.Ordinal),"unexpected request");
            Writes++;
            return Reply(new { plan=new
            {
                resource=site.Machine,site.Scarcity,site.Return,
                first=site.Proposal(site.First,site.Second),second=site.Proposal(site.Second,site.First),delay=2
            } });
        }

        private static Task<JsonElement?> Reply(object answer) =>
            Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(answer,JsonSerializerOptions.Web));
    }
}
