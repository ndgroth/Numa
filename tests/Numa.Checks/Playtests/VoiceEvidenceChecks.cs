using System.Text.Json;
using Numa.Core;

namespace Numa.Checks;

// Compare the evidence actually available at dialogue sites with main-text
// coverage. No quotation, name, character ID or passage is exported.
internal sealed class VoiceEvidenceChecks(BookEdition book)
{
    private readonly Dictionary<string, int> speakers = [];
    private readonly List<object> observations = [];
    private readonly ILookup<string, int> attributed =
        (from scene in book.Scenes where scene.ViewpointId == "source-narrator" && scene.HistoryScope == null
         from example in book.BehaviorPatterns[(scene.Id, null)]
         where example.Public && example.Kind is "speech" or "reply" or "question"
         select (example.ActorId, scene.Chapter)).ToLookup(a => a.ActorId, a => a.Chapter);

    internal void Record(Scene scene, Reading state, ScenePerson partner)
    {
        if (partner.LocalAddress || partner.Masked) return;
        var owners = book.ProfileIdentities.At(partner.Id, null, scene.Chapter);
        if (owners.Unassigned != null) return;
        string who = owners.Actor ?? partner.Id;
        if (!speakers.TryGetValue(who, out int id)) speakers[who] = id = speakers.Count + 1;
        var voice = ProfileTimeline.Voice(book, state, partner.Id, scene.ViewpointId);
        var personal = ProfileTimeline.Voice(book, state, partner.Id);
        var portions = attributed[who];
        var register = book.Register.Prior(who, scene.Chapter);
        observations.Add(new
        {
            id, scene.Chapter, Lines = register?.Lines, Length = register?.Length,
            rates = register == null ? null : Enum.GetValues<SpeechHabit>().Skip(1)
                .ToDictionary(k => k.ToString(), k => register.Rate(k)),
            mainText = portions.Count(), passed = portions.Count(n => n < scene.Chapter),
            inPair = voice.SpeechSamples, inReading = personal.SpeechSamples, personal.TypicalWords, personal.QuestionPercent,
            personal.Directives, personal.FormalAddressPercent, voice.QualificationPercent
        });
    }

    internal Task Save(string path, CancellationToken token) =>
        File.WriteAllTextAsync(Path.ChangeExtension(path, ".evidence.json"),
            JsonSerializer.Serialize(new { version = 1, book.Edition, observations }), token);
}
