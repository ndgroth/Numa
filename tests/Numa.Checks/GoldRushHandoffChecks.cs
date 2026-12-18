using System.Text.Json;
using System.Text.Json.Nodes;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

// Exercise the authored request when present. Earlier local packages can still
// run the original in-memory trial without changing the source edition.
internal static class GoldRushHandoffChecks
{
    private const string Max = "cast-9baf3a40312f", Karla = "cast-1cfcffbd0d05";
    private const string Estate = "map-keane.estate", Laundry = "map-keane.laundry";
    private const string Van = "map-keane.laundry-deadline", Help = "map-keane.karla-handoff";
    private const string Request = "map-keane.request-help", BreakPromise = "map-keane.cross-out-promise";
    private const string Words = "Karla, will you put the bags out if I'm still at the clinic?";
    private const string Discovery = "Against five o’clock Karla had put her initials. Underneath, in the same hand, “Three bags by the gate.”";

    internal static async Task RunAsync()
    {
        var root = Program.LatestBookPath("gold-rush");
        var manuscript = await File.ReadAllBytesAsync(Path.Combine(root, "book.json"));
        var world = await File.ReadAllBytesAsync(Path.Combine(root, "world.json"));
        var fragments = Directory.GetFiles(Path.Combine(root, "world"), "*.json").Order(StringComparer.Ordinal)
            .Select(path => (Name: Path.GetFileName(path), Bytes: File.ReadAllBytes(path))).ToArray();
        var original = StoryPackage.Load(manuscript, world, fragments);
        if (original.Book.EventRules.Any(e => e.Id == Help))
        {
            VerifyEdition(new(original.Book, original.Guide, "checks", new Dictionary<string, string>()));
            return;
        }
        var trial = JsonNode.Parse(manuscript)!;
        trial["formatVersion"] = 25;
        // The published opening has a named decision in place of the generic memory slot.
        // Exercise that layout even when the external authoring package predates the change.
        const string openingId = "role." + Max + ".1";
        var opening = trial["scenes"]!.AsArray().Single(s => s!["id"]!.ToString() == openingId)!;
        var decision = opening["actions"]!.AsArray().Single(a => a!["id"]!.ToString() == openingId + ".choice.2")!;
        decision["label"] = "Keep the time he gave Karla";
        decision["passage"] = "Coffee first. Then home.";
        var proposed = StoryPackage.Load(JsonSerializer.SerializeToUtf8Bytes(trial), world,
            fragments.Select(f => f.Name == "travel-encounters.json" ? (f.Name, Propose(f.Bytes)) : f).ToArray());
        CheckPartyChoices(proposed);
        var rota = CheckRota(proposed.Book, proposed.StartReading("as-" + Max));
        VerifyHandoff(proposed.Book, rota);

        var previous = CheckRota(original.Book, original.StartReading("as-" + Max));
        Check.That(original.Book.EventRules.All(e => e.Id != Help) &&
            StoryEngine.Available(original.Book, previous).All(a => a.Id != Request && a.Id != BreakPromise) &&
            previous.Minute == rota.Minute && previous.SceneId == rota.SceneId,
            "The original edition still reaches the same rota without the proposed actions or event.");
        Console.WriteLine("Passed the private chapter 84 handoff trial with an on-time return, silence, trust and broken trust.");
    }

    internal static void VerifyEdition(PublishedBook edition)
    {
        var book = edition.Book;
        var rota = CheckRota(book, edition.StartReading("as-" + Max));
        if (book.FormatVersion == 23)
        {
            var cab = StoryEngine.Available(book,rota).Single(a => a.Id == "map-keane.outbound");
            var estimate = ReasoningQuestions.Ask(book,rota,$"How long would it take to {cab.Label}?");
            Check.That(estimate?.State.Minute == rota.Minute && estimate.Value.Action.Passage.Contains("12 min") &&
                estimate.Value.Action.Passage.Contains(cab.Label) && !estimate.Value.Action.Passage.Contains(cab.Passage),
                "a reader can estimate the cab ride without going to the clinic or disclosing its outcome");
            var promised = StoryEngine.Apply(book, rota, Request);
            var broken = StoryEngine.Apply(book, promised, BreakPromise);
            Check.That(StoryEngine.Suggest(book, rota).Any(a => a.Id == Request) &&
                promised.Events.Single(e => e.RuleId == Help).DueMinute == rota.Minute + 30 &&
                StoryEngine.Available(book, promised).All(a => a.Id != Request),
                "The explicit request schedules one decision in the deployed reader.");
            foreach (var (start, helped) in new[] { (rota, false), (promised, true), (broken, false) })
            {
                var clinic = StoryEngine.Apply(book, StoryEngine.Apply(book, start, "map-keane.outbound"), "map-keane.wait");
                var home = StoryEngine.Apply(book, EditionPlaytest.Restore(clinic), "map-keane.return");
                Check.That(home.Minute == rota.Minute + 39 &&
                    home.Events.Any(e => e.RuleId == Help && e.Outcome == EventOutcome.Applied) == helped &&
                    StoryEngine.Available(book, home).Any(a => a.Id == "map-keane.finish-late") == !helped &&
                    Situations.Last(home, Laundry, Max)?.Value == (helped ? 1 : 2),
                    "Returning across the deadline distinguishes silence, agreement and a broken promise.");
            }
        }
        else
        {
            Check.That(book.FormatVersion >= 25 && book.EventRules.Any(e => e.Id == Help && e.Initiative?.Request != null),
                "The authored edition must contain Karla's spoken request rule.");
            VerifyHandoff(book, rota, edition);
        }
        VerifyObligations(edition, rota);
        Console.WriteLine($"Passed Gold Rush {book.Edition} chapter 84 with saved decisions, silence, trust and broken trust.");
    }

    private static void VerifyObligations(PublishedBook edition, Reading rota)
    {
        const string hall = "map-keane.check-post", send = "map-keane.entrust-note";
        const string delivered = "map-keane.eleanor-delivers", received = "map-keane.note-received";
        const string relay = "map-keane.karla-reads", call = "map-keane.guest-call";
        const string page = "map-keane.ferry-page", refusal = "map-keane.page-refused";
        const string breakfast = "map-keane.ask-for-paper", late = "map-keane.finish-late";
        var book = edition.Book;
        Reading Play(Reading start, params string[] actions)
        {
            foreach (var action in actions) start = StoryEngine.Apply(book, start, action);
            return EditionPlaytest.Restore(start);
        }
        bool Can(Reading start, string id) => StoryEngine.Available(book, start).Any(a => a.Id == id);
        static bool Applied(Reading state, string id) =>
            state.Events.Count(e => e.RuleId == id && e.Outcome == EventOutcome.Applied) == 1;
        void Printed(Reading state, string id)
        {
            var turn = state.Turns[^1];
            var evidence = book.EventRules.Single(r => r.Id == id).Discoveries.Single().Text;
            var passage = ReaderActions.ComposePassage(book, edition.Scene(turn.FromSceneId),
                edition.Scene(state.SceneId), state, turn.Passage);
            Check.That(state.CharacterMemories.Count(m => m.CharacterId == Max && m.EventId == id &&
                m.Kind == "event-observation" && m.Item == evidence) == 1 &&
                passage.Contains(evidence, StringComparison.Ordinal), $"Max sees the evidence for {id} after reload.");
        }
        Reading RoundTrip(Reading departure, string explanation, bool missed)
        {
            var clinic = Play(departure, "map-keane.outbound", "map-keane.wait");
            var afterVan = EditionPlaytest.Restore(PhysicalItems.Wait(book, clinic, "wait 10 minutes")!.Value.State);
            Check.That(afterVan.Minute == rota.Minute + 37 && Situations.Last(afterVan, Laundry, Max)?.Value == 0 &&
                !afterVan.CharacterMemories.Any(m => m.CharacterId == Max && m.Kind == "event-observation" &&
                    m.EventId?.StartsWith("map-keane.", StringComparison.Ordinal) == true),
                "The collection and its explanation stay at the estate while Max waits at the clinic.");
            var home = Play(afterVan, "map-keane.return");
            Printed(home, explanation);
            Check.That(Can(home, late) == missed && Situations.Last(home, Laundry, Max)?.Value == (missed ? 2 : 1),
                $"The choices agree with the evidence for {explanation}.");
            return home;
        }

        var free = RoundTrip(Play(rota, hall, "map-keane.skip-post", Request), Help, false);
        var busy = RoundTrip(Play(rota, hall, "map-keane.confirm-call", Request), "map-keane.call-overrun", true);
        Check.That(free.Minute == busy.Minute && Applied(free, Help) && !Applied(free, call) &&
            Applied(busy, call) && busy.Events.Single(e => e.RuleId == Help).Outcome == EventOutcome.Cancelled &&
            SocialDynamics.Attitude(free, Karla, Max).Trust == SocialDynamics.Attitude(busy, Karla, Max).Trust,
            "Karla's appointment prevents the same favour without damaging trust.");

        var handed = Play(rota, hall, send);
        var left = Play(rota, hall, "map-keane.leave-note");
        var handled = Play(rota, "map-keane.finish-on-time", hall);
        Check.That(!Can(handled, send) && !Can(handled, "map-keane.leave-note"),
            "There is no reason to ask Karla to bring bags Max has already put out.");
        Check.That(!handed.Facts.Contains(received) && !Can(handed, Request) && !Can(left, Request) &&
            handed.Events.Single(e => e.RuleId == delivered).Outcome == EventOutcome.Pending &&
            handed.Events.All(e => e.RuleId != relay), "Writing and handing over a note do not deliver it.");
        var carried = RoundTrip(handed, relay, false);
        var unopened = RoundTrip(left, "map-keane.unopened", true);
        var decision = carried.Events.Single(e => e.RuleId == relay);
        Check.That(decision.ParentOccurrence is int parent && carried.Events[parent].RuleId == delivered &&
            carried.Events[parent].ResolvedMinute == rota.Minute + 2 && decision.ResolvedMinute == rota.Minute + 22 &&
            carried.Facts.Contains(received) && !unopened.Facts.Contains(received) &&
            unopened.Events.All(e => e.RuleId != relay && e.RuleId != delivered && e.RuleId != Help),
            "Only Eleanor's actual delivery lets Karla act on a written request.");
        var refused = RoundTrip(Play(rota, BreakPromise, hall, send), "map-keane.note-declined", true);
        Check.That(Applied(refused, delivered) && !Applied(refused, relay),
            "A delivered note cannot undo the broken promise.");

        var broken = RoundTrip(Play(rota, BreakPromise, Request), "map-keane.declined", true);
        var evening = Play(broken, late, "map-keane.after-supper");
        Reading Morning(string action, int trust, string result)
        {
            var night = Play(evening, action);
            Check.That(!Can(night, "map-keane.finish-linen") && !Can(night, "map-keane.leave-linen") &&
                SocialDynamics.Attitude(night, Karla, Max).Trust == trust,
                "Only a single witnessed act of repair can restore Karla's prior trust.");
            var asked = Play(night, "map-keane.next-morning", breakfast);
            Check.That(!Can(asked, breakfast) && !Applied(asked, page) && !Applied(asked, refusal),
                "The breakfast request is pending and cannot be repeated.");
            var answer = Play(asked, "map-keane.clear-table");
            Printed(answer, result);
            Check.That(Applied(answer, page) == (result == page) && Applied(answer, refusal) == (result == refusal) &&
                Play(answer, "map-keane.resume").SceneId == $"role.{Max}.84",
                "Only one answer applies and both breakfasts can return to the novel.");
            return answer;
        }
        var repaired = Morning("map-keane.finish-linen", 0, page);
        var unrepaired = Morning("map-keane.leave-linen", -1, refusal);
        Check.That(repaired.Minute == unrepaired.Minute && repaired.Minute >= broken.Minute + 12 * 60,
            "Both readings reach the same breakfast the following morning.");
        Console.WriteLine("Passed the appointment, sealed letter, distinct explanations and next-day repair.");
    }

    private static void VerifyHandoff(BookEdition book, Reading rota, PublishedBook? edition = null)
    {
        var discovery = book.EventRules.Single(e => e.Id == Help).Discoveries.Single(d => d.SceneId == Estate).Text;
        Reading Act(Reading state, string id) => StoryEngine.Apply(book, state, id);
        Reading Clinic(Reading state) => Act(Act(state, "map-keane.outbound"), "map-keane.wait");
        Reading Home(Reading state) => Act(state, "map-keane.return");
        Reading Wait(Reading state, int minutes) => PhysicalItems.Wait(book, state, $"wait {minutes} minutes")!.Value.State;
        bool Late(Reading state) => StoryEngine.Available(book, state).Any(a => a.Id == "map-keane.finish-late");
        bool Found(Reading state) => state.CharacterMemories.Any(m =>
            m.CharacterId == Max && m.EventId == Help && m.Kind == "event-observation" && m.Item == discovery);
        Reading Restore(Reading state)
        {
            if (edition == null) return EditionPlaytest.Restore(state);
            var saved = PreviewNavigation.Open(edition, state);
            var loaded = JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(saved))!;
            Check.That(loaded.EditionDigest == edition.Digest && loaded.State.Revision == state.Revision,
                "The saved decision belongs to this edition and revision.");
            return loaded.State;
        }

        var early = Act(Home(Act(rota, "map-keane.outbound")), "map-keane.finish-on-time");
        Check.That(early.Minute == rota.Minute + 26 && Situations.Last(Wait(early, 11), Laundry, Max)?.Value == 1 &&
            !early.Events.Any(e => e.RuleId == Help), "Max can still put out the bags himself without asking Karla.");

        var asked = Restore(Act(rota, Request));
        var broken = Act(rota, BreakPromise);
        if (edition != null)
        {
            bool Available(Reading state, string id) => StoryEngine.Available(book, state).Any(a => a.Id == id);
            var menu = StoryEngine.Suggest(book, rota);
            Check.That(menu.Count <= 4 && menu.Any(a => a.Id == Request) && menu.Any(a => a.Id == "map-keane.outbound") &&
                !Available(asked, Request) && !Available(broken, BreakPromise) &&
                Available(Wait(rota, 5), Request) && !Available(Wait(rota, 6), Request),
                "Max can ask once while Karla still has half an hour before the van leaves, or set off alone.");
            var preempted = Wait(Act(Home(Act(asked, "map-keane.outbound")), "map-keane.finish-on-time"), 11);
            Check.That(preempted.Events.Single(e => e.RuleId == Help).Outcome == EventOutcome.Cancelled &&
                Situations.Last(preempted, Laundry, Max)?.Value == 1 && !Found(preempted),
                "If Max delivers the bags first, Karla cannot claim the work.");
            var changed = Home(Clinic(Act(asked, BreakPromise)));
            Check.That(Late(changed) && !Found(changed) &&
                changed.Events.Single(e => e.RuleId == Help).Outcome == EventOutcome.Cancelled,
                "Karla can reconsider if Max breaks his word after she hears him ask.");
            // Wait through both decision windows without taking the cab.
            var stayed = Wait(Wait(Wait(rota, 6), 7), 24);
            var returnedEarly = Wait(Home(Act(asked, "map-keane.outbound")), 13);
            Check.That(stayed.Minute == rota.Minute + 37 && Late(stayed) &&
                Situations.Last(stayed, Laundry, Max) is { Observation: true, Value: 2 } &&
                returnedEarly.Minute == stayed.Minute && Found(returnedEarly) &&
                Situations.Last(returnedEarly, Laundry, Max) is { Observation: true, Value: 1 },
                "Max can see the outcome at the gate whether he waits there or returns before Karla acts.");
        }
        RequestTrial Trial(Reading start)
        {
            var probe = new InitiativePlaytest(book);
            Check.That(probe.Report() is { RequestTriggers: > 0, Trials.Count: 0 },
                "an authored request starts untested");
            var scene = book.FindScene(start.SceneId)!;
            var available = StoryEngine.Available(book, start);
            probe.Check(start, scene, available.Where(a => a.Id != Request).ToArray(), default);
            Check.That(probe.Report()?.Trials.Count == 0, "an unavailable request is not counted as a refusal");
            probe.Check(start, scene, available, default);
            probe.Check(start, scene, available, default);
            var result = probe.Report()!;
            var saved = JsonSerializer.SerializeToUtf8Bytes(result, JsonSerializerOptions.Web);
            Check.That(saved.AsSpan().IndexOf(JsonEncodedText.Encode(discovery).EncodedUtf8Bytes) < 0,
                "the request report omits private evidence");
            return JsonSerializer.Deserialize<InitiativeRequestReview>(saved, JsonSerializerOptions.Web)!.Trials.Single();
        }
        var willing = Trial(rota);
        var unwilling = Trial(broken);
        Check.That(willing is { ActionId: Request, Scheduled: 1, Applied: 1, Cancelled: 0, Pending: 0,
                Comparison.NewObservations: 1 } && willing.Comparison.Minute == asked.Minute + 30 &&
            unwilling is { Scheduled: 1, Applied: 0, Cancelled: 1, Pending: 0, Comparison.NewObservations: 0 } &&
            !rota.Events.Any(e => e.RuleId == Help) && !broken.Events.Any(e => e.RuleId == Help),
            $"Studio compares asking and silence without changing the source readings (trusted {willing}, after breach {unwilling})");
        Check.That(SocialDynamics.Attitude(rota, Karla, Max).Trust == 0 &&
            SocialDynamics.Attitude(broken, Karla, Max).Trust == -1 &&
            asked.Events.Single(e => e.RuleId == Help).DueMinute == rota.Minute + 30,
            "Karla witnesses Max break his word. In the other reading his request schedules a decision.");

        var atDeadline = Home(Wait(Act(rota, "map-keane.outbound"), 12));
        Check.That(atDeadline.Minute == rota.Minute + 36 && Late(atDeadline) &&
            Situations.Last(atDeadline, Laundry, Max) is { Observation: true, Value: 2 },
            "Reaching the estate as the van leaves reveals the missed collection.");
        var alone = Clinic(rota);
        var trusted = Restore(Clinic(asked));
        var distrusted = Clinic(Act(broken, Request));
        Check.That(trusted.Minute == rota.Minute + 27 && Situations.Last(Wait(trusted, 2), Laundry)?.Value == 0,
            "Karla has not acted a minute before the agreed handoff.");
        var done = Wait(trusted, 3);
        Check.That(done.Events.Single(e => e.RuleId == Help) is { Outcome: EventOutcome.Applied } occurrence &&
            occurrence.ResolvedMinute == rota.Minute + 30 &&
            Situations.Last(done, Laundry) is { Value: 1, SourceId: Help, KnownTo: [Karla] } &&
            Situations.Last(done, Laundry, Max)?.Value == 0 && !Found(done),
            "At the estate Karla takes care of the bags. Max cannot see the result from the clinic.");

        foreach (var (branch, helped) in new[] { (alone, false), (trusted, true), (distrusted, false) })
        {
            var afterVan = Restore(Wait(branch, 10));
            Check.That(afterVan.Minute == rota.Minute + 37 &&
                afterVan.Events.Single(e => e.RuleId == Van).Outcome == (helped ? EventOutcome.Cancelled : EventOutcome.Applied) &&
                Situations.Last(afterVan, Laundry)?.Value == (helped ? 1 : 2) &&
                Situations.Last(afterVan, Laundry, Max)?.Value == 0 && !Found(afterVan) &&
                Situations.Visible(book, book.FindScene(afterVan.SceneId)!, afterVan).Any(s => s.Contains("due at five", StringComparison.Ordinal)),
                "At the clinic the same old rota remains visible after both deadlines, whatever Karla did.");
            foreach (var returned in new[] { Home(branch), Restore(Home(afterVan)) })
            {
                Check.That(returned.SceneId == Estate && Late(returned) == !helped && Found(returned) == helped &&
                    Situations.Last(returned, Laundry, Max) is { Observation: true } seen &&
                    seen.Value == (helped ? 1 : 2) && seen.Revision == returned.Revision &&
                    returned.Events.Count(e => e.RuleId == Help && e.Outcome == EventOutcome.Applied) == (helped ? 1 : 0),
                    "Only a trusted request avoids the missed van. Returning reveals the result even when it happened in transit.");
                if (edition != null)
                    Check.That(SceneContinuity.Arrival(edition.Scene(Estate), returned) != null &&
                        Act(returned, "map-keane.continue").SceneId == $"role.{Max}.84",
                        "Max returns to the rota without repeating his departure plans and can rejoin the next chapter.");
            }
        }
    }

    private static void CheckPartyChoices(StoryPackage edition)
    {
        var book = edition.Book;
        var state = edition.StartReading("as-" + Max);
        var choices = StoryEngine.Suggest(book, state);
        var named = choices.Single(a => a.Label == "Keep the time he gave Karla");
        var pause = choices.Single(a => a.Label == "Let the offer hang for a moment");
        var coffee = choices.Single(a => a.Label == "Decline the drink and stick to coffee");
        Check.That(choices.Count == 4 && choices.Any(a => a.Id == named.Id) &&
            choices.Count(a => book.Inspections.ContainsKey(a.Id)) == 1, "Keep the decision and put responses ahead of repeated inspections.");
        var waiting = StoryEngine.Apply(book, state, pause.Id);
        var decided = StoryEngine.Apply(book, state, coffee.Id);
        Check.That(!named.Add.Any(waiting.Facts.Contains) && !named.Add.Any(decided.Facts.Contains) &&
            StoryEngine.Suggest(book, waiting).Any(a => a.Id == "follow-" + pause.Id) &&
            !StoryEngine.Suggest(book, decided).Any(EncounterChoices.IsResponse) &&
            StoryEngine.Suggest(book, decided).Any(a => a.Id == named.Id),
            "Optional responses have distinct follow-ups and cannot spend the named decision or claim its callback.");
    }

    private static Reading CheckRota(BookEdition book, Reading state)
    {
        for (var step = 0; step < 93 && state.SceneId != $"role.{Max}.83"; step++)
            state = StoryEngine.Apply(book, state, state.SceneId + ".choice.1");
        Check.That(state.SceneId == $"role.{Max}.83" && book.FindScene(state.SceneId)?.Chapter == 84,
            "Max reaches the existing breakfast before the laundry detour.");
        return StoryEngine.Apply(book, state, "map-keane.check-rota");
    }

    private static byte[] Propose(byte[] source)
    {
        static JsonNode Node<T>(T value) => JsonSerializer.SerializeToNode(value, JsonSerializerOptions.Web)!;
        var travel = JsonNode.Parse(source)!;
        var estate = travel["scenes"]!.AsArray().Single(s => s!["id"]!.GetValue<string>() == Estate)!;
        estate["people"] = Node(new[] { new ScenePerson { Id = Karla, Name = "Karla", SubjectName = "Max",
            CanConverse = true, HearsSpeech = true, ObservesActions = true } });
        estate["situationChanges"] = Node(new[] { new SituationChange(Laundry) { Observe = true, KnownTo = [Max] } });
        estate["world"]!["social"] = Node(new SocialRules
        {
            Experiences = [new(BreakPromise, Karla, "He crossed out his promise without asking me.") { Trust = -1 }]
        });
        var actions = estate["actions"]!.AsArray();
        var pending = new SituationRequirement(Laundry) { AtMost = 0 };
        actions.Add(Node(new StoryAction
        {
            Id = BreakPromise, Label = "Cross out the shift you promised to cover", SituationRequires = [pending],
            Passage = "Under Karla's eye he drew a line through the extra shift he'd signed for.",
            WitnessSummary = "crossed out his promise to cover the extra shift"
        }));
        actions.Add(Node(new StoryAction
        {
            Id = Request, Label = "Ask Karla to see to the van", SituationRequires = [pending],
            Passage = $"“{Words}” Max asked.", Audible = true, Speech = [new(0, Words.Length + 2, Max)],
            WitnessSummary = "asked Karla to put the bags out"
        }));
        var events = travel["eventRules"]!.AsArray();
        var van = events.Single(e => e!["id"]!.GetValue<string>() == Van)!;
        van["situationChanges"]![0]!["knownTo"] = Node(new[] { Karla });
        events.Add(Node(new StoryEventRule(Help, new(Estate, Request), Karla, Estate,
            "Get the household laundry collected before the van leaves.")
        {
            Initiative = new(3) { Request = new(Words) }, Delay = 30, Permanent = true,
            Evidence = "The driver would take the bags from the gate if Max had them ready.",
            RelationshipRequires = new(Max, "trust", 0), SituationRequires = [pending],
            SituationChanges = [new(Laundry) { Set = 1, KnownTo = [Karla] }],
            Discoveries = [new(Estate, Discovery)]
        }));
        return JsonSerializer.SerializeToUtf8Bytes(travel);
    }
}
