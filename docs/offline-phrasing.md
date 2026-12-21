# Offline phrasing and safer alternatives

The reader and Studio resolve requests against the current viewpoint's eligible actions. An exact choice remains authoritative. The parser can also recognise some common English and French movement expressions and names for places.

| Input | Result when the evidence and actions support it |
| --- | --- |
| Fly towards the bridge | Can match “Voler vers le pont”. The available direction, means and entire destination must agree. |
| Carry out a quick inventory of my belongings before heading downstairs | Shows the character’s own inventory and leaves the descent as a separate, pending decision. |
| Je fais l’inventaire de mes affaires avant de marcher vers l’île | Keeps the second action for the next turn. |
| Shut the chest and read what is on the note | When each clause maps to a whole eligible action, only the first one runs. |
| Check for letters left by Ren | Can offer a currently available inspection of Ren’s letter for confirmation. |
| Check if there is an incoming transmission | Can offer listening for a signal. A reply is never assumed. |
| Open the drawer | If opening is unsupported but the drawer can be examined, the reader can offer that inspection. |
| Walk towards the library to check the opening hours | If the walk is available, the reader can confirm that step. Finding the hours remains uncertain. |

## Boundaries

- The [movement vocabulary](../src/Numa.Core/Actions/Intentions/CommandPhrasing.cs) translates a bounded set of whole, simple place names only across English and French movement verbs. It does not infer a destination from part of a name, remove a colour or quantity, translate spoken dialogue or grant an ability. Conflicting choices require confirmation.
- [Sequence handling](../src/Numa.Core/Actions/ActionSequence.cs) distinguishes a later verb such as “before leaving” from a condition such as “before noon”. Quoted words remain part of the conversation. The ordinary sequence rules recheck eligibility after each turn and stop the plan at an interruption.
- [Preparatory choices](../src/Numa.Core/Actions/Intentions/PreparatoryActions.cs) use public labels only, with at most four options. Asking about a signal, permission or a letter cannot establish that a signal arrived, the owner consented or the letter contains the desired information. The player must explicitly choose the supported alternative.
- A proposed movement keeps the destination’s complete name. A qualifier such as “North” or “Two” cannot disappear when the reader asks for another way to get there.

[Regression checks](../tests/Numa.Checks/Application/Intent/BroaderIntentChecks.cs) exercise actual Studio submissions, both languages, eligibility, timing, recipient and ownership mismatches, and the unchanged parent on a clarification.
