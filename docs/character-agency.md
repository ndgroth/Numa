# How characters follow up and remember

To try a choice with a delayed effect in *Gold Rush* 3.0.7, start a new reading as **Richard**. In chapter 1 choose **Look again at this detail**. Keep the detail, or use the next arrow to leave it behind. Richard next appears in chapter 30. Only the path where you kept the detail offers **Recall the moment from chapter 1**. The personal bookmark buttons work separately.

## Batch 1 · Independent plans

A character wants to know whether a gate is open. They cannot afford to check in person. One contact is busy until minute 5 and a second until minute 8. The [inquiry checks](../tests/Numa.Checks/Core/Characters/InitiativeChecks.cs) use that situation to test five decisions.

1. **Keep a viable inquiry open.** A failed fallback can leave another source available later.
2. **Wait for the next shared opening.** The scheduler jumps to a time when the character and the source can meet. A postponed attempt applies no effects.
3. **Check the whole exchange.** For a scripted conversation, all speakers and listeners required by unconditional lines must be available together. Conditional replies are checked when reached.
4. **Respect the original deadline.** A new booking never extends the original grace period. A current answer can settle the question. A reader taking the role retains control. A plan with repeated failed alternatives stops retrying after eight postponements.
5. **Reconsider whom to ask.** The decision uses the evidence and relationship at the time of the meeting. In the example, declining trust in the first contact can send the character to the second one.

These changes apply to books with authored initiatives and schedules. Saving during the wait, returning later and taking the wait in one step are covered by the tests.

## Batch 2 · Relationships

6. **Resentment** makes persuasion and manipulation less likely to work on the person addressed.
7. **Loyalty** to the speaker helps a personal appeal. Loyalty to someone else can still create a conflict. Firsthand evidence that contradicts a claim takes precedence.
8. **Support and betrayal** change the direct recipient’s resentment by one point, within the range 0–10. Support must be understood to repair the relationship. Bystanders keep their own reactions.
9. **Forecasts** use the same willingness calculation as cooperation decisions. Trust and loyalty add to willingness. Suspicion and resentment reduce it. The authored reaction weight determines how this changes a forecast.
10. **Dated impressions** use the story minute of the exchange. A reaction from a later minute or revision cannot replace what the current viewpoint can remember now.

The [relationship tests](../tests/Numa.Checks/Core/Characters/SocialDynamicsChecks.cs) include a misunderstood offer of support, a later reconciliation, a competing loyalty and a save followed by a reload.

## Batch 3 · Remember an encounter

Older cast routes sometimes have two links to the same destination. One carries a detail forward to an authored recollection. The reader and Studio can now offer that decision in eligible scenes where the author has supplied the memory and there is no more specific encounter choice.

11. **Pause over the question** or **Consider the exact words** brings back a complete quotation from the current passage. It assigns no speaker and invents no reply.
12. **Look again at this detail** revisits a short narrated passage. Incomplete quotations are skipped.
13. **Consider before committing.** The pause takes a turn without advancing the clock or awarding the memory. The next menu can offer to keep the detail and continue.
14. **Continue without keeping this memory** uses the normal chapter link. In the reader, this is the next arrow. In Studio, it is a separate button.
15. **Recall the moment** appears only when the current viewpoint has both the public detail and its earned callback. Recalling it uses the one-time opportunity and leaves the knowledge intact.

The [Gold Rush walkthrough](../tests/Numa.Checks/Core/Memory/EncounterMemoryChecks.cs) exercised both outcomes in 131 scenes across 37 viewpoints, including 11 questions, 30 other quotations and 90 narrated details. This measures playable memory choices. [Studio’s route counts](studio-routes.md) still measure authored story choices and exclude memory controls.

## Batch 4 · Ask about an earlier conversation

In an interactive scene with reasoning questions enabled (story format 22 or later), use **Write your own action** below the text on **Read**. Replace Vela with a name the current viewpoint knows. *Gold Rush* 3.0.7 uses format 19. The bilingual conversation examples below run in the [independent dialogue checks](../tests/Numa.Checks/Application/Reading/ConversationRecallChecks.cs).

| # | English | Français |
|---|---|---|
| 16 | What did Vela first say to me? | Que m’a dit Vela en premier ? |
| 17 | What did Vela last tell me? | Qu’est-ce que Vela m’a dit en dernier ? |
| 18 | What did I first say to Vela? | Qu’ai-je dit à Vela en premier ? |
| 19 | What did I last tell Vela? | Qu’ai-je dit à Vela en dernier ? |
| 20 | What signals did I send to Vela? What gestures did I see from Vela? | Quels signes ai-je faits à Vela ? Quels gestes ai-je vus de la part de Vela ? |

Add **about the key** or **à propos de Paris** to narrow a question. The answer uses the earliest or latest matching direct exchange the viewpoint can still remember. If a name is ambiguous, use the full name. An observed gesture establishes only what was seen. Recalled words stay in their original language. A recall turn takes no story time.

## Run the checks

From the repository root with restored dependencies, run the focused checks, followed by the development edition walkthroughs when the books are installed.

```powershell
dotnet build Numa.slnx --no-restore -warnaserror
dotnet run --project tests/Numa.Checks --no-build -- --character-agency
dotnet run --project tests/Numa.Checks --no-build -- --current-edition
dotnet run --project tests/Numa.Checks --no-build -- --reader-history
```
