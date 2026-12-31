using Numa.Core;

namespace Numa.Web.Services;

// Bootstrap the ordinary learning task from public editorial assignments.
// No synthetic readings, private uploads or inferred take choices.
public interface IFoleyExampleStore
{
    Task<bool> HasFoleyExamplesAsync(CancellationToken token);
    Task SeedFoleyExamplesAsync(IReadOnlyList<byte[]> batches,CancellationToken token);
}

internal static class FoleyExamples
{
    internal static async Task SeedAsync(BookCatalog catalog,IFoleyPreparationStore sheets,
        IFoleyExampleStore store,ListeningLibrary library,CancellationToken token)
    {
        if (await store.HasFoleyExamplesAsync(token)) return;
        var examples=new List<byte[]>();
        foreach(var book in catalog.Latest.Where(b=>b.UploadStatus==null && !b.Metadata.Unlisted).Take(12))
        {
            token.ThrowIfCancellationRequested();
            var inventory=await sheets.InventoryAsync(book,token);
            foreach (var group in inventory.Existing.Where(e=>e.Parts is [{Mode:null}]).GroupBy(e=>e.SceneId))
            {
                if (book.Book.FindScene(group.Key) is not {Ending:false,PassageSounds.Count:>0} scene ||
                    !WorldRules.CanSense(scene,scene.ViewpointId,"hearing")) continue;
                var approved=group.ToDictionary(e=>e.Key,e=>e.Parts[0].RecordingId);
                var prior=new Dictionary<string,int>(StringComparer.Ordinal);
                foreach(var sound in scene.PassageSounds.OrderBy(e=>e.Start))
                {
                    token.ThrowIfCancellationRequested();
                    var key=$"{sound.Cue}:{sound.Start}";
                    if (!approved.TryGetValue(key,out var clip) || sound.Cue=="custom" ||
                        scene.OmittedSounds?.Contains((sound.Cue,sound.Start))==true ||
                        book.Book.SoundFile(sound.Cue,scene.Chapter)!=null ||
                        SoundDirector.UnheardAction(scene.Passage,sound.Start,sound.Length)) continue;
                    var text=SoundDirector.ContactEvidence(sound.Cue,sound.Design?.Description,scene.Passage,
                        sound.Start,sound.Start+sound.Length,0,scene.Passage.Length);
                    var anchor=new SoundAnchor(key,sound.Cue,0,text,sound.Design);
                    var need=SoundDirector.TakeRequest(scene.Id,anchor);
                    if (need is not { Loop:false,Voice:null,Performer:null }) continue;
                    var candidates=library.Shortlist(need,anchor);
                    if (candidates.Length<2 || !candidates.Any(c=>c.Id==clip)) continue;
                    var batch=FoleyPreferences.Example(need,candidates,prior,clip);
                    examples.Add(PredictionFiles.EncodeBatch(batch));
                    prior[clip]=prior.GetValueOrDefault(clip)+1;
                    if (examples.Count==IPredictionStore.ReservedPerTask) break;
                }
                if (examples.Count==IPredictionStore.ReservedPerTask) break;
            }
            if (examples.Count==IPredictionStore.ReservedPerTask) break;
        }
        if (examples.Count>0) await store.SeedFoleyExamplesAsync(examples,token);
    }
}
