# Private decisions and independent responses

Format 51 lets a character imagine, rehearse, notice or remember something, then choose whether to act. A different character can respond to a visible decision after the viewpoint has left. The edition supplies all prose and rules. Both paths work offline.

## Author a private moment

For the same public action taken with or without a hidden intention, choose **Set a private aim**. See [A private purpose behind a public action](private-purpose.md).

To explore a gesture or the effect of being watched, see [Social perception](social-perception.md). The two new private moments require their own sightlines and leave the interpretation open.

For a detail that catches a character’s attention before they decide what to do, see [Selective attention](selective-attention.md). One private moment can offer several mutually exclusive responses.

For ongoing practice, coping and a change of mind, see [Routine and self-perception](routine-reflections.md). The reader chooses a private position separately from what they do in public.

For a question shaped by more than one earlier decision, choose **Weigh earlier encounters** and follow [Changing expectations](changing-expectations.md). A single earlier observation, possibility or rehearsal uses the steps below.

In Book Studio, open a cited character scene and expand **Private decisions and independent responses**.

1. Pick a kind and copy an exact phrase from the visible scene. Write the viewpoint’s private paragraph, a hope and a different fear. Add a private desire if it matters.
2. For **imagined**, describe a possibility. **Rehearsed** can stand alone or follow a selected imagining. For **witnessed**, cite a visible detail and keep the viewpoint’s interpretation in the private paragraph. **Remembered** needs an earlier witnessed moment. A memory shows the actual earlier phrase separately from the character’s current interpretation.
3. In this scene or a later one, select a required moment and a real choice. Keep a separate way onward. Skipping the private option leaves the dependent choice unavailable. This is useful for giving a rehearsed approach a particular cost or route. Ordinary physical, knowledge and social requirements still apply.

The private option records a zero-minute turn. It adds no facts, possessions, observations by other people or participation decisions. It cannot itself trigger an independent plan. A private moment cannot serve as evidence of another person’s desire or agreement. Write an actual exchange using [participation rules](participation-rules.md) for that. The private paragraph is presented separately to the owning viewpoint in the reader and in **Decisions**. It stays out of the ordinary passage, generated prose context and shared character memory. The save records the kind, owner and earlier turn. The edition supplies the reviewed text on replay.

## Give an observer a plan

Use **Independent plan after a witnessed action** on the scene containing a real choice. The observer must already be present and configured to watch actions.

1. Select the trigger and observer. Cite the scene and copy a visible gesture verbatim from the action outcome. Use a physical gesture without a speech exchange. The phrase becomes a witness summary, so leave private inferences out of it. Use the same activity text as any corresponding participation decisions.
2. Give the observer a reason to proceed and a reason to hold back, each weighted from 1 through 100. At the decision minute the actor’s standing, obligations, pressure and competing motives affect the balance. Losing recognition, taking over the actor’s role or crossing the relevant boundary can stop the plan.
3. Set the first delay and the additional delay to follow through. Name a finite resource, an opening balance and a preparation cost. Other plans for the same actor using the same resource name share one private balance. Preparation pays immediately. An unaffordable preparation leaves the actor free to hold back. Later interruption preserves the cost already paid.
4. Describe each visible action and, optionally, how seeing the result changes the viewpoint’s trust by one step. The actor can decide while the viewpoint is away. An absent person receives neither the sighting nor its trust change.
5. Choose a later scene at the same place. Write two distinct physical traces and select a different existing response for each trace using the numbered choices. Preserve another route for a return before either result, a skipped trigger or an interruption. Only the trace actually observed enables its response. The journal links the real observation to the response without narrating unseen work.

## Scope and checks

Each cited role scene supports one private moment, one ordinary dependent action and one independent plan. Format 52 also supports up to five responses to changing expectations at the reflection itself. Links use scene order and one-based choice numbers in the draft. The compiler binds them to the published route. Private lookups and journal evidence are bounded to 4,096 turns. Existing editions keep their original format unless new rules are authored.

Run `dotnet run --project tests/Numa.Checks --no-build -- --private-outcomes` after a normal Debug build. The independent recording-studio fixture exercises the menu, typed choices, skipped steps, saved history, forks, alternative costs, direct observation, withdrawal and journal links.
