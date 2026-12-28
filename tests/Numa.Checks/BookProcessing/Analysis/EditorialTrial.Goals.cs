using Numa.BookStudio;
using Numa.Core;
using System.Text.Json;

namespace Numa.Checks;

internal static partial class EditorialTrial
{
    // Concentrate on the two decisions. Discover the cast and the local
    // speakers from the text. No hand-picked roles, goals or responses.
    internal static async Task GoalTrialAsync(string file,string output,bool ambitions=false,bool groups=false,
        bool direction=false,bool specialists=false)
    {
        var source=await ManuscriptImporter.ImportAsync(Path.GetFullPath(file),default,false);
        var directory=Directory.CreateDirectory(Path.Combine(output,source.Sha256)).FullName;
        var files=new ReviewExchange(directory);
        var windows=StudioSource.Windows(source).Count();
        var literary=new LiteraryReading(1,source.Sha256,windows,windows,
            source.Chapters.SelectMany(c=>c.Paragraphs).Sum(p=>(long)p.Text.Length),[]) { EmptyWindows=windows };
        var request=new StudioRequest("Character trial","Independent manuscript","",[]);
        var temp=Directory.CreateTempSubdirectory("numa-goal-trial-");
        try
        {
            var cast=groups ? await ManuscriptCast.ReadAsync(source,null,files,temp.FullName) : null;
            if (files.Pending>0)
            {
                Console.WriteLine($"{source.FileName} · {files.Pending} cast requests pending.");
                return;
            }
            var draft=FullBookCompiler.CreateDraft(source,request,analysis:cast) with { Literary=literary };
            var roles=draft.Scenes.Where(s=>s.Viewpoint!=FullBookCompiler.BaselineId)
                .Select(s=>s.Viewpoint).Distinct().ToArray();
            if (specialists)
            {
                var contacts=draft.Scenes.Where(s=>s.Viewpoint!=FullBookCompiler.BaselineId)
                    .SelectMany(s=>s.Participants.Select(p=>new {s.Viewpoint,s.Order,s.Chapter,p.PersonId,
                        p.CanConverse,p.HearsSpeech,available=SpecialistPlay.CanAnswer(s,p.PersonId)})).ToArray();
                var models=new EditorialModels(files,files) { Specialist=new(files,"separate reader",0.02m,0.01m) };
                var examined=await LiterarySpecialists.PrepareAsync(draft,source,roles,models,temp.FullName,null,default);
                Console.WriteLine($"{source.FileName} · {source.Chapters.Count} chapters · {roles.Length} roles · " +
                    $"{examined.Specialists?.Readings ?? 0} readings · {files.Pending} pending.");
                if (files.Pending>0) return;
                var original=EditionCompiler.Rehearse(draft,source,roles);
                var edition=EditionCompiler.Rehearse(examined,source,roles);
                var before=await EditionBenchmark.MeasureAsync(original);
                var after=await EditionBenchmark.MeasureAsync(edition);
                var changes=examined.Specialists?.Findings.Where(f=>SpecialistPlay.Applied(edition,examined,f))
                    .Select(f=>CompareReplies(original,edition,examined,f)).ToArray() ?? [];
                await File.WriteAllBytesAsync(Path.Combine(directory,"readings.json"),
                    JsonSerializer.SerializeToUtf8Bytes(new {version=1,source.Sha256,chapters=source.Chapters.Count,
                        roles=roles.Length,contacts,study=examined.Specialists,applied=changes.Length,changes,before,after},
                        JsonSerializerOptions.Web));
                Console.WriteLine($"Changed replies in play: {changes.Length}.");
                return;
            }
            if (direction)
            {
                var inspected=await LiteraryDirection.PrepareAsync(draft,source,files,temp.FullName,null,default);
                var assessment=inspected.Direction;
                Console.WriteLine($"{source.FileName} · {source.Chapters.Count} chapters · {roles.Length} roles · " +
                    $"{assessment?.Targets.Count ?? 0} comparisons · {files.Pending} pending.");
                if (files.Pending!=0) return;
                var examined=await ConsequenceEditing.ImproveAsync(inspected,source,roles,files,temp.FullName,null,default);
                if (files.Pending!=0) return;
                var outcome=new {version=1,source.Sha256,chapters=source.Chapters.Count,roles=roles.Length,
                    assessment,decisions=examined.DecisionReview};
                await File.WriteAllBytesAsync(Path.Combine(directory,"direction.json"),
                    JsonSerializer.SerializeToUtf8Bytes(outcome,JsonSerializerOptions.Web));
                Console.WriteLine($"{assessment?.Reviewed ?? 0} reviewed, " +
                    $"{assessment?.Findings.Count(f=>f.Decision=="supported") ?? 0} supported, " +
                    $"{examined.DecisionReview?.Verified.Count ?? 0} verified repairs.");
                return;
            }
            if (groups)
            {
                var examined=await GroupReview.PrepareAsync(draft,source,files,temp.FullName,null,default);
                var network=CastNetwork.Build(examined,source);
                Console.WriteLine($"{source.FileName} · {network.Chapters} chapters · {network.Roles} named roles · " +
                    $"{network.RecurringRoles} recurring · {network.PairCount} pairs · {files.Pending} pending.");
                if (files.Pending!=0) return;
                var outcome=new {version=1,source.Sha256,network.Chapters,network.Roles,network.RecurringRoles,
                    network.PairCount,network.GroupCount,network.Gaps,network.Priorities,groups=network.ReviewedGroups};
                await File.WriteAllBytesAsync(Path.Combine(directory,"groups.json"),
                    JsonSerializer.SerializeToUtf8Bytes(outcome,JsonSerializerOptions.Web));
                Console.WriteLine(network.ReviewedGroups is {} link
                    ? $"Reviewed {link.First.Name} and {link.Second.Name}, {link.Relation}, chapters {link.EarlierChapter} to {link.LaterChapter}."
                    : "No group relationship approved.");
                return;
            }
            var prepared=ambitions ?
                await AmbitionReview.PrepareAsync(draft,source,roles,files,temp.FullName,null,default) :
                await InitiativeReview.EnrichAsync(draft,source,files,temp.FullName,null,default);
            var active=draft.Scenes.Count(s=>s.Participants.Count(p=>ambitions?p.ObservesActions:p.CanConverse)>=2);
            Console.WriteLine($"{source.FileName} · {source.Chapters.Count} chapters · {roles.Length} roles · {active} group scenes · {files.Pending} pending.");
            if (files.Pending>0) return;
            var target=Path.Combine(temp.FullName,"edition");
            EditionCompiler.Write(target,"goals","1.0",request.Title,request.Author,prepared,source,roles);
            var package=StoryPackage.Load(target);
            var report=await EditionPlaytest.RunAsync(package,prepared,source:source);
            var value=new {version=1,source.Sha256,chapters=source.Chapters.Count,roles=roles.Length,
                sites=draft.Scenes.Where(s=>s.Viewpoint!=FullBookCompiler.BaselineId)
                    .Select(s=>new {s.Chapter,s.Viewpoint,s.Passage,s.Present,s.Location,s.PlaceId,
                        participants=s.Participants.Where(p=>ambitions?p.ObservesActions:p.CanConverse)
                        .Select(p=>p.PersonId)}),
                prepared.Initiatives,revisits=report.Requests?.Revisits,
                ambitions=prepared.Ambitions,coverage=report.Ambitions };
            await File.WriteAllBytesAsync(Path.Combine(directory,"result.json"),
                JsonSerializer.SerializeToUtf8Bytes(value,JsonSerializerOptions.Web));
            Console.WriteLine(JsonSerializer.Serialize<object?>(ambitions ? report.Ambitions :
                report.Requests?.Revisits,JsonSerializerOptions.Web));
        }
        finally { temp.Delete(true); }
    }

    // Replay the ordinary edition's approach in both books. Report what
    // the reader can actually see after restoring each saved exchange.
    private static object CompareReplies(StoryPackage ordinary,StoryPackage reviewed,StudioDraft draft,SpecialistFinding finding)
    {
        int position=draft.Scenes.Count(s=>s.Viewpoint==finding.Viewpoint && s.Order<finding.Order);
        var scene=ordinary.Book.FindScene(EditionCompiler.RouteSceneId(finding.Viewpoint,position))!;
        foreach (var visit in new AgencyPlaytest(ordinary).HistoryVisits(scene,default).Take(2))
        foreach (var option in StoryEngine.Available(ordinary.Book,visit).Where(a=>a.Interaction?.Target==finding.Participant))
        {
            if (!StoryEngine.Available(reviewed.Book,visit).Any(a=>a.Id==option.Id && a.Label==option.Label)) continue;
            var before=SocialDynamics.Transcript(EditionPlaytest.Restore(
                StoryEngine.Apply(ordinary.Book,EditionPlaytest.Restore(visit),option.Id)));
            var after=SocialDynamics.Transcript(EditionPlaytest.Restore(
                StoryEngine.Apply(reviewed.Book,EditionPlaytest.Restore(visit),option.Id)));
            if (after?.ActorId!=finding.Participant || after?.Detail==before?.Detail) continue;
            return new {finding.Chapter,option.Label,before=before?.Detail,after=after!.Detail};
        }
        throw new InvalidDataException("A saved response change could not be reproduced.");
    }
}
