using System.Text.Json;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class WriterContextChecks
{
    private const string Partner = "k8";
    private const string Cue = "Short words with a long pause.";
    private const string Shared = "The last boat leaves in four minutes.";
    private const string Private = "The spare key is under the telescope.";
    private const string Hidden = "The pilot intends to sell the charts.";
    private const string Opening = "Nell waited beside the mast. Ivo usually waits before answering.";

    private static PublishedBook Edition(bool period = false)
    {
        var book = new BookEdition
        {
            Id = "soundings", Edition = "1.0", FormatVersion = period ? BookEdition.DeliberationFormat : 25,
            Title = "Soundings", Author = "Writer", Description = "A return voyage.", Cover = "cover.png",
            StartScene = "u3", Calendar = new() { FirstYear = 1890 },
            Characters = [new() { Id = "protagonist", Name = "Nell" },
                new() { Id = Partner, Name = "Ivo", ViewpointTraits = [Hidden] }],
            NarrativeStyle = new() { Perspective = "Third person", Tense = "Past", Tone = "Quiet" },
            IncidentalPolicy = new(),
            Facts = [
                new() { Id = "t2", Kind = "knowledge", Label = Shared, KnownTo = ["protagonist",Partner], ReaderVisible = true },
                new() { Id = "a1", Kind = "knowledge", Label = Private, KnownTo = ["protagonist"], ReaderVisible = true },
                new() { Id = "b9", Kind = "knowledge", Label = Hidden, KnownTo = [Partner], ReaderVisible = true }
            ],
            Scenarios = [new() { Id = "tide", Title = "Evening", Scene = "u3", StartMinute = 1153,
                InitialFacts = ["t2","a1","b9"] }],
            Scenes = [
                new() { Id = "u3", Chapter = 1, Title = "Departure", Location = "Pier", ViewpointName = "Nell",
                    Passage = Opening, World = new() { Body = new("x7","kneeling",2,4,[]) },
                    People = [new() { Id = Partner, Name = "Ivo", SubjectName = "Mate", CanConverse = true,
                        HearsSpeech = true, ObservesActions = false, SpeechCue = Cue }],
                    Actions = [new() { Id = "s4", Label = "Fold the map", Passage = "Nell folded the map.", To = "q7" }] },
                new() { Id = "q7", Chapter = 2, Title = "Landfall", Location = "Island",
                    ViewpointName = "Nell", Passage = "A white beacon came into view.", Ending = true }
            ],
            ConversationVoices = period ? [new(Partner,"protagonist",1,1,"u3",Opening,"probe",
                "No, mate. Wait.","Which buoy?","Keep your distance.","Ivo lifted a hand.",
                "Remember the other quay?","We can begin again.","mate",["Nell"])] : null
        };
        book.Validate();
        return new(book,new WorldGuide(),"fixture",new Dictionary<string,string>());
    }

    private sealed class Capture : IStoryProvider
    {
        public bool Enabled => true;
        internal List<JsonElement> Requests { get; } = [];
        public Task<JsonElement?> AskAsync(StoryTask task, string instruction, object input, int maxTokens,
            CancellationToken cancellationToken = default)
        {
            var data = JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
            Requests.Add(data);
            JsonElement? result = task == StoryTask.Reasoning ? JsonSerializer.SerializeToElement(new { approved = true }) :
                data.TryGetProperty("words",out _) ? JsonSerializer.SerializeToElement(new { reply = "Which light?" }) : null;
            return Task.FromResult(result);
        }
    }

    internal static async Task RunAsync()
    {
        var edition = Edition(period:true);
        var start = edition.StartReading("tide");
        var provider = new Capture();
        var writer = new StoryWriter(provider);
        var scene = edition.Scene(start.SceneId);
        await writer.NarrateAsync(edition,start,scene.Actions.Single(),null,"Unverified text.");
        var input = provider.Requests.Single();
        var focus = input.GetProperty("sceneFocus");
        var role = focus.GetProperty("otherVoices").EnumerateArray().Single();
        Check.That(role.GetProperty("name").GetString() == "Ivo" &&
            role.GetProperty("callsViewpoint").GetString() == "mate" &&
            role.GetProperty("speechCue").GetString() == Cue &&
            focus.GetProperty("body")[0].GetString() == "kneeling" &&
            focus.GetProperty("timeAndTasks").ToString().Contains("19:13") &&
            !input.GetProperty("context").ToString().Contains("kneeling") &&
            !new[]{Hidden,"other quay","white beacon","Unverified text","\"k8\""}.Any(input.ToString().Contains),
            "The composer gets the current public address, posture and story clock once without private lines or actor keys.");

        edition = Edition();
        start = edition.StartReading("tide");
        var first = CharacterDialogue.Speak(edition.Book,start,Partner,"I saw the red light.","I saw the bell.").State;
        first.CharacterMemories.Add(new("protagonist",Partner,"said-to","Do not repeat the cipher.",start.SceneId,
            first.Revision,"Ivo") { Confidential = true });
        const string question = "Which one did you see?";
        var heard = CharacterDialogue.Speak(edition.Book,first,Partner,question,null).State;
        provider.Requests.Clear();
        await writer.ReplyAsync(edition,heard,edition.Scene(heard.SceneId).People.Single(),question);
        Check.That(provider.Requests.Count == 2, "One draft and one review share the same listener evidence.");
        foreach (var request in provider.Requests)
        {
            var exchange = request.GetProperty("exchange");
            var memories = request.GetProperty("sharedMemories").EnumerateArray().Select(m => m.GetString()!).ToArray();
            Check.That(request.GetProperty("speaker").GetString() == "Mate" &&
                request.GetProperty("addressee").GetString() == "Ivo" &&
                !exchange.GetProperty("canSeeSpeaker").GetBoolean() &&
                exchange.GetProperty("sharedFacts").EnumerateArray().Single().GetString() == Shared &&
                memories.Any(m => m.StartsWith("From requester",StringComparison.Ordinal) && m.Contains("red light")) &&
                memories.Any(m => m.StartsWith("From responder",StringComparison.Ordinal) && m.Contains("bell")) &&
                !new[]{Private,Hidden,"cipher","beside the mast","kneeling","19:13"}.Any(request.ToString().Contains),
                "Hearing the speaker grants no view of their posture, private knowledge, unspoken task or confidential memories.");
        }
    }
}
