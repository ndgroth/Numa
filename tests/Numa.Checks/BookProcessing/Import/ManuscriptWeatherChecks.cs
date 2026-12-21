using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ManuscriptWeatherChecks
{
    internal static void Run()
    {
        static void Expect(string passage, string? today = null, string? tomorrow = null) =>
            Check.That(ManuscriptWeather.Observe(passage) == new WeatherOutlook(today, tomorrow),
                $"Weather evidence for {passage}");
        Expect("It was raining. Thunder rolled above the cliff.", "storm");
        Expect("A strong wind blew. Dark clouds gathered above the harbour.", "windy-clouds");
        Expect("Rain hit the window. The wind howled.", "windy-rain");
        Expect("The sky was clear. The next morning snow fell on the boat.", "clear", "snow");
        Expect("The forecast called for light rain tomorrow. Thick fog covered the runway.", "fog", "light-rain");
        Expect("Tomorrow it will snow. Rain drums on the roof.", "rain", "snow");
        Expect("A sunshower soaked the fields.", "sunshowers");
        Expect("Tomorrow we will talk about snow.");
        Expect("Lightning flashed overhead. A week later, rain fell.", "lightning");
        Expect("It was a clear night. The following morning, it was foggy. The next day, snow fell.", "clear-night", "fog");
        Expect("La pluie tombait sur la ville. Le lendemain, le ciel était bleu.", "rain", "clear");
        Expect("Demain, il neigera.", null, "snow");
        Expect("If it was raining, they would cancel. It wasn't raining. The rain had stopped.");
        Expect("“It is raining,” he lied. She remembered a night when thunder rolled.");
        Expect("A photograph showed a clear sky. The cloudy patch on the glass grew.");
        Expect("The storm door was shut. She brushed the mist from the mirror.");
        Expect("She boarded the train. Two weeks later, she returned. Rain beat against the window.");
        Expect("The next morning the sky was clear.", "clear");
        Expect("Dark clouds hung overhead that afternoon. Rain woke the sailors at dawn. A crack overhead startled them.", "cloudy", "storm");
        Expect("A fine rain fell outside in silence.", "light-rain");
        Expect("He remembered the old farm. Rain on the windows.\n\nOutside the sun was shining.", "clear");
        Expect("It was sunny in the photograph. The raincoat was still dry.");
        Expect("A crack overhead. The beams were giving way.");
        Expect("It was raining on the far side of the lake. The wind blew along the jetty.", "wind");
        Expect("La pluie tombait de l’autre côté du fleuve.");
        Expect("Rain hit the window on the other side of the room.", "rain");

        const string opening = "The sky was clear.";
        var choices = new BookEdition
        {
            StartScene = "choose-viewpoint",
            Scenes = [
                new() { Id = "choose-viewpoint", Passage = "Rain beat against the windows." },
                new() { Id = "gate", Chapter = 1, Passage = opening + "\n\nA thunderstorm broke.",
                    Interventions = [new("p1", opening.Length, "turn")] },
                new() { Id = "elsewhere", Chapter = 1, Passage = "The fields stretched away.", Ambience = "wind" }
            ]
        };
        var local = ManuscriptWeather.Analyze(choices);
        Check.That(local.Count == 1 && local.GetValueOrDefault("gate") == new WeatherOutlook("clear"),
            "a picker, ambience, other viewpoint and undisclosed text after a choice cannot supply opening weather");

        var source = new ImportedBook("ferry.md", new string('b', 64), 0, [
            new(1, "The crossing", [
                new("p1", 0, 0, "Rin watched the jetty. Rain beat against the windows."),
                new("p2", 0, 0, "The next morning, thunder rolled over the river.")]),
            new(2, "The return", [new("p3", 0, 0, "Rin opened the gate.")])
        ], []);
        var draft = FullBookCompiler.CreateDraft(source, new("Ferry", "Author", "", ["Rin"]));
        var lead = draft.Cast.Single(c => c.Name == "Rin").Id;
        var scratch = Directory.CreateTempSubdirectory("numa-weather-");
        try
        {
            EditionCompiler.Write(scratch.FullName, "ferry", "1.0", "Ferry", "Author", draft, source, [lead]);
            var edition = new BookCatalog(scratch.FullName).Current("ferry");
            var entries = edition.Metadata.WeatherByScene;
            var chapter = edition.Book.Scenarios.Single(s => s.Id == "as-" + FullBookCompiler.BaselineId).Scene;
            var character = edition.Book.Scenarios.Single(s => s.Id == "as-" + lead).Scene;
            Check.That(entries is { Count: 2 } && entries.GetValueOrDefault(chapter) == new WeatherOutlook("rain", "storm") &&
                entries.GetValueOrDefault(character) == entries[chapter],
                "Studio compiles weather for the same verifiable opening, never the picker or other days");
        }
        finally { scratch.Delete(true); }
    }
}
