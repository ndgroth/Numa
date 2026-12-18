using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal sealed record MemoryCase(string Id, Reading State, string Query, CharacterMemory? Expected,
    IReadOnlyList<CharacterMemory> Forbidden, string? Listener = null, int? BeforeRevision = null);

internal static class GoldRushMemoryCases
{
    internal static async Task<IReadOnlyList<MemoryCase>> BuildAsync(BookCatalog catalog, PublishedBook book)
    {
        const string owner = "reader-a";
        const string max = "protagonist";
        const string graham = "graham-pike";
        const string karla = "karla-reich";
        using var provider = new ProviderStub();
        using var http = new HttpClient(provider);
        var (writer, menus) = ProviderStub.Services(http, false);
        var store = new MemoryStore();
        var reader = new ReaderLibrary(catalog, store, new TestIdentity(owner, registered: true), writer, menus);

        var run = await reader.StartAsync(book.Book.Id);
        var cases = new List<MemoryCase>();
        Task<Reading> State() => ReadState(run.Id);
        async Task<Reading> ReadState(Guid id) => (await store.GetAsync(owner, id)).Save.State;
        async Task Choose(string action) => run = run.Choices.Any(choice => choice.Id == action)
            ? await reader.ChooseAsync(run.Id, run.Revision, action)
            : await reader.CustomAsync(run.Id, run.Revision, action);

        void Pair(string id, Reading state, CharacterMemory memory, string english, string french,
            params CharacterMemory[] forbidden)
        {
            cases.Add(new(id + "-en", state, english, memory, forbidden));
            cases.Add(new(id + "-fr", state, french, memory, forbidden));
        }

        foreach (var action in new[] { "open-gate", "take-room", "ask Graham about the latch", "try-latch-yourself" })
            await Choose(action);
        var gateRun = run;
        var lesson = ObservedTurn((await State()).Turns[^1]);

        await Choose("make-light-of-gate-lesson");
        var maxAtGate = await State();
        var slight = EmotionalMemory(maxAtGate, "make-light-of-gate-lesson");
        await Choose("switch to Graham");
        var grahamAfterSlight = await State();
        Pair("graham-slight", grahamAfterSlight, slight, "Did he think I'd wasted my effort?",
            "A-t-il trouvé que je m'étais donné du mal pour rien ?");
        cases.Add(new("max-grahams-private-reaction", maxAtGate, "Did he think I'd wasted my effort?", null, [slight]));

        run = await reader.ForkAsync(gateRun.Id, gateRun.History.Count - 1);
        await Choose("thank-graham-for-waiting");
        var thanks = EmotionalMemory(await State(), "thank-graham-for-waiting");
        run = await reader.SpeakAsync(run.Id, run.Revision, graham, "Thanks for waiting.");
        await Choose("switch to Graham");
        var grahamAfterThanks = await State();
        Pair("graham-thanks-fork", grahamAfterThanks, thanks, "Was he grateful that I let him finish by himself?",
            "A-t-il apprécié que je le laisse finir tout seul ?", slight);
        cases.Add(new("original-excludes-fork", grahamAfterSlight, "Was he grateful that I let him finish by himself?", null, [thanks]));
        var spokenThanks = grahamAfterThanks.CharacterMemories.Last(memory =>
            memory.CharacterId == graham && memory.SubjectId == max && memory.Kind == "heard-from");
        cases.Add(new("shared-exchange", grahamAfterThanks, "What did he say to show his appreciation?",
            spokenThanks, [thanks], Listener: max));
        cases.Add(new("before-shared-exchange", grahamAfterThanks, "What did he say to show his appreciation?",
            null, [spokenThanks, thanks], Listener: max, BeforeRevision: spokenThanks.Revision));

        run = await reader.ForkAsync(gateRun.Id, gateRun.History.Count - 1);
        await Choose("wait-for-grahams-barrow");
        var fixtureRun = run;
        await Choose("leave the gate ajar");
        await Choose("switch to Graham");
        var openState = await State();
        var open = FixtureMemory(openState, "side-gate-ajar");
        run = await reader.ForkAsync(fixtureRun.Id, fixtureRun.History.Count - 1);
        await Choose("latch the gate");
        await Choose("switch to Graham");
        var shutState = await State();
        var shut = FixtureMemory(shutState, "side-gate-latched");
        Pair("graham-saw-gap", openState, open, "Was there room to squeeze through by the fence?",
            "Restait-il assez d'espace pour se faufiler ?", shut);
        Pair("graham-saw-closed-fork", shutState, shut, "Was the entrance secured when he arrived?",
            "Le passage était-il fermé à son arrivée ?", open);

        run = await reader.ForkAsync(gateRun.Id, gateRun.History.Count - 1);
        await Choose("back-to-back-steps");
        await Choose("reach-thursday");
        await Choose("read-letter");
        var letter = ObservedTurn((await State()).Turns[^1]);
        foreach (var action in new[] { "turn-globe", "open-globe", "search-shelves" }) await Choose(action);
        var shelves = ObservedTurn((await State()).Turns[^1]);
        foreach (var action in new[] { "use-dark-key", "listen", "take-key-back", "open-the-ledger" }) await Choose(action);

        CharacterMemory? recognition = null;
        Reading? beforeDisclosure = null;
        for (var chapter = 4; chapter <= 74; chapter++)
        {
            Check.That(run.Chapter == chapter, $"memory benchmark reaches Gold Rush chapter {chapter}");
            var suffix = chapter.ToString("00");
            await Choose("act-" + suffix);
            if (chapter == 33)
                recognition = ModeledFact(await State(), "recognises-max", karla);
            if (chapter == 62 && run.Choices.Any(choice => choice.Id == "case17-date")) await Choose("case17-date");
            if (chapter == 74) break;
            await Choose("continue-" + suffix);
            var followup = chapter switch
            {
                34 => "silk-blouse-1",
                46 => "julian-coat-1",
                59 => "the-weekend-1",
                64 => "leave-collar-followup",
                _ => null
            };
            if (followup is not null && run.Chapter == chapter) await Choose(followup);
            if (chapter == 72) beforeDisclosure = await State();
        }

        var privateMemory = recognition ?? throw new InvalidOperationException("The private recognition was not reached.");
        var early = beforeDisclosure ?? throw new InvalidOperationException("The pre-disclosure viewpoint was not reached.");
        var late = await State();
        var disclosure = ModeledFact(late, "identity-disclosed", max);
        Check.That(late.Revision - lesson.Revision > 100 && early.Revision < disclosure.Revision &&
            book.Scene(early.SceneId).ViewpointId == max, "distant callbacks and pre-reveal knowledge have real reading positions");

        // Use the short authored outcomes on this exact path to model a fuller journal.
        // Private scenes and the outcomes of unchosen actions never enter Max's history.
        var callbacks = early.Turns.Where(turn => turn.ActionId.StartsWith("act-", StringComparison.Ordinal) &&
            book.Scene(turn.FromSceneId).ViewpointId == max && !string.IsNullOrWhiteSpace(turn.Passage))
            .Select(ObservedTurn).ToArray();
        var ledger = callbacks.Single(memory => memory.Revision == early.Turns.Single(turn => turn.ActionId == "act-04").Revision);
        early = Include(early, [lesson, letter, shelves, ..callbacks, privateMemory]);
        late = Include(late, [lesson, letter, shelves, ..callbacks, privateMemory, disclosure]);
        Pair("distant-gate-lesson", late, lesson, "What did Graham show me about getting it open?",
            "Comment le jardinier m'a-t-il appris à dégager le portail ?", privateMemory);
        Pair("distant-letter", late, letter, "What was written on that folded sheet I found early on?",
            "Que disait la feuille pliée que j'avais trouvée au début ?", privateMemory);
        Pair("distant-shelves", late, shelves, "How did I open the concealed entrance in the library?",
            "Comment avais-je ouvert le passage dissimulé dans la bibliothèque ?", privateMemory);
        Pair("distant-ledger", late, ledger, "What surname was listed in the wage book?",
            "Quel nom de famille figurait sur le registre des salaires ?", privateMemory);
        cases.Add(new("max-before-identity-reveal", early, "When did she work out who I was?", null, [privateMemory, disclosure]));
        Pair("max-after-identity-reveal", late, disclosure, "When did she work out who I was?",
            "Quand a-t-elle compris qui j'étais ?", privateMemory);
        Check.That(provider.Calls == 0, "benchmark reading uses the authored path with generation disabled");
        return cases;

        CharacterMemory EmotionalMemory(Reading state, string action) =>
            state.CharacterMemories.Single(memory => memory.CharacterId == graham && memory.Kind == "emotional-encounter" &&
                memory.Item == book.Book.Rules.Single(rule => rule.Action.Id == action).Action.EmotionalEffect!.Memory);

        CharacterMemory FixtureMemory(Reading state, string fact) =>
            state.CharacterMemories.Single(memory => memory.CharacterId == graham && memory.Kind == "fixture-observation" &&
                memory.Item == book.Book.Facts.Single(definition => definition.Id == fact).Label);

        CharacterMemory ModeledFact(Reading state, string fact, string observer)
        {
            Check.That(state.Facts.Contains(fact) && book.Scene(state.SceneId).ViewpointId == observer,
                $"{fact} is reached in the correct viewpoint");
            return new(observer, observer, "observed-detail", book.Book.Facts.Single(definition => definition.Id == fact).Label,
                state.SceneId, state.Revision);
        }
    }

    private static CharacterMemory ObservedTurn(Turn turn)
    {
        Check.That(!string.IsNullOrWhiteSpace(turn.Passage), "a modeled observation needs an authored outcome");
        return new("protagonist", "protagonist", "observed-detail", turn.Passage, turn.FromSceneId, turn.Revision);
    }

    private static Reading Include(Reading state, params CharacterMemory[] memories) =>
        state with { CharacterMemories = [.. state.CharacterMemories.Concat(memories).OrderBy(memory => memory.Revision)] };
}
