# Participation and boundaries

Use these rules for encounters such as recording a performance, sharing a confidence or negotiating an adult activity. The author decides what the evidence means. A model's interpretation, a character's desire, their clothes and the reader's previous choices cannot grant permission. Format 46 keeps its single-decision agreements. Format 47 adds negotiated sequences and distinguishes an honoured boundary from an ignored one.

In Book Studio, open a character scene and expand **Participation and boundaries** on a choice or use **Add participation choice**. Keep an independent route onward. Check the original citation, the decision wording, the speaker of each quotation and the outcome. You can attribute the exact statements to the two speakers while reviewing them. Mark an agreement only when the evidence establishes a voluntary exchange. The engine cannot judge the meaning of arbitrary authored dialogue.

## Authoring a decision

In the Studio draft, cite a local passage with the choice's `choiceEvidence`. Add `participation` to the choice and use the exact same `scope` on all related choices. The two people are the viewpoint and `partnerId`. Choose short, distinct terms from this edition for the activity and the circumstances. Use separate scopes for different limits, people or settings.

For example, the scene establishes a **closed booth**. The outcome of a local choice contains **Ina said, “I agree to one duet in the closed booth.” Roy replied, “Yes, one duet here.”** Attribute each quotation, including its quotation marks, to the corresponding character in the scene's `speech` list. The choice carries this field.

```json
{
  "participation": {
    "scope": { "partnerId": "roy", "activity": "duet", "circumstances": "closed booth" },
    "kind": "agreed",
    "evidence": "“I agree to one duet in the closed booth.”",
    "partnerEvidence": "“Yes, one duet here.”",
    "validForMinutes": 3
  }
}
```

Only mark a voluntary exchange as `agreed` after reviewing both statements in context. The engine checks attribution, the activity and circumstances in the dialogue, recognition, hearing and language. It relies on the editor for the meaning of the words, including whether anyone was under pressure. Use ordinary situation requirements for changing conditions such as access to a private room.

Add a local `withdrawn` choice for the viewpoint without prerequisites, a `voluntary` choice for the activity and an independent route onward. Each uses its own outcome excerpt as `evidence`. Only the agreement starts the clock with `validForMinutes` (1–1,440). Use `byPartner: true` with the partner's attributed words for a partner's refusal or withdrawal.

| Kind | Effect |
| --- | --- |
| `asked`, `paused` | Record a proposal or hesitation. An earlier refusal or withdrawal still stands. |
| `refused`, `withdrawn` | Record who set the boundary. Withdrawal follows a current agreement. |
| `agreed` | Permit a matching decision on the next turn in this encounter. |
| `voluntary` | Require the agreement and time to finish within its limit. Consume it once. |
| `pressured`, `imposed` | Record compliance under pressure or an imposed act. Preserve a prior refusal or withdrawal separately. |
| `honoured`, `ignored` | Record the response to a standing refusal or withdrawal. Both preserve the original boundary and who set it. |

An unrelated turn requires a new exchange. Changing pages leaves the decision open. Both suggested and typed decisions use the same eligibility checks. A typed agreement, resumption or voluntary action needs the exact choice or a reviewed alias. The reader retains the authored wording for these outcomes.

## Negotiating more than one step

Use **Agreed stages and witnesses** on the agreement to enter two to eight distinct stage names, one per line in order. Cite every stage and each permitted observer in the two attributed statements. Leave witnesses unchecked for a private encounter. For example, an agreement could use the following terms.

```json
{
  "scope": { "partnerId": "roy", "activity": "velin", "circumstances": "closed booth" },
  "kind": "agreed",
  "evidence": "“I agree to the velin prelude and coda in the closed booth with Bea listening.”",
  "partnerEvidence": "“Yes, just those two parts.”",
  "stages": ["prelude", "coda"],
  "witnesses": ["bea"],
  "validForMinutes": 6
}
```

Keep the steps in one scene. Use **Stay here** until the last stage. Give each `voluntary` action its exact `stage`, outcome evidence, duration and a separate attributed `partnerEvidence` line affirming that step by name. The reader can only take the next agreed step. The status beside the choices shows the number completed and the time left.

Provide three ways to reconsider the sequence.

* **Withdraw** with `withdrawn` at any stage, including while paused. An eligible partner withdrawal tied to a specific `stage` blocks that step. Use a condition on the withdrawal for a partner who changes their answer under particular circumstances.
* **Pause** with `suspended`. The stage stays in place and the original deadline remains in effect. Supply a local, unconditional pause for the viewpoint. A partner can also call a pause in their own words.
* **Resume** with `resumed` only after a pause. Cite fresh voluntary statements from both people for the same activity and circumstances. Resuming cannot add time or expand the original agreement.

The original listeners, observers, identities, situation requirements and remaining time are checked again. A real interruption, an identity change or a departure ends permission even if the room later looks the same. A generic hesitation (`paused`) also ends the sequence. Use `suspended` for an intentional break with the option of a fresh confirmation.

## Voluntary roles in format 49

Under **Agreed stages and witnesses → Voluntary roles**, assign each role using the words the speaker uses for themselves. Both participants choose a limit and a stop phrase. For example, the viewpoint can take the role of caller and a partner can act as conductor. Their agreement might cover just one take and name “Azalea” as the stop phrase. The partner’s confirmation for each stage must name the stage and which role leads it. The next stage can transfer the lead. A resumption needs both roles and the original limit reaffirmed.

The reader can use the authored withdrawal choice, type the exact stop phrase or say it directly to the partner. These routes commit the same withdrawal, including during a pause. A later `checked-in` decision records a conversation or reflection after completion, refusal, withdrawal or imposed conduct. It cannot reopen the activity. A check-in retains a prior refusal or withdrawal.

Select **Adult intimacy** only after verifying that both participants are adults and reviewing both affirmative statements in context. This also marks the edition for the reader’s adult confirmation. A role is active only for a named person at an available step of a live agreement. An office, a debt or another source of practical authority cannot replace the agreement. An actor can [respond to the current role](motive-development.md) without performing a stage for the reader.

## Later consequences

Use **Earlier decision required** or set `participationRequires` with the same `scope` and a historical `kind` on a later choice. Use `completed` for all stages, `voluntary` for the latest voluntary step, or `honoured` and `ignored` for distinct responses to a boundary. The engine checks the latest matching event or its retained boundary on this viewpoint's route within the last 4,096 turns. For example, an imposed recording after refusal can support both a complaint about the recording and a recollection of the refusal. The historical guard excludes `agreed`. Replaying an earlier agreement cannot authorize a fresh activity.

Track changes in desire, authority and dependence separately through cited, directed outlook evidence. Keep private explanations in editorial review. The reading saves the actual choice, participant, scope, decision and any retained boundary on the turn. Forking keeps the selected prefix.

Run `dotnet run --project tests/Numa.Checks -- --participation-rules` for the independent Studio example and `--outlook` for viewpoint evidence and disclosure.
