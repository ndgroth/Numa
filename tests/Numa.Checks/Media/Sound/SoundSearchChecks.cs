using System.Security.Cryptography;
using Numa.Web.Services;

namespace Numa.Checks;

// Use the checked edition's recording in the existing disposable catalogue.
internal static class SoundSearchChecks
{
    private static async Task CheckPlaybackPaletteAsync(PostgresReadingStore db,PublishedBook book,string walking,string candidate)
    {
        var root=Directory.CreateTempSubdirectory("numa-playback-check-");
        try
        {
            var manifest=new {version=1,bookId=book.Book.Id,roomToneDb=-7,recorded=new[]{"recordedtyping","ventilation"},
                replacements=new {heels=new[]{candidate,walking},room=new[]{walking}}};
            await File.WriteAllTextAsync(Path.Combine(root.FullName,book.Book.Id+".json"),
                System.Text.Json.JsonSerializer.Serialize(manifest));
            var palette=new FoleyPlaybackPalette(root.FullName,db,
                Microsoft.Extensions.Logging.Abstractions.NullLogger<FoleyPlaybackPalette>.Instance);
            var walk=SoundClip.PlaybackUrl(walking);
            const string air="/sound-library/atmoindoorair-1.mp3", heels="/sound-library/heels-1.mp3";
            var response=await palette.ApplyAsync(book.Book.Id,new([air],[heels])
            {
                Layers=[
                    new("heels",[heels],"effect","random",1,true){Pulses=3,FallbackFiles=[air]},
                    new("room",["/sound-library/room-1.mp3"],"background","loop",1,true),
                    new("air",[air],"background","loop",1,true),
                    new("custom",["/sound-library/recordedtyping-1.mp3"],"effect","once",1,true),
                    new("ventilation",["/sound-library/ventilation-1.mp3"],"background","loop",.6,true),
                    new("heels:100",[heels],"effect","once",1,true)
                    {
                        Performance=[new(0,0,walk,.7,1,0,0,1,1,"marble")]
                    }
                ]
            },default);
            Check.That(response.Ambient.Length==0 && response.Effect.SequenceEqual([walk]) &&
                response.Layers.Count==4 && response.Layers[0] is {Repeat:"once",Pulses:1,FallbackFiles:null,Gain:1} &&
                Math.Abs(response.Layers[2].Gain-.6*Math.Pow(10,-7d/20))<1e-8 &&
                response.Layers[0].Files.SequenceEqual([walk]) && response.Layers[3] is {Files.Length:0, Performance.Length:1},
                "recording policy drops rejected and synthetic fallbacks and keeps an atomic staged performance");
        }
        finally {root.Delete(recursive:true);}
    }

    internal static async Task RunAsync(SoundCatalogue catalogue, PostgresReadingStore db, PublishedBook book, SoundClip take)
    {
        var audio = await catalogue.ApprovedAudioAsync(take.Id, default);
        async Task<string> AddAsync(string prompt, bool approve = true)
        {
            var id = await db.ResolveSoundAsync(RandomNumberGenerator.GetBytes(32), prompt,
                (_, _) => Task.FromResult<GeneratedSound?>(new(take.Model, audio)), default, new(4, false));
            var key = Convert.ToHexStringLower(id ?? throw new InvalidOperationException("Missing test audio."));
            await catalogue.SetKeywordsAsync(key, "  rehearsal   stairway\n", default);
            if (approve) await catalogue.ApproveAsync(key, default);
            return key;
        }

        var first = await AddAsync("Slow heels crossing marble. No thunder, no people.");
        var second = await AddAsync("Measured stilettos on stone with thunder and people.");
        var candidate = await AddAsync("Two women laughing beside a staircase.", false);
        await CheckPlaybackPaletteAsync(db,book,first,candidate);
        const string query = "rehearsal slow marble heels";
        var matches = await catalogue.ListAsync(query, true, 0, 10, default);
        Check.That(matches.Select(clip => clip.Id).SequenceEqual([first, second]) &&
            matches[0].Keywords == "rehearsal stairway", "direct words outrank cadence, surface and shoe synonyms");
        Check.That((await catalogue.ListAsync("rehearsal thunder", true, 0, 10, default)).Single().Id == second &&
            (await catalogue.ListAsync("rehearsal no people", true, 0, 10, default)).Single().Id == first &&
            (await catalogue.ListAsync("no thunder", true, 0, 10, default)).Any(clip => clip.Id == first),
            "negative sound directions cannot advertise an audible source");
        Check.That((await catalogue.ListAsync("rehearsal laughter", false, 0, 10, default)).Single().Id == candidate &&
            (await catalogue.ListAsync("rehearsal laughter", true, 0, 10, default)).Count == 0,
            "search expands vocal terms without bypassing approval");
        Check.That(await db.ResolveSoundAsync(RandomNumberGenerator.GetBytes(32), query, null, default, new(4,false)) is null,
            "search similarity never substitutes a clip for an exact match");
        var rain=await AddAsync("Soft rain against a closed window. No voices, wind or thunder.");
        var storm=await AddAsync("A distant thunder roll. No voices, rain or other sounds.");
        var layers=await catalogue.SuggestAsync("Slow heels on marble, soft rain on glass and distant thunder.",false,default);
        Check.That(layers.Select(l=>l.Clip.Id).SequenceEqual([first,rain,storm]) &&
            (await catalogue.ListAsync("rehearsal rain",true,0,10,default)).Single().Id==rain,
            "a sound brief keeps surfaces and distance with the correct source, excluding negated lists");
        Check.That((await catalogue.SuggestAsync("Soft rain without thunder",true,default)).Single().Clip.Id==rain,
            "explicit exclusions do not create extra layers");
        var wood=await AddAsync("Brisk heels on polished hardwood.");
        Check.That((await catalogue.SuggestAsync("Slow heels on marble and brisk heels on wood",false,default))
            .Select(layer=>layer.Clip.Id).SequenceEqual([first,wood]),
            "independent walkers retain the floor and pace from their own clause");

        var local = new LocalRanking();
        var ranked = new SoundCatalogue(local, db, local);
        Check.That((await ranked.ListAsync(query, true, 0, 1, default, semantic:true)).Single().Id == second &&
            (await ranked.ListAsync(query, true, 1, 1, default, semantic:true)).Single().Id == first &&
            (await ranked.ListAsync(first, true, 0, 1, default, semantic:true)).Single().Id == first && local.Calls == 2,
            "local ordering is applied before pagination, never on a recording ID");
        local.Offline = true;
        Check.That((await ranked.ListAsync(query, true, 0, 10, default, semantic:true)).SequenceEqual(matches),
            "keyword order survives a local ranking outage");
        await Check.ThrowsAsync<InvalidOperationException>(() => catalogue.SetKeywordsAsync(first, new string('a',241), default),
            "oversized labels are rejected");
        await catalogue.SetKeywordsAsync(first, null, default);
        Check.That((await catalogue.ListAsync(query, true, 0, 10, default)).Single().Id == second &&
            (await catalogue.ListAsync(first, true, 0, 1, default)).Single().Prompt == matches[0].Prompt,
            "clearing keywords updates search without changing the saved rendering prompt");
        Console.WriteLine($"Passed {book.Book.Title} Foley search, labels, exclusions and local ranking fallback.");
    }

    private sealed class LocalRanking : ITextRanker, ISoundRenderer
    {
        public bool Configured => false;
        public bool Offline { get; set; }
        public int Calls { get; private set; }
        public Task<byte[]> PrepareAsync(string prompt, SoundFormat format, CancellationToken token,bool automatic=false) =>
            throw new InvalidOperationException("Searching must not generate audio.");
        public Task<IReadOnlyList<int>> RankAsync(string request, IReadOnlyList<string> candidates, int limit,
            CancellationToken cancellationToken = default)
        {
            Calls++;
            if (Offline) throw new TimeoutException();
            return Task.FromResult<IReadOnlyList<int>>(Enumerable.Range(0, candidates.Count).Reverse().Take(limit).ToArray());
        }
    }
}
