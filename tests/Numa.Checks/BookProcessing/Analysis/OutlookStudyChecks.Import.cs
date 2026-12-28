using Numa.Core;
using Numa.BookStudio;
using Numa.Web.Services;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Numa.Checks;

internal static partial class OutlookStudyChecks
{
    internal static async Task RunAsync()
    {
        var root = Directory.CreateTempSubdirectory("numa-outlook-");
        try
        {
            var (source,input) = Book(Crossing);
            async Task<StudioDraft> ReadAsync(string key,IStoryProvider provider,CancellationToken token=default)
            {
                var study = await CharacterStudies.EnrichAsync(input,source,provider,Path.Combine(root.FullName,key),null,token);
                Check.That(CharacterStudies.Problems(study,source).Count == 0,"rebind the approved outlook to its manuscript");
                return study;
            }
            var reader = new Reviewer(Crossing);
            var draft = await ReadAsync("approved",reader);
            var outlook = draft.Literary!.Outlook!;
            var arc = outlook.Arcs.Single();
            Check.That(outlook is { Version:1, Considered:1, Incomplete:0 } && reader is { Proposals:1, Reviews:1 } &&
                arc.Topic == "cedar skiff" && arc.Dimension == "confidence" && arc.TowardId == null &&
                arc.Points.Select(p => p.Delta).SequenceEqual([1,1,-1,1]) &&
                arc.Points.Select(p => p.Chapter).SequenceEqual([1,3,4,5]),
                "retain earned changes in order, including a setback and a recovery");
            var replay = await ReadAsync("approved",StudioModelCalls.CacheOnly);
            Check.That(JsonSerializer.Serialize(outlook) == JsonSerializer.Serialize(replay.Literary!.Outlook),
                "offline recovery reproduces the exact study");

            foreach (var (fault,rejected) in new[] { ("opposite",3),("borrowed",1) })
            {
                var changed = await ReadAsync(fault,new Reviewer(Crossing,fault:fault));
                var kept = changed.Literary!.Outlook!.Arcs.Single().Points;
                Check.That(kept.Count == 3 && kept.All(p => p.Chapter != rejected),
                    "a contrary verdict or a borrowed cue must leave the disputed step unconfirmed");
            }
            var rejectedPeer = new Reviewer(Crossing,fault:"peer");
            Check.That((await ReadAsync("wrong-person",rejectedPeer)).Literary!.Outlook!.Arcs.Count == 0 &&
                rejectedPeer.Reviews == 0,"an unrelated person cannot be attached to these experiences");
            var broken = new Reviewer(Crossing,fault:"invalid");
            var interrupted = await ReadAsync("invalid",broken);
            await ReadAsync("invalid",broken);
            Check.That(broken is { Proposals:1, Reviews:1 } && interrupted.Literary!.Outlook is { Incomplete:1, Arcs.Count:0 },
                "a missing independent verdict never marks a review complete and reopening avoids extra calls");
            using var cancel = new CancellationTokenSource();
            await Check.ThrowsAsync<OperationCanceledException>(() => ReadAsync("paused",new Reviewer(Crossing,cancel:cancel),cancel.Token),
                "cancellation of the independent check propagates");
            var resumed = new Reviewer(Crossing);
            await ReadAsync("paused",resumed);
            Check.That(resumed is { Proposals:0, Reviews:1 },"only the interrupted independent reading needs another call");

            void Reject(OutlookArc altered)
            {
                var study = outlook with { Arcs=[altered] };
                var hash = ManuscriptCast.Hash(new { sourceHash=source.Sha256,study.Version,study.Considered,study.Incomplete,study.Arcs });
                var invalid = draft with { Literary=draft.Literary! with { Outlook=study with { EvidenceHash=hash } } };
                Check.That(CharacterStudies.Problems(invalid,source).Count != 0,"reject unsupported source, role or chronology");
            }
            Reject(arc with { Points=arc.Points.Reverse().ToArray() });
            Reject(arc with { Points=[arc.Points[0]] });
            Reject(arc with { ActorId="another-role" });
            Reject(arc with { Dimension="invented" });
            Reject(arc with { Points=[arc.Points[0] with { Cue=Crossing[2].Cue },..arc.Points.Skip(1)] });
            Reject(arc with { Points=[arc.Points[0] with { Delta=7 },..arc.Points.Skip(1)] });
            var stale = draft with { Literary=draft.Literary! with { Outlook=outlook with { EvidenceHash="old" } } };
            Check.That(CharacterStudies.Problems(stale,source).Count != 0,"a changed study cannot be published without review");
            await PublishAsync(root.FullName,draft,source,arc);
            await CheckCastEvidenceAsync(root.FullName,input,source,arc.ActorId);
            foreach (var lines in new[] { Council,Quarry })
            {
                var (otherSource,other) = Book(lines);
                var study = await CharacterStudies.EnrichAsync(other,otherSource,new Reviewer(lines),
                    Path.Combine(root.FullName,lines[0].Actor),null,default);
                var found = study.Literary!.Outlook!.Arcs;
                Check.That(found.Sum(a => a.Points.Count) == lines.Count(l => l.Kind != "unknown") &&
                    CharacterStudies.Problems(study,otherSource).Count == 0,
                    "independent subjects, actors and reversals remain distinct while coercion is excluded");
                if (lines == Council)
                    Check.That(found.Single(a => a.Dimension == "loyalty").TowardId ==
                        study.Cast.Single(c => c.Name == "Leon").Id,"directed loyalty keeps its named counterpart");
            }
            Console.WriteLine("Passed outlook evidence, disagreement, withholding, directed changes, compilation and offline replay.");
        }
        finally { root.Delete(true); }
    }

    private static async Task CheckCastEvidenceAsync(string root,StudioDraft draft,ImportedBook source,string actor)
    {
        var reading = draft.Literary!;
        var last = reading.Observations[^1].Evidence;
        var earlier = reading with { Observations=reading.Observations.Take(4).ToArray(), EmptyWindows=1 };
        var input = draft with
        {
            Literary=earlier,
            Cast=draft.Cast.Select(p => p.Id == actor ? p with { CastObservations=[last] } : p).ToList()
        };
        var studied = await CharacterStudies.EnrichAsync(input,source,new Reviewer(Crossing),
            Path.Combine(root,"cast-only"),null,default);
        Check.That(studied.Literary!.Outlook!.Arcs.Single().Points.Last().Evidence == last &&
            studied.Literary.Observations.Count == 4 && CharacterStudies.Problems(studied,source).Count == 0,
            "a unique cast citation can establish a later change without manufacturing a first-pass observation");
        var missing = studied with { Cast=studied.Cast.Select(p => p with { CastObservations=[] }).ToList() };
        Check.That(CharacterStudies.Problems(missing,source).Count > 0,"removing the sole original citation invalidates the study");
        var unassigned = studied with { Literary=studied.Literary with
            { Observations=[.. earlier.Observations,reading.Observations[^1] with { Observer=null }] } };
        Check.That(CharacterStudies.Problems(unassigned,source).Count > 0,
            "a cast citation cannot override a passage already read with uncertain attribution");
    }

    private static async Task PublishAsync(string root,StudioDraft draft,ImportedBook source,OutlookArc arc)
    {
        var scenes = draft.Scenes.Where(s => s.Viewpoint == FullBookCompiler.BaselineId).ToList();
        foreach (var (i,line) in Crossing.Index())
        {
            int chapter = i+1;
            var evidence = new StudioEvidence($"p{chapter}",line.Text);
            scenes.Add(new(chapter*100+1,chapter,arc.ActorId,$"Day {chapter}","Boat shed",line.Text,
                [],[],[evidence],[],[new("Continue as Romi","The moment passes.","",null,null,"","")])
                { SourceContext=line.Text });
        }
        var roles = draft with { Scenes=scenes };
        string directory = Path.Combine(root,"edition");
        EditionCompiler.Write(directory,"channel","1.0","The crossing","Writer",roles,source,[arc.ActorId]);
        var published = new BookCatalog(directory).Current("channel");
        var book = published.Book;
        var rows = book.Scenes.SelectMany(s => s.Perspectives).ToArray();
        Check.That(book.FormatVersion == BookEdition.OutlookFormat && rows.Length == 4 &&
            rows.All(p => p.Topic == arc.Topic && PerspectiveEvidence.Outlook(p.Kind)) &&
            !book.Scenes.Any(s => s.ViewpointId == FullBookCompiler.BaselineId && s.Perspectives.Count != 0),
            "publish only role-local outlook changes");
        var bytes = File.ReadAllBytes(Path.Combine(directory,"book.json"));
        var data = JsonNode.Parse(bytes)!.AsObject();
        Check.That(!data.ToString().Contains("Private evaluation") && !data.ToString().Contains("evidenceHash"),
            "private assessments never enter the reader package");
        var world = File.ReadAllBytes(Path.Combine(directory,"world.json"));
        data["formatVersion"] = BookEdition.InfluenceFormat;
        Check.Throws<BookValidationException>(() => StoryPackage.Load(JsonSerializer.SerializeToUtf8Bytes(data),world),
            "older formats cannot silently accept new observations");
        var saved = PreviewNavigation.Open(published,published.StartReading("as-"+arc.ActorId));
        for (int chapter=1;chapter<5;chapter++)
        {
            var next = StoryEngine.Available(book,saved.State).Single(ReadingControls.Continue);
            saved = await PreviewNavigation.AdvanceAsync(published,saved,next.Id,null,() => null);
        }
        saved=JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(saved))!;
        var visible = PerspectiveTimeline.Review(published,saved).Outlook;
        Check.That(visible.Count == 1,"confirmed changes survive the route and a reload");
        var reopened = PerspectiveEvaluation.ReadDraft(File.ReadAllBytes(Path.Combine(directory,"authoring","adaptation.json")),source);
        Check.That(CharacterStudies.Problems(reopened,source).Count == 0 &&
            reopened.Literary!.Outlook!.Arcs.Single().Points.SequenceEqual(arc.Points),
            "the private study reopens against the original source");

        var practice = new DevelopmentTrack("practice","confidence","Needs support.","Steers alone.")
            { Initial=0,Threshold=2, Experiences=[new("Continue as Romi",1)] };
        var first = scenes.Find(s => s.Viewpoint == arc.ActorId && s.Chapter == 1)!;
        var linked = first with { World=new() { Development=[new(practice,"source",first.Evidence.Single())] } };
        var changed = roles with { Scenes=[linked] };
        var result = EditionCompiler.PerspectiveBindings(changed,[arc.ActorId],roles.Cast.ToDictionary(c => c.Id));
        Check.That(result.Values.Single().Single().ExperienceKey == "practice","match a local action using the very same citation");
        var linkedFolder = Path.Combine(root,"practice");
        EditionCompiler.Write(linkedFolder,"channel","1.1","The crossing","Writer",
            roles with { Scenes=scenes.Select(s => s == first ? linked : s).ToList() },source,[arc.ActorId]);
        var alternate = new BookCatalog(linkedFolder).Current("channel");
        var start = PreviewNavigation.Open(alternate,alternate.StartReading("as-"+arc.ActorId));
        Check.That(alternate.Scene(start.State.SceneId).Perspectives.Single().ExperienceKey == "practice" &&
            PerspectiveTimeline.Review(alternate,start).Outlook.Count == 0,"a linked observation requires the actual practice");
        var practiceId = StoryEngine.Available(alternate.Book,start.State).Single(ReadingControls.Continue).Id;
        var advanced = await PreviewNavigation.AdvanceAsync(alternate,start,practiceId,null,() => null);
        Check.That(PerspectiveTimeline.Review(alternate,advanced).Outlook.Count == 1,
            "a published action and its matching receipt allow the cited change");
        var guest = roles.Cast.Single(c => c.Id == arc.ActorId);
        var host = guest with { Id="visitor",Name="Kara",Study=null,CastObservations=[] };
        var shared = linked with { Viewpoint=host.Id,Present=[guest.Id],
            World=new() { Development=[new(practice with { ActorId=guest.Id },"source",first.Evidence.Single())] } };
        var encounter = roles with { Cast=[..roles.Cast,host],Scenes=[shared] };
        var visiting = EditionCompiler.PerspectiveBindings(encounter,[host.Id],encounter.Cast.ToDictionary(c => c.Id));
        Check.That(visiting.Values.Single().Single() is { ExperienceKey:"practice",ParticipantId:var who } &&
            who == guest.Id,"a shared action binds to the named participant's own change");
        Check.That(EditionCompiler.PerspectiveBindings(encounter with { Scenes=[shared with { World=null }] },
            [host.Id],encounter.Cast.ToDictionary(c => c.Id)).Count == 0,"presence alone grants no companion change");
        var edited = roles with { Scenes=[first with { Passage="The boat rests." }] };
        Check.That(EditionCompiler.PerspectiveBindings(edited,[arc.ActorId],roles.Cast.ToDictionary(c => c.Id)).Count == 0,
            "a changed passage loses its outlook entry");
    }
}
