using Numa.BookStudio;
using Numa.Core;

namespace Numa.Checks;

internal static class ThematicWalkChecks
{
    internal static async Task ChaptersAsync(string path,string directory,string file)
    {
        var package=StoryPackage.Load(Path.GetFullPath(path));
        var book=package.Book;
        using var source=System.Text.Json.JsonDocument.Parse(await File.ReadAllBytesAsync(Path.Combine(path,"references.json")));
        var digest=source.RootElement.GetProperty("manuscript").GetProperty("sha256").GetString()!;
        var register=await ChapterThemeRegister.LoadStudyAsync(directory,file,book,digest,default);
        var rows=register.Readings;
        var probe=new AgencyPlaytest(package);
        var timer=System.Diagnostics.Stopwatch.StartNew();
        foreach (var proposal in register.Voices)
        {
            var result=probe.CompareVoice(proposal,default);
            Console.WriteLine($"Voice trial · {proposal.FirstChapter} · {result?.Listener} · {result?.Tactic} · {result?.Response}");
            if (result==null) throw new InvalidOperationException($"Missing voice response for chapter {proposal.FirstChapter}.");
            foreach (var next in result.Later)
                Console.WriteLine($"Voice return · {next.Chapter} · {next.Reminder} · {next.Answer}");
            var withheld=proposal.Withheld.Concat(proposal.ListenerWithheld).ToList();
            var lines=result.Later.SelectMany(l=>new[]{l.Reminder,l.Answer}).OfType<string>()
                .Concat([result.Response,result.Pressed,result.Repaired]);
            Check.That(result.Later.Count==result.Contacts-1 &&
                result.Later.All(l=>l.QuietAfterRepair && l.QuietWhenSkipped) &&
                (result.Later.Count==0 || proposal.Aim=="distance" ||
                    result.Later.Count(l=>l.Reminder!=null && l.Answer!=null)==1) &&
                result.Pressed.Contains(proposal.Warning) &&
                lines.All(s=>new DiscreetAddress(proposal.PublicName,withheld).Permits(s)),
                "reusable speech stays discreet, requires a real earlier exchange and stops after apology or delivery");
        }
        int verified=0,suggested=0,returns=0,treatments=0,interior=0,expectations=0,subtexts=0,witnesses=0;
        int attention=0,recalled=0,adaptations=0,occasions=0,exchanges=0;
        foreach (var row in rows)
        {
            var trace=probe.Inspect(row.Site,default,row);
            if (row.Exchange!=null)
            {
                var speech=probe.CompareExchange(row,default);
                if (speech!=null) exchanges++;
                Console.WriteLine($"Dialogue trial · {row.Chapter} · {speech?.Reply ?? "unverified"}");
                if (row.Exchange.Address is {} identity)
                    Check.That(speech!=null && (identity.CompanyCue==null || speech.Reply.Contains(row.Exchange.PublicReply)) &&
                        new[]{speech.Reply,speech.Pressed,speech.Apology,speech.Withdrawal,speech.Explained,
                            speech.Judgment?.Amused,speech.Judgment?.Angry,speech.Judgment?.Informed,speech.Judgment?.InCompany,
                            speech.Judgment?.AngryInCompany}
                            .OfType<string>().All(identity.Bind().Permits),
                        "every reply keeps the protected identity private and respects cited company");
                if (row.Exchange.Capability is {} claim)
                {
                    var trial=speech?.Judgment;
                    if (claim.Earlier is {} earlier)
                    {
                        var timeline=speech!.Timeline;
                        Console.WriteLine("Limit trial · "+string.Join(" · ",timeline.Select(t=>
                            $"{t.Chapter} temporary={t.Temporary}, permanent={t.Permanent}")));
                        var start=claim.AppliesFrom ?? claim.SourceChapter;
                        var chapters=new[]{earlier.FromChapter+1,start,earlier.ReleaseChapter-1,
                            earlier.ReleaseChapter+1,row.Chapter}.Distinct().Order();
                        Check.That(timeline.Select(t=>t.Chapter).SequenceEqual(chapters) &&
                            timeline.All(t=>t.Temporary==(t.Chapter>earlier.FromChapter && t.Chapter<earlier.ReleaseChapter ||
                                    t.Chapter>=start && claim.Duration=="temporary") &&
                                t.Permanent==(t.Chapter>=start && claim.Duration=="permanent") &&
                                t.Ongoing==(t.Chapter>=start && claim.Duration=="ongoing")),
                            "the earlier restriction ends independently on restored visits");
                    }
                    Console.WriteLine($"Capability trial · {row.Chapter} · blocked {trial?.Blocked}, known {trial?.Known}, close {trial?.CanReach}, informed {trial?.Informed!=null}");
                    Check.That(trial!=null && trial.Amused!=trial.Angry &&
                        trial.InCompany.Contains(claim.PublicAmused ?? row.Exchange.PublicReply) &&
                        trial.AngryInCompany.Contains(claim.PublicAngry ?? row.Exchange.PublicReply) &&
                        (claim.Disclosure==null || trial.Informed?.Contains(claim.Dismissal)==true),
                        "the private comparison needs independent mood, audience and disclosure outcomes");
                }
            }
            if (row.Adaptation!=null)
            {
                if (probe.CompareAdaptation(row,rows,default) is {} arc)
                {
                    adaptations++;
                    occasions+=arc.Full.Experiences.Count;
                    Console.WriteLine($"Adaptation · {row.Chapter} · {arc.Full.Phase} · {arc.Control.Phase} without {arc.OmittedChapter}");
                }
                else Console.WriteLine($"Unverified adaptation · chapter {row.Chapter}");
            }
            if (row.Attention is {} sensory)
            {
                var issues=new HashSet<string>();
                var test=probe.CompareAttention(row,rows,default,issue=>issues.Add(issue));
                if (test!=null && test.First.Meaning==sensory.First && test.Recalled?.Meaning==sensory.Changed)
                {
                    attention++;
                    if (test.Recalled!=null) recalled++;
                    Console.WriteLine($"Selective attention · {row.Chapter} · {sensory.Sense} · earlier {sensory.EarlierChapter}");
                }
                else Console.WriteLine($"Unverified attention · chapter {row.Chapter} · "+
                    (issues.Count==0 ? "No matching playable history" : string.Join(", ",issues)));
            }
            if (row.Subtext is {} proposal)
            {
                if (probe.CompareSubtext(row,rows,default) is {} replay)
                {
                    subtexts++;
                    if (replay.WitnessRecorded) witnesses++;
                    if (proposal.Perception is {} study)
                        Console.WriteLine($"Perception · {row.Chapter} · {study.Kind} · {study.Sight}/{study.Hearing} · participant {replay.Audience.Listed} · saw {replay.Audience.Seen} · hearing {replay.Audience.Hearing}");
                    if (proposal.Perception?.Spoken!=null)
                    {
                        var trial=replay.Audience.Trial;
                        Console.WriteLine($"Listener trial · {row.Chapter} · heard {trial?.HeardWords} · saw {trial?.SawGesture}");
                        Check.That(trial!=null,"a proposed listener needs a consistent trial on both restored histories");
                    }
                    Console.WriteLine($"Subtext · chapter {row.Chapter} with or without {proposal.EarlierChapter} · recorded witness {replay.WitnessRecorded}");
                }
                else Console.WriteLine($"Unverified subtext · chapter {row.Chapter}");
            }
            if (row.Expectation!=null)
            {
                if (probe.CompareExpectation(row,rows,default) is {} comparison)
                {
                    expectations++;
                    Console.WriteLine($"Chapter {row.Chapter} · {comparison.Full} · {comparison.Control} without chapter {comparison.OmittedChapter}");
                }
                else Console.WriteLine($"Unverified expectation · chapter {row.Chapter}");
            }
            treatments+=trace.Compared.Count;
            if (trace.InteriorAvailable) interior++;
            else if(row.Interior!=null) Console.WriteLine($"Unavailable private moment in chapter {row.Chapter}.");
            if (trace.Compared.Count!=row.Treatments.Count) Console.WriteLine($"Unavailable treatment in chapter {row.Chapter}.");
            if (trace.Played?.Contains(row.OutcomeCue,StringComparison.Ordinal)==true)
            {
                verified++;
                if (trace.Suggested) suggested++;
            }
            else Console.WriteLine($"{row.Chapter} · {row.Focus} · {trace.Decision} · {trace.Unverified ?? "different outcome"}");
            if (row.Revisit!=null)
            {
                if (probe.CompareReturn(row,default)!=null) returns++;
                else Console.WriteLine($"Unverified return · chapter {row.Chapter}");
            }
        }
        Console.WriteLine($"Proposed returns · {returns}/{rows.Count(r=>r.Revisit!=null)} matched and reloaded.");
        Check.That(exchanges==rows.Count(r=>r.Exchange!=null),"each proposed exchange needs a real listener and distinct follow-ups");
        Console.WriteLine($"Routine trials · {adaptations}/{rows.Count(r=>r.Adaptation!=null)} · {occasions} verified earlier decisions");
        Check.That(adaptations==rows.Count(r=>r.Adaptation!=null),"each proposed routine needs two different states after replay");
        Console.WriteLine($"Sensory trials · {attention}/{rows.Count(r=>r.Attention!=null)} verified · {recalled} with a changed earlier experience.");
        Check.That(attention==rows.Count(r=>r.Attention!=null) && recalled==rows.Count(r=>r.Attention?.EarlierChapter!=null),
            "each attention proposal needs a perceivable cue and each linked experience must change the reading");
        Console.WriteLine($"Private expectations · {expectations}/{rows.Count(r=>r.Expectation!=null)} distinct after reload.");
        Console.WriteLine($"Private subtext · {subtexts}/{rows.Count(r=>r.Subtext!=null)} matching public outcomes · {witnesses} witnessed.");
        Check.That(subtexts==rows.Count(r=>r.Subtext!=null),"subtext requires two verified paths with identical visible outcomes");
        Check.That(expectations==rows.Count(r=>r.Expectation!=null),"each proposed change needs two verified paths");
        Console.WriteLine($"Private treatments · {treatments}/{rows.Sum(r=>r.Treatments.Count)} on replayed choices in {rows.Count(r=>r.Treatments.Count>0)} chapters.");
        Console.WriteLine($"Private moments · {interior}/{rows.Count(r=>r.Interior!=null)} eligible before the decision and after reload.");
        Check.That(interior==rows.Count(r=>r.Interior!=null),"each proposed private moment respects the viewpoint");
        Check.That(treatments==rows.Sum(r=>r.Treatments.Count),"every proposal respects the replayed outcome");
        Console.WriteLine($"Chapter readings · {rows.DistinctBy(r=>r.Chapter).Count()} chapters, "+
            $"{verified}/{rows.Count} decisions replayed, {suggested} suggested · {timer.Elapsed.TotalSeconds:F2}s");
        var example=rows[0];
        Check.That(!(example with { OutcomeCue="Unsupported test quote." }).Valid(book) &&
            !(example with { Alternative=example.Reading }).Valid(book),"reject unsupported outcomes and duplicate explanations");
        Check.That(verified==rows.Count,"every selected reading should replay from an actual opening");
        Check.That(returns==rows.Count(r=>r.Revisit!=null),"each proposed reflection needs two verified paths");
    }

    internal static void Run(string path,bool expanded=false)
    {
        var edition=StoryPackage.Load(Path.GetFullPath(path));
        var book=edition.Book;
        var clock=System.Diagnostics.Stopwatch.StartNew();
        var index=ThematicSite.Index(book,default);
        Console.WriteLine($"Audience · {book.Title} · {index.Count(s=>s.VisualRole)} visual scenes · "+
            $"{index.Count(s=>s.HearingRole)} listening scenes · {index.Sum(s=>s.VisibleSummaries)} summaries · "+
            $"{index.Sum(s=>s.ViewpointSpeech)} spoken choices · {index.Sum(s=>s.UnassignedSpeech)} without line rules");
        Check.That(index.All(s=>s.ViewpointSpeech<=s.Decisions && s.UnassignedSpeech<=s.ViewpointSpeech &&
            s.VisibleSummaries<=s.Decisions),"audience counts use only authored scene decisions");
        Console.WriteLine($"{book.Title} {book.Edition} · {index.Select(s=>s.Scene.Chapter).Distinct().Count()} chapters, "+
            $"{index.Length} scenes, {index.Count(s=>s.Decisions>0)} decision sites, {index.Sum(s=>s.Decisions)} scene choices, "+
            $"{index.Sum(s=>s.Dependencies)} setting prerequisites, {index.Sum(s=>s.Reactions)} emotional effects.");
        var cast=Path.Combine(path,"authoring",CastIdentityReview.FileName);
        var ids=expanded && File.Exists(cast) ? System.Text.Json.JsonSerializer.Deserialize<CastIdentityReview>(
            File.ReadAllBytes(cast),StudioWorkspace.Json) : null;
        var played=new AgencyPlaytest(edition).WalkThemes(index,null,default,expanded,ids);
        var pairs=played.Pairs;
        if (expanded)
        {
            var other=played.ParallelReadings().ToArray();
            Console.WriteLine($"Also visited {played.Contexts} prerequisite states. {pairs.Count(p=>p.After!=null)} additional pairs needed an earlier action. "+
                $"{played.Viewpoints.Count} independently replayed scenes. {other.Length} parallel readings across "+
                $"{other.DistinctBy(p=>p.First.Chapter).Count()} chapters with resolved, distinct identities.");
            Check.That(other.All(p=>p.First.Chapter==p.Second.Chapter && p.First.Actor!=p.Second.Actor) &&
                pairs.DistinctBy(p=>(p.Scene.Id,string.CompareOrdinal(p.Choice,p.Control)<0 ? (p.Choice,p.Control) : (p.Control,p.Choice))).Count()==pairs.Count,
                "reversing a pair or identifying two roles as the same person cannot add an observation");
        }
        Console.WriteLine($"Visited {played.Visits} scenes, {played.Eligible} eligible scene choices, {pairs.Count} pairs "+
            $"({pairs.Count(p=>p.Skipped)} with a skip) at {pairs.DistinctBy(p=>p.Scene.Id).Count()} scenes, "+
            $"{pairs.DistinctBy(p=>p.Scene.Chapter).Count()} chapters and {pairs.DistinctBy(p=>p.Scene.ViewpointId).Count()} viewpoints. "+
            $"{played.Rejected} rejected trials · {clock.Elapsed.TotalSeconds:F2}s.");
        Console.WriteLine(string.Join(", ",pairs.GroupBy(p=>p.Outcome.Status).Select(g=>$"{g.Key} {g.Count()}")));
        var later=pairs.Where(p=>p.Outcome.Verified).ToArray();
        Console.WriteLine($"Verified later actions {later.DistinctBy(p=>(p.Outcome.LaterSceneId,p.Outcome.LaterActionId)).Count()}, "+
            $"{later.Count(p=>p.Outcome.Suggested)} suggested in trials. Visible differences after reload · "+
            $"personal {pairs.Count(p=>p.AfterReload.Personal)}, social {pairs.Count(p=>p.AfterReload.Interpersonal)}, "+
            $"structural {pairs.Count(p=>p.AfterReload.Structural)}.");
        var chapters=index.Select(s=>s.Scene.Chapter).Distinct().Except(pairs.Select(p=>p.Scene.Chapter)).ToArray();
        Console.WriteLine($"No comparison in {chapters.Length} chapters · "+string.Join(", ",chapters.Take(25)));
        foreach (var group in pairs.GroupBy(p=>p.Scene.Chapter).OrderBy(g=>g.Key).Chunk(Math.Max(1,(pairs.DistinctBy(p=>p.Scene.Chapter).Count()+2)/3)))
        {
            var set=group.SelectMany(g=>g).ToArray();
            Console.WriteLine($"Chapters {group.First().Key}–{group.Last().Key} · {set.Length} pairs, "+
                $"{set.Count(p=>p.Outcome.Verified)} verified, {set.Count(p=>p.AfterReload!=default)} immediate differences.");
        }
        Check.That(pairs.Count>0 && pairs.All(p=>p.Choice!=p.Control && p.Outcome.Status!="rejected" &&
            (!p.Outcome.Verified || p.Outcome.LaterSceneId!=p.Scene.Id && p.Outcome.Steps>0)),"checked two distinct histories from real visits");
        using var stop=new CancellationTokenSource();
        stop.Cancel();
        try { new AgencyPlaytest(edition).WalkThemes(index,null,stop.Token); throw new Exception("Walk did not cancel"); }
        catch (OperationCanceledException) { }
    }
}
