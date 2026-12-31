using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

// Verify authored positions against the selected edition without using an
// account, a provider, a live database or a saved reading.
internal static class SoundSheetPlaybackChecks
{
    internal static async Task RunAsync(string directory,string path)
    {
        var book = BookCatalog.LoadEditionFolder(directory).Edition;
        var sheet = await SoundPerformanceSheet.ReadAsync(path,default);
        sheet.Validate(book);
        var offline = new Offline(sheet);
        using var director = new SoundDirector();
        using var library = new OpenSoundLibrary(offline,enabled:false,atmosphereDiscovery:false);
        using var settings = new ConfigurationManager();
        using var effects = new ContextSoundEffects(offline,settings,
            new TestTaskSettings(new Dictionary<StoryTask,ModelTaskSettings>()),offline,new TestSoundBudget());
        var planner = new SoundEnrichment(director,library,effects,offline,offline,offline);
        var played = 0;
        var maskedRooms = 0;
        var overlaps = 0;
        var missed = new List<string>();
        foreach (var group in sheet.Events.GroupBy(e=>e.SceneId))
        {
            var scene = book.Scene(group.Key);
            var initial = book.StartReading(PovChoices.PickerScenario(book.Book)) with { SceneId=scene.Id };
            var reading = PreviewNavigation.Open(book,initial);
            var text = reading.Moments[^1].Text;
            var segments = SourceReading.Segments(book,reading,PassageLayout.Current(book.Book,reading));
            int WordAt(int i) => Regex.Count(text.AsSpan(0,Math.Clamp(i,0,text.Length)),@"\S+");
            async Task<SoundPlaylist> Page(int start,int end)
            {
                var part = segments.Skip(1).Count(s=>s.Blocks.Count>0 && s.Blocks[0].WordStart<=start);
                var frame = SoundFrame.FromReading(book,reading,start,end,part);
                return await planner.PlanAsync("baseline",frame,book.Digest,true,()=>throw new NotSupportedException(),
                    cue=>book.Book.SoundFile(cue,scene.Chapter),name=>name,default);
            }
            foreach (var entry in group)
            {
                var key = entry.Key.Split(':');
                var from = int.Parse(key[1]);
                var size = key.Length==3 ? int.Parse(key[2]) :
                    scene.PassageSounds!.First(s=>s.Cue==key[0] && s.Start==from).Length;
                var expectedKey=entry.Key;
                var moment=reading.Moments[^1];
                if (moment.Narration is { } excerpt && moment.SourceOffset is { } origin &&
                    scene.SourceEntryOffset is { } focus)
                {
                    var inChapter=focus+from;
                    var anchor=book.Scene(excerpt.SceneId).PassageSounds?.FirstOrDefault(c=>c.Cue==key[0] &&
                        c.Start<inChapter+size && inChapter<c.Start+c.Length);
                    from=(anchor?.Start ?? inChapter)-origin+excerpt.PrefixLength;
                    if (anchor is not null)
                    {
                        size=anchor.Length;
                        expectedKey=$"{anchor.Cue}:{anchor.Start}";
                    }
                }
                var first = WordAt(from);
                var end = WordAt(from+size);
                var plan = await Page(first,end);
                // Inferred anchors can shorten a three-field span to cue:offset.
                // Linked viewpoints can also relocate that span into the chapter.
                var recordings=entry.Parts.Select(p=>SoundClip.PlaybackUrl(p.RecordingId)).ToArray();
                var selected = plan.Layers.FirstOrDefault(l=>l.Key==expectedKey && l.Performance is not null)
                    ?? plan.Layers.FirstOrDefault(l=>l.Word==end-1 && l.Performance is not null &&
                        l.Performance.Select(p=>p.File).SequenceEqual(recordings));
                if (selected is not null)
                {
                    var parts=selected.Performance!;
                    Check.That(parts.Select(p=>p.File).SequenceEqual(recordings),
                        "the exact recording sequence is preserved");
                    if (parts.DistinctBy(p=>p.Track).Count()>1) overlaps++;
                    if (first>0)
                    {
                        var before = await Page(Math.Max(0,first-10),first);
                        Check.That(!before.Layers.Any(l=>l.Key==selected.Key && l.Performance is not null),
                            "no movement before its visible words");
                    }
                    played++;
                }
                else if (entry.Parts[0].Mode is "loop" or "stop" && plan.Layers.Any(l=>
                    l.Key==AuthoredSoundPage.BackgroundKey &&
                    (l.Word==end-1 && l.Files.Contains(recordings[0]) ||
                    l.Switches?.Any(s=>s.Word==end-1 && (entry.Parts[0].Mode=="stop" ?
                        s.Files.Length==0 : s.Files.Contains(recordings[0])))==true))) played++;
                else if (plan.Layers.Any(l=>l.Files.Contains(recordings[0]))) played++;
                else if (key[0]=="room" && !plan.Layers.Any(l=>l.Key=="room") &&
                    plan.Layers.Any(l=>l.Kind=="background" && l.Key is "ventilation" or "rain" or "wind" or "thunderroll"))
                    maskedRooms++;
                else
                {
                    var part = segments.Skip(1).Count(s=>s.Blocks.Count>0 && s.Blocks[0].WordStart<=first);
                    var frame = SoundFrame.FromReading(book,reading,first,end,part);
                    missed.Add($"{scene.Id} {entry.Key} at words {first}-{end}, anchors " +
                        $"{string.Join(',',frame.Anchors.Select(a=>a.Key))}, layers {string.Join(',',plan.Layers.Select(l=>l.Key))}");
                }
            }
        }
        Console.WriteLine($"{book.Book.Title} {book.Book.Edition} · {played}/{sheet.Events.Length} visible cues, " +
            $"{maskedRooms} room tones superseded by active ambience, {overlaps} multi-track performances");
        foreach (var issue in missed) Console.WriteLine($"Not heard on selected page: {issue}");
        Check.That(played>0 && missed.Count==0 && overlaps==sheet.Events.Count(e=>e.Parts.DistinctBy(p=>p.Track).Count()>1),
            "all eligible performances reach the reader");
    }

    internal sealed class Offline(SoundPerformanceSheet sheet) : ISoundPerformanceStore,IHttpClientFactory,
        IHostApplicationLifetime,IGeneratedSoundCache,IReadingSoundPlanCache
    {
        public CancellationToken ApplicationStarted => default;
        public CancellationToken ApplicationStopping => default;
        public CancellationToken ApplicationStopped => default;
        public void StopApplication() => throw new NotSupportedException();
        public HttpClient CreateClient(string name) => throw new NotSupportedException();
        public Task<IReadOnlyList<SoundPerformance>> PerformancesAsync(string digest,string sceneId,CancellationToken token) =>
            Task.FromResult<IReadOnlyList<SoundPerformance>>(sheet.Events.Where(e=>e.SceneId==sceneId && digest==sheet.Digest).ToArray());
        public Task<byte[]?> ResolveSoundAsync(byte[] context,string prompt,Func<string,CancellationToken,Task<GeneratedSound?>>? create,
            CancellationToken token,SoundFormat? format=null) => throw new NotSupportedException();
        public Task<byte[]?> SoundAsync(byte[] hash,CancellationToken token) => throw new NotSupportedException();
        public Task<SoundPlaylist?> FindSoundPlanAsync(byte[] key,CancellationToken token) => throw new NotSupportedException();
        public Task<SoundPlaylist> SaveSoundPlanAsync(byte[] key,SoundPlaylist plan,CancellationToken token) => throw new NotSupportedException();
    }
}
