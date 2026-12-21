using Numa.Foley;

namespace Numa.Checks;

internal static class SoundVocabularyChecks
{
    internal static async Task RunAsync()
    {
        var root = Directory.CreateTempSubdirectory("numa-vocabulary-");
        try
        {
            void Write(string file, string json) =>
                File.WriteAllText(Path.Combine(root.FullName, file + ".vocabulary.json"), json);
            SoundVocabulary Load() => new(SoundData.Read<VocabularyDocument>("vocabulary", root.FullName));
            Write("02", """
                {"version":1,"catalogueTerms":["kalimba mbira"],"preferredLoops":["kalimba"],
                 "exclusions":["omit"],"resets":["except"]}
                """);
            Write("01", """
                {"version":1,"catalogueTerms":["kalimba lamellophone"],"sources":{"kalimba":"Thumb piano"},
                 "physicalTerms":["gourd gourds"],"stopwords":["please"]}
                """);
            var vocabulary = Load();
            Check.That(vocabulary.Alternatives["mbira"].SequenceEqual(["kalimba", "lamellophone", "mbira"]) &&
                vocabulary.PhysicalRoots["gourds"] == "gourd" && !vocabulary.PhysicalRoots.ContainsKey("mbira"),
                "ordered extensions preserve the separate physical and catalogue boundaries");
            var parsed = SoundSearch.Parse("please mbira omit rain, wind and thunder except gourds", vocabulary, null);
            Check.That(parsed.Select(t => (t.Word,t.Excluded)).SequenceEqual(
                [("mbira",false),("rain",true),("wind",true),("thunder",true),("gourds",false)]) &&
                vocabulary.ExclusionPattern.Contains("omit"), "custom exclusions retain comma lists through a reset");
            Check.That(SoundSearch.Terms("High-heeled footsteps without rain, wind but with birds")
                .Select(t => (t.Word,t.Excluded)).SequenceEqual(
                    [("heeled",false),("footsteps",false),("rain",true),("wind",true),("birds",false)]),
                "default high heel handling and negative qualifiers");
            var fixtures = new Fixtures();
            var catalogue = new SoundCatalogue(fixtures,fixtures);
            var results = await catalogue.SuggestAsync("mbira and faint nyckelharpa omit rain, wind",false,vocabulary,default);
            Check.That(results.Select(r => r.Name).SequenceEqual(["Thumb piano","nyckelharpa"]) &&
                results[1].Clip.Id == "solo", "novel instruments can accompany a configured source without excluded sources");
            Check.That((await catalogue.SuggestAsync("quiet resonant nyckelharpa without rain",false,default))
                .Single().Clip.Id == "solo", "an unknown adjective never hides a new instrument");
            Write("03", """{"version":1,"catalogueTerms":["wind mbira"]}""");
            Check.Throws<InvalidDataException>(() => Load(), "ambiguous aliases cannot change an established group");
            Write("03", """{"version":1,"exclusions":["avoid|anything"]}""");
            Check.Throws<InvalidDataException>(() => Load(), "query operators are not valid vocabulary words");
            Write("03", """{"version":1,"settings":["unknown"]}""");
            Check.Throws<InvalidDataException>(() => Load(), "settings must refer to a declared source");
            Console.WriteLine("Passed vocabulary extension, local suggestion, exclusion and validation checks.");
        }
        finally { root.Delete(recursive: true); }
    }

    private sealed class Fixtures : ISoundCatalogueStore, ISoundRenderer
    {
        public bool Configured => false;
        public Task<IReadOnlyList<SoundClip>> ListClipsAsync(string search, bool approvedOnly, int offset,
            int take, CancellationToken token)
        {
            Check.That(approvedOnly && offset == 0 && take <= 24, "suggestions bound their approved search");
            SoundClip Clip(string id, string description) => new(id, description, 4, false, "local", true, DateTime.UnixEpoch);
            IReadOnlyList<SoundClip> clips = search switch
            {
                "mbira" => [Clip("keys", "Plucked kalimba")],
                "nyckelharpa" => [Clip("wet", "Nyckelharpa in rain"), Clip("solo", "Solo nyckelharpa without rain")],
                _ => []
            };
            return Task.FromResult(clips);
        }

        public Task<bool> SetKeywordsAsync(byte[] id, string keywords, CancellationToken token) => throw new NotSupportedException();
        public Task<bool> ApproveClipAsync(byte[] id, CancellationToken token) => throw new NotSupportedException();
        public Task<byte[]?> ApprovedAudioAsync(byte[] id, CancellationToken token) => throw new NotSupportedException();
        public Task<byte[]> PrepareAsync(string prompt, SoundFormat format, CancellationToken token, bool automatic = false) =>
            throw new NotSupportedException();
    }
}
