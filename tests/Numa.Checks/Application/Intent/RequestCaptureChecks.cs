using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class RequestCaptureChecks
{
    private const string English = "If Karla is alone, ask her about the letter without showing it. Otherwise wait.";
    private const string French = "Si Karla est seule, parle-lui de la lettre sans la lui montrer. Sinon, attends.";

    public static async Task RunAsync()
    {
        var scene = new Scene
        {
            Id="desk", ViewpointId="alex", Passage="The letter rests beside the lamp.",
            People=[new() { Id="k", Name="Karla", CanConverse=true }, new() { Id="r", Name="Ren", CanConverse=true }]
        };
        var state = new Reading { SceneId=scene.Id };
        CapturedRequest Capture(string input) => ReaderIntentions.Capture(scene,state,[],input);

        Check.That(Capture(English) is
            { Original:English, ActorId:"alex", Action:"ask her about the letter", Target:"her", TargetId:"k",
              Purpose:"about the letter", Condition:"Karla is alone", Exclusions:["showing it"], Fallback:"wait" },
            "The named antecedent identifies the addressee without establishing that she is alone.");
        Check.That(Capture(French) is
            { Original:French, ActorId:"alex", Action:"parle-lui de la lettre", Target:"lui", TargetId:"k",
              Purpose:"de la lettre", Condition:"Karla est seule", Exclusions:["la lui montrer"], Fallback:"attends" },
            "Keep both French object pronouns in the restriction and retain the alternative.");
        Check.That(Capture("Ask her about the letter.") is { Target:"her", TargetId:null } &&
            Capture("Parle-lui de la lettre.") is { Target:"lui", TargetId:null } &&
            Capture("If Karla and Ren are there, ask her about the letter.").TargetId==null,
            "Two possible listeners cannot be reduced to the first person in the cast.");
        Check.That(Capture("Please quietly ask Ren if the letter arrived. Stop if someone comes in.") is
            { TargetId:"r", Method:"quietly", Purpose:"if the letter arrived", Condition:null, StoppingPoint:"someone comes in" } &&
            Capture("Je voudrais discrètement demander à Ren si la lettre est arrivée. Arrête-toi si quelqu’un entre.") is
            { TargetId:"r", Method:"discrètement", Purpose:"si la lettre est arrivée", Condition:null, StoppingPoint:"quelqu’un entre" },
            "An indirect question describes the subject of the inquiry. A separate stop applies to the reader's action.");
        Check.That(Capture("I examine the letter using the lamp in order to read the date without opening it without moving it.") is
            { Target:"the letter", Method:"the lamp", Purpose:"read the date", Exclusions:["opening it","moving it"] } &&
            Capture("Je voudrais examiner la lettre avec la lampe pour lire la date sans l’ouvrir.") is
            { Target:"la lettre", Method:"la lampe", Purpose:"lire la date", Exclusions:["l’ouvrir"] },
            "Separate means, goals and multiple restrictions while keeping the original object.");
        Check.That(Capture("Tell Ren, “Go without me. Otherwise wait.”") is
            { TargetId:"r", Exclusions:[], Fallback:null } &&
            Capture("Dire à Ren : « Pars sans moi. Sinon, attends. »") is { TargetId:"r", Exclusions:[], Fallback:null },
            "Words inside quoted dialogue cannot schedule a fallback or restrict the speaking action.");

        var masked = state with
        {
            ExperienceHistory=[new(0,0,scene.Id,"alex","identity","identity","masked","the visitor") { SubjectId="k" }]
        };
        Check.That(ReaderIntentions.Capture(scene,masked,[],English).TargetId==null &&
            ReaderIntentions.Capture(scene,masked,[],"Ask her about the letter.").TargetId==null,
            "The concealed identity cannot resolve a name or silently redirect an ambiguous pronoun.");
        scene.People.RemoveAt(1);
        Check.That(Capture("Ask her about the letter.").TargetId=="k" && Capture("Parle-lui de la lettre.").TargetId=="k",
            "An unambiguous current contact can ground a pronoun.");
        var action = new StoryAction { Id="read", Label="Read the letter" };
        var prior = state with { Turns=[new() { FromSceneId=scene.Id, ActionId=action.Id, Label=action.Label }] };
        foreach (var text in new[] { "Do that again.", "Refaire la même chose." })
            Check.That(ReaderIntentions.Capture(scene,prior,[action],text).PreviousActionId==action.Id &&
                ReaderIntentions.Complete(scene,prior,[action],text)==action.Label &&
                ReaderIntentions.Capture(scene,prior,[],text).PreviousActionId==null &&
                ReaderIntentions.Capture(scene,prior,[new() { Id="read", Label="Hand over the letter" }],text).PreviousActionId==null,
                "Only the same still eligible action can be repeated.");

        await CheckNoPartialTurnAsync(false);
        await CheckNoPartialTurnAsync(true);
    }

    private static async Task CheckNoPartialTurnAsync(bool french)
    {
        var book = IntentCorpus.Edition(french);
        var edition = new PublishedBook(book,new(),"example",new Dictionary<string,string>());
        var run = PreviewNavigation.Open(edition,StoryEngine.Start(book));
        var original = JsonSerializer.SerializeToUtf8Bytes(run);
        string[] inputs = french
            ? [French,"Examiner la carte puis ouvrir le coffret bleu sans le toucher.", "Ouvrir le coffret bleu. Sinon, attends."]
            : [English,"Examine the map then open the blue box without touching it.", "Open the blue box. Otherwise wait."];
        foreach (var input in inputs)
        {
            try
            {
                await PreviewNavigation.AdvanceAsync(edition,run,null,input,() =>
                    throw new InvalidDataException("A guarded action was sent for interpretation."));
                throw new InvalidDataException("A request was partly executed: " + input);
            }
            catch (InvalidOperationException failure)
            {
                if (input is French or English)
                    Check.That(failure.Message.Contains(french ? "qui pourrait entendre" : "who might hear",StringComparison.Ordinal),
                        "A missing audience observation remains unknown, even when nobody is listed.");
                Check.That(original.AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(run)),
                    "No partial action, fallback, clock change, or pending order is recorded.");
            }
        }
    }
}
