# Motives, inhibition and power

Format 49 extends [relationship development](relationship-development.md). Start with an approved witnessed choice, two rated tendencies and a later encounter. In Book Studio open **Review story responses → Develop two competing motives → Desire, inhibition and power**.

Choose evidence independently for each question. What draws this person to act? What holds them back? Does a particular action require authority or control of a resource? Cite a short phrase in the later encounter for each source and supply the matching reference. All three are optional. The quotation anchors the interpretation. The live reading determines whether the condition actually holds at the decision minute.

| Source | Reference and live test |
| --- | --- |
| Office | An established fact ID known to this actor, currently active. |
| Resources or dependence | A situation ID naming the actor as subject or counterparty. The actor must know the balance and it must meet the specified minimum. |
| Physical control | The object ID. The actor must actually hold it, available for use. |
| Information | A subject named in the citation. The actor needs a current, uncontested account on the same history. |
| Social exposure | A third participant’s ID. The actor and witness must recognise each other’s presence and have sightlines. |
| Negotiated role | The partner’s title. Cite the circumstances and use the exact activity as the topic. The identified actor must lead the next eligible step of the [current voluntary agreement](participation-rules.md). |
| Experience | An existing personal track whose threshold the actor has reached. Use this for motivation or inhibition. |
| Obligation | A phrase from a live undertaking this actor owes the viewpoint. Use this for motivation or inhibition. |

An active desire adds its weight to pursuit. An active inhibition adds its weight to restraint. Weights range from one to three. A required source of power is a prerequisite for pursuit and the mixed response. Possessing it cannot supply consent. A refusal, withdrawal or suspension still excludes those actions.

Enable the optional third response to model what the person actually does when both motives are active. Supply a distinct observed act and later personal decision. It competes with the other feasible options using the lower of the two trait ratings, both active weights and its own cost. It leaves the original practice track unchanged. For example, a photographer who wants another portrait but hesitates in front of an assistant might develop a test plate, without taking a new portrait. Losing the opportunity, a shortage of supplies or a refusal can change which action occurs.

## Consequences

Each possible action has its own **Practical cost, witness and recovery** settings.

* An expense uses a bounded, nonnegative account belonging to the actor. Only the selected feasible action spends the amount. If the debit fails, the actor can take another feasible path. Knowledge of the balance follows the account’s ordinary disclosure rules.
* A named additional witness can remember the visible act and change their opinion of the actor by one step. The observer needs their own sightline. Another person’s presence or recollection cannot supply it.
* Set a recovery interval for an action’s further change in tendency. One step fades per interval down to the selected retained amount. Leave it blank for an enduring change. Recovery preserves the event, any expense and the witness’s record.

Compare the same encounter after a different earlier choice, a lost source of power, an interrupted agreement or a changed audience. The private review holds the competing assessments. A reading receives the actual observed act and its earned personal decision. The journal follows that path.

Run `dotnet run --project tests/Numa.Checks -- --motive-development` to exercise the reviewed Studio inputs, independent initiatives, alternate outcomes, recovery, social evidence, negotiated roles, typed and spoken stops, and replay. The existing `--relationship-development` and `--participation-rules` groups exercise the earlier contracts.
